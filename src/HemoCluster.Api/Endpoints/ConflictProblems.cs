using HemoCluster.Domain.Cells;
using HemoCluster.Domain.Slides;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HemoCluster.Api.Endpoints;

// both conflicts are 409, so clients tell them apart by code
internal static class ConflictProblems
{
    public static ProblemHttpResult StaleCells(StaleCellsException exception) =>
        Conflict(exception.Message, new() { ["code"] = "STALE_CELLS", ["cellIds"] = exception.CellIds });

    public static ProblemHttpResult SlideSignedOff(SlideSignedOffException exception) =>
        Conflict(exception.Message, new() { ["code"] = "SLIDE_SIGNED_OFF" });

    private static ProblemHttpResult Conflict(string detail, Dictionary<string, object?> extensions) =>
        TypedResults.Problem(detail, statusCode: StatusCodes.Status409Conflict, extensions: extensions);
}
