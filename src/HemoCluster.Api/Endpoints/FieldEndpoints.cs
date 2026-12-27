using HemoCluster.Api.Auth;
using HemoCluster.Application.Fields;
using HemoCluster.Domain.Slides;
using HemoCluster.Infrastructure.Fields;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace HemoCluster.Api.Endpoints;

internal static class FieldEndpoints
{
    private const long MultipartOverheadBytes = 1024 * 1024;

    public static void MapFieldEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapPost("/api/v1/fields", UploadAsync)
            .WithName("UploadField")
            .Measure("upload")
            .RequireAuthorization(AuthSetup.ReviewerPolicy)
            .RequireRateLimiting(RateLimits.Upload)
            // UseSameOriginChanges already refuses forged forms
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(FieldUploadValidator.MaxFileBytes + MultipartOverheadBytes))
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        routes.MapGet("/api/v1/fields/{id:guid}/cells", GetCellsAsync)
            .WithName("GetFieldCells")
            .ProducesProblem(StatusCodes.Status404NotFound);

        routes.MapGet("/api/v1/fields/{id:guid}/image", GetImageAsync)
            .WithName("GetFieldImage")
            .Produces(StatusCodes.Status200OK, contentType: "image/jpeg", additionalContentTypes: "image/png")
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Results<Ok<UploadFieldResult>, AcceptedAtRoute<UploadFieldResult>, ValidationProblem, ProblemHttpResult>> UploadAsync(
        [FromForm] string? externalSampleId,
        [FromForm] double? umPerPixel,
        IFormFile? file,
        UploadFieldHandler handler,
        CancellationToken cancellationToken)
    {
        var sampleId = externalSampleId?.Trim();
        var errors = await FieldUploadValidator.ValidateAsync(sampleId, umPerPixel, file, cancellationToken);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        await using var content = file!.OpenReadStream();
        var command = new UploadFieldCommand(
            sampleId!, umPerPixel!.Value, FieldUploadValidator.NormalizedExtension(file), content);

        try
        {
            var result = await handler.HandleAsync(command, cancellationToken);
            return result.AlreadyUploaded
                ? TypedResults.Ok(result)
                : TypedResults.AcceptedAtRoute(result, SlideEndpoints.StatusRoute, new { id = result.SlideId });
        }
        catch (SlideSignedOffException exception)
        {
            return ConflictProblems.SlideSignedOff(exception);
        }
    }

    private static async Task<Results<Ok<FieldCellsResponse>, ProblemHttpResult>> GetCellsAsync(
        Guid id,
        FieldCellsQuery query,
        CancellationToken cancellationToken)
    {
        return await query.ExecuteAsync(id, cancellationToken) is { } cells
            ? TypedResults.Ok(cells)
            : TypedResults.Problem($"Field '{id}' was not found.", statusCode: StatusCodes.Status404NotFound);
    }

    private static async Task<Results<FileStreamHttpResult, ProblemHttpResult>> GetImageAsync(
        Guid id,
        FieldImageQuery query,
        CancellationToken cancellationToken)
    {
        return await query.ExecuteAsync(id, cancellationToken) is { } image
            ? TypedResults.Stream(image.Content, image.ContentType)
            : TypedResults.Problem($"No image was found for field '{id}'.", statusCode: StatusCodes.Status404NotFound);
    }
}
