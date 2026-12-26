using HemoCluster.Application.Cells;
using HemoCluster.Infrastructure.Cells;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HemoCluster.Api.Endpoints;

internal static class CellEndpoints
{
    private const int MaxSimilarCells = 50;

    public static void MapCellEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/v1/cells/{id:guid}/similar", GetSimilarAsync)
            .WithName("GetSimilarCells")
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Results<Ok<IReadOnlyList<SimilarCell>>, ProblemHttpResult>> GetSimilarAsync(
        Guid id,
        SimilarCellsQuery query,
        CancellationToken cancellationToken,
        int limit = 10)
    {
        return await query.ExecuteAsync(id, Math.Clamp(limit, 1, MaxSimilarCells), cancellationToken) is { } cells
            ? TypedResults.Ok(cells)
            : TypedResults.Problem($"Cell '{id}' was not found.", statusCode: StatusCodes.Status404NotFound);
    }
}
