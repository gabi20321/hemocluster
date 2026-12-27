using System.Security.Claims;
using HemoCluster.Api.Auth;
using HemoCluster.Application.Slides;
using HemoCluster.Domain.Slides;
using HemoCluster.Infrastructure.Slides;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HemoCluster.Api.Endpoints;

/// <param name="StateHash">The hash from the integrity endpoint, for the state the signer checked.</param>
internal sealed record SignOffRequest(string? StateHash);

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

        routes.MapGet("/api/v1/slides/{id:guid}/integrity", GetIntegrityAsync)
            .WithName("GetSlideIntegrity")
            .Measure("integrity_check")
            .ProducesProblem(StatusCodes.Status404NotFound);

        routes.MapPost("/api/v1/slides/{id:guid}/sign-off", SignOffAsync)
            .WithName("SignOffSlide")
            .Measure("sign_off")
            .RequireAuthorization(AuthSetup.AdminPolicy)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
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

    private static async Task<Results<Ok<SlideIntegrity>, ProblemHttpResult>> GetIntegrityAsync(
        Guid id,
        SlideIntegrityQuery query,
        CancellationToken cancellationToken)
    {
        return await query.ExecuteAsync(id, cancellationToken) is { } integrity
            ? TypedResults.Ok(integrity)
            : SlideNotFound(id);
    }

    private static async Task<Results<Ok<SlideIntegrity>, ValidationProblem, ProblemHttpResult>> SignOffAsync(
        Guid id,
        SignOffRequest request,
        ClaimsPrincipal user,
        SignOffSlideHandler handler,
        CancellationToken cancellationToken)
    {
        if (request.StateHash is not { Length: 64 } stateHash)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["stateHash"] = ["The hash from the integrity endpoint is required."]
            });
        }

        try
        {
            return await handler.HandleAsync(id, stateHash, user.ToActor(), cancellationToken) is { } integrity
                ? TypedResults.Ok(integrity)
                : SlideNotFound(id);
        }
        catch (SlideSignedOffException exception)
        {
            return ConflictProblems.SlideSignedOff(exception);
        }
        catch (SlideNotReadyException exception)
        {
            return ConflictProblems.SlideNotReady(exception);
        }
        catch (SlideChangedException exception)
        {
            return ConflictProblems.SlideChanged(exception);
        }
    }

    public static ProblemHttpResult SlideNotFound(Guid id) =>
        TypedResults.Problem($"Slide '{id}' was not found.", statusCode: StatusCodes.Status404NotFound);
}
