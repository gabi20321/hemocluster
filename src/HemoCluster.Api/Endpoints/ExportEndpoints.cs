using System.Text.Json;
using HemoCluster.Api.Auth;
using HemoCluster.Infrastructure.Cells;
using HemoCluster.Infrastructure.Slides;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HemoCluster.Api.Endpoints;

internal static class ExportEndpoints
{
    // the names python training code expects
    private static readonly JsonSerializerOptions JsonLine = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public static void MapExportEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/v1/slides/{id:guid}/report.pdf", GetReportAsync)
            .WithName("GetSlideReport")
            .Measure("pdf_report")
            .RequireAuthorization(AuthSetup.ReviewerPolicy)
            .RequireRateLimiting(RateLimits.Export)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        routes.MapGet("/api/v1/exports/active-learning", GetTrainingCells)
            .WithName("ExportTrainingCells")
            .Measure("training_export")
            .RequireAuthorization(AuthSetup.ReviewerPolicy)
            .RequireRateLimiting(RateLimits.Export)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
    }

    private static async Task<Results<FileContentHttpResult, ProblemHttpResult>> GetReportAsync(
        Guid id,
        SlideReportQuery query,
        CancellationToken cancellationToken)
    {
        return await query.ExecuteAsync(id, cancellationToken) is { } report
            ? TypedResults.File(report.Pdf, "application/pdf", $"{report.ExternalSampleId}.pdf")
            : SlideEndpoints.SlideNotFound(id);
    }

    private static PushStreamHttpResult GetTrainingCells(
        TrainingCellsQuery query,
        CancellationToken cancellationToken,
        bool signedOffOnly = false) =>
        TypedResults.Stream(
            async body =>
            {
                await using var writer = new StreamWriter(body, leaveOpen: true) { NewLine = "\n" };
                await foreach (var cell in query.ExecuteAsync(signedOffOnly, cancellationToken))
                {
                    await writer.WriteLineAsync(JsonSerializer.Serialize(cell, JsonLine));
                }
            },
            "application/jsonl",
            "hemocluster-training-data.jsonl");
}
