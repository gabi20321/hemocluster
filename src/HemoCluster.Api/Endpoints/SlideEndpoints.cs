using HemoCluster.Application.Slides;
using HemoCluster.Infrastructure.Slides;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HemoCluster.Api.Endpoints;

internal static class SlideEndpoints
{
    public const string StatusRoute = "GetSlideStatus";

    public static void MapSlideEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/v1/slides/{id:guid}/status", GetStatusAsync)
            .WithName(StatusRoute)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Results<Ok<SlideStatusResponse>, ProblemHttpResult>> GetStatusAsync(
        Guid id,
        SlideStatusQuery query,
        CancellationToken cancellationToken)
    {
        return await query.ExecuteAsync(id, cancellationToken) is { } status
            ? TypedResults.Ok(status)
            : TypedResults.Problem($"Slide '{id}' was not found.", statusCode: StatusCodes.Status404NotFound);
    }
}
