using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using HemoCluster.Application.Fields;
using HemoCluster.Application.Slides;
using HemoCluster.Application.Storage;
using Microsoft.AspNetCore.Http.HttpResults;
using Npgsql;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace HemoCluster.Api;

/// <summary>Traces and metrics, sent only when OTEL_EXPORTER_OTLP_ENDPOINT names a collector.</summary>
internal static class Telemetry
{
    private const string SourceName = "HemoCluster";

    private static readonly ActivitySource Source = new(SourceName);
    private static readonly Meter Meter = new(SourceName);

    // its count per outcome also answers how often something happened
    private static readonly Histogram<double> Duration = Meter.CreateHistogram(
        "hemocluster.operation.duration",
        unit: "s",
        description: "Duration of an operation, by its outcome.",
        advice: new InstrumentAdvice<double>
        {
            HistogramBucketBoundaries = [0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10]
        });

    public static void AddTelemetry(this IServiceCollection services, IConfiguration configuration)
    {
        if (configuration["OTEL_EXPORTER_OTLP_ENDPOINT"] is not { Length: > 0 })
        {
            return;
        }

        var serviceName = configuration["OTEL_SERVICE_NAME"] is { Length: > 0 } name ? name : "hemocluster-api";

        // one exporter per signal, because the shared one would also send the logs
        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithTracing(tracing => tracing
                .AddSource(SourceName)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddNpgsql()
                .AddOtlpExporter())
            .WithMetrics(metrics => metrics
                .AddMeter(SourceName)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddNpgsqlInstrumentation()
                .AddOtlpExporter());
    }

    /// <summary>Records a span and the duration. Both only carry the operation and a fixed word for the outcome.</summary>
    public static RouteHandlerBuilder Measure(this RouteHandlerBuilder route, string operation) =>
        route.AddEndpointFilter(async (context, next) =>
        {
            using var activity = Source.StartActivity(operation);
            var started = Stopwatch.GetTimestamp();
            var outcome = "error";
            try
            {
                var result = await next(context);
                // run the result here, so a streamed export is measured to its last line
                await ((IResult)result!).ExecuteAsync(context.HttpContext);
                outcome = Outcome(result, context.HttpContext.Response.StatusCode);
                return Results.Empty;
            }
            catch (OperationCanceledException) when (context.HttpContext.RequestAborted.IsCancellationRequested)
            {
                outcome = "canceled";
                throw;
            }
            catch (StorageUnavailableException)
            {
                outcome = "storage_unavailable";
                activity?.SetStatus(ActivityStatusCode.Error);
                throw;
            }
            catch
            {
                activity?.SetStatus(ActivityStatusCode.Error);
                throw;
            }
            finally
            {
                activity?.SetTag("outcome", outcome);
                Duration.Record(
                    Stopwatch.GetElapsedTime(started).TotalSeconds, new("operation", operation), new("outcome", outcome));
            }
        });

    private static string Outcome(object? result, int statusCode)
    {
        while (result is INestedHttpResult nested)
        {
            result = nested.Result;
        }

        return result switch
        {
            ProblemHttpResult problem when problem.ProblemDetails.Extensions.TryGetValue("code", out var code) =>
                ((string)code!).ToLowerInvariant(),
            IValueHttpResult { Value: UploadFieldResult upload } =>
                upload.ImageRestored ? "restored" : upload.AlreadyUploaded ? "repeated" : "new",
            IValueHttpResult { Value: SlideIntegrity integrity } =>
                JsonNamingPolicy.SnakeCaseLower.ConvertName(integrity.Status.ToString()),
            _ => statusCode switch
            {
                < 400 => "ok",
                StatusCodes.Status404NotFound => "not_found",
                _ => "invalid"
            }
        };
    }
}
