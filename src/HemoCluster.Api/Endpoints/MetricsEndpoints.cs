using HemoCluster.Application.Metrics;
using HemoCluster.Infrastructure.Metrics;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HemoCluster.Api.Endpoints;

internal static class MetricsEndpoints
{
    public static void MapMetricsEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/v1/metrics/models", GetModelsAsync)
            .WithName("GetModelMetrics");
    }

    private static async Task<Ok<IReadOnlyList<ModelClassMetrics>>> GetModelsAsync(
        ModelMetricsQuery query,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await query.ExecuteAsync(cancellationToken));
}
