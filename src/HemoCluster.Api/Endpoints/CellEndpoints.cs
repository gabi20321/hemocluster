using System.Security.Claims;
using HemoCluster.Api.Auth;
using HemoCluster.Application.Cells;
using HemoCluster.Domain.Cells;
using HemoCluster.Domain.Slides;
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
            .Measure("similar_cells")
            .RequireRateLimiting(RateLimits.Similar)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        routes.MapPost("/api/v1/cells/batch-reclassify", BatchReclassifyAsync)
            .WithName("BatchReclassifyCells")
            .Measure("reclassify")
            .RequireAuthorization(AuthSetup.ReviewerPolicy)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        routes.MapPost("/api/v1/cells/batch-reclassify/{batchId:guid}/undo", UndoBatchAsync)
            .WithName("UndoBatchReclassify")
            .Measure("undo")
            .RequireAuthorization(AuthSetup.ReviewerPolicy)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<Results<Ok<BatchReclassifyResult>, ValidationProblem, ProblemHttpResult>>
        BatchReclassifyAsync(
            BatchReclassifyRequest request,
            ClaimsPrincipal user,
            BatchReclassifyHandler handler,
            CancellationToken cancellationToken)
    {
        var errors = BatchReclassifyValidator.Validate(request);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var command = new BatchReclassifyCommand(
            [.. request.Cells!.Select(cell => cell!)], request.NewClass!, user.ToActor());

        try
        {
            return TypedResults.Ok(await handler.HandleAsync(command, cancellationToken));
        }
        catch (CellsNotFoundException exception)
        {
            return TypedResults.Problem(exception.Message, statusCode: StatusCodes.Status404NotFound);
        }
        catch (StaleCellsException exception)
        {
            return ConflictProblems.StaleCells(exception);
        }
        catch (SlideSignedOffException exception)
        {
            return ConflictProblems.SlideSignedOff(exception);
        }
    }

    private static async Task<Results<Ok<BatchUndoResult>, ValidationProblem, ProblemHttpResult>> UndoBatchAsync(
        Guid batchId,
        BatchUndoRequest request,
        ClaimsPrincipal user,
        BatchReclassifyHandler handler,
        CancellationToken cancellationToken)
    {
        var errors = BatchReclassifyValidator.Validate(request);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var command = new BatchUndoCommand(
            batchId, [.. request.Cells!.Select(cell => cell!)], user.ToActor());

        try
        {
            return TypedResults.Ok(await handler.UndoAsync(command, cancellationToken));
        }
        catch (BatchNotFoundException exception)
        {
            return TypedResults.Problem(exception.Message, statusCode: StatusCodes.Status404NotFound);
        }
        catch (StaleCellsException exception)
        {
            return ConflictProblems.StaleCells(exception);
        }
        catch (SlideSignedOffException exception)
        {
            return ConflictProblems.SlideSignedOff(exception);
        }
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
