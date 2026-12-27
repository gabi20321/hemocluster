using HemoCluster.Application.Slides;
using HemoCluster.Infrastructure.Slides;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HemoCluster.Api.Endpoints;

internal static class SlideEndpoints
{
    public const string StatusRoute = "GetSlideStatus";

    public static void MapSlideEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/v1/slides", GetRecentAsync)
            .WithName("GetRecentSlides");

        routes.MapGet("/api/v1/slides/{id:guid}/status", GetStatusAsync)
            .WithName(StatusRoute)
            .ProducesProblem(StatusCodes.Status404NotFound);

        routes.MapGet("/api/v1/slides/{id:guid}/summary", GetSummaryAsync)
            .WithName("GetSlideSummary")
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Ok<IReadOnlyList<SlideListItem>>> GetRecentAsync(
        SlideListQuery query,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await query.ExecuteAsync(cancellationToken));

    private static async Task<Results<Ok<SlideStatusResponse>, ProblemHttpResult>> GetStatusAsync(
        Guid id,
        SlideStatusQuery query,
        CancellationToken cancellationToken)
    {
        return await query.ExecuteAsync(id, cancellationToken) is { } status
            ? TypedResults.Ok(status)
            : SlideNotFound(id);
    }

    private static async Task<Results<Ok<SlideSummaryResponse>, ProblemHttpResult>> GetSummaryAsync(
        Guid id,
        SlideSummaryQuery query,
        CancellationToken cancellationToken)
    {
        return await query.ExecuteAsync(id, cancellationToken) is { } summary
            ? TypedResults.Ok(summary)
            : SlideNotFound(id);
    }

    private static ProblemHttpResult SlideNotFound(Guid id) =>
        TypedResults.Problem($"Slide '{id}' was not found.", statusCode: StatusCodes.Status404NotFound);
}
