using HemoCluster.Application.Cells;
using HemoCluster.Domain.Cells;

namespace HemoCluster.Api.Endpoints;

// everything is nullable because clients can omit any property
internal sealed record BatchReclassifyRequest(
    IReadOnlyList<CellVersion?>? Cells,
    string? NewClass,
    string? ReviewedBy);

internal sealed record BatchUndoRequest(
    IReadOnlyList<CellVersion?>? Cells,
    string? ReviewedBy);

internal static class BatchReclassifyValidator
{
    private const int MaxCells = 500;
    private const int MinReviewerLength = 2;
    private const int MaxReviewerLength = 128;

    public static Dictionary<string, string[]> Validate(BatchReclassifyRequest request)
    {
        var errors = ValidateReview(request.Cells, request.ReviewedBy);

        if (request.NewClass is null || !CellClasses.Reviewable.Contains(request.NewClass))
        {
            errors["newClass"] = [$"Must be one of: {string.Join(", ", CellClasses.Reviewable)}."];
        }

        return errors;
    }

    public static Dictionary<string, string[]> Validate(BatchUndoRequest request) =>
        ValidateReview(request.Cells, request.ReviewedBy);

    private static Dictionary<string, string[]> ValidateReview(
        IReadOnlyList<CellVersion?>? requestCells, string? reviewedBy)
    {
        var errors = new Dictionary<string, string[]>();

        if (requestCells is not { Count: > 0 and <= MaxCells } cells
            || cells.Any(cell => cell is null)
            || cells.DistinctBy(cell => cell!.Id).Count() != cells.Count)
        {
            errors["cells"] = [$"Between 1 and {MaxCells} cells are required, each listed once."];
        }

        if (reviewedBy is null
            || reviewedBy.Trim().Length < MinReviewerLength
            || reviewedBy.Length > MaxReviewerLength
            || reviewedBy.Any(char.IsControl))
        {
            errors["reviewedBy"] = [$"Between {MinReviewerLength} and {MaxReviewerLength} characters are required, without control characters."];
        }

        return errors;
    }
}
