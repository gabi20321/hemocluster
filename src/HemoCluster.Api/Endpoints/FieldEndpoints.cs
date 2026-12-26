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
            // no cookie authentication, so there is no session for a forged form to abuse
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(FieldUploadValidator.MaxFileBytes + MultipartOverheadBytes))
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);
    }

    private static async Task<Results<AcceptedAtRoute<UploadFieldResult>, ValidationProblem, ProblemHttpResult>> UploadAsync(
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
            return TypedResults.AcceptedAtRoute(result, SlideEndpoints.StatusRoute, new { id = result.SlideId });
        }
        catch (SlideSignedOffException exception)
        {
            return TypedResults.Problem(exception.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }
}
