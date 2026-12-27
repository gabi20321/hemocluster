using HemoCluster.Application.Cells;
using HemoCluster.Domain.Cells;

namespace HemoCluster.Api.Endpoints;

// everything is nullable because clients can omit any property
internal sealed record BatchReclassifyRequest(
    IReadOnlyList<CellVersion?>? Cells,
    string? NewClass,
    string? ReviewedBy);

internal static class BatchReclassifyValidator
{
    private const int MaxCells = 500;
    private const int MaxReviewerLength = 128;

    public static Dictionary<string, string[]> Validate(BatchReclassifyRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.Cells is not { Count: > 0 and <= MaxCells } cells
            || cells.Any(cell => cell is null)
            || cells.DistinctBy(cell => cell!.Id).Count() != cells.Count)
        {
            errors["cells"] = [$"Between 1 and {MaxCells} cells are required, each listed once."];
        }

        if (request.NewClass is null || !CellClasses.Reviewable.Contains(request.NewClass))
        {
            errors["newClass"] = [$"Must be one of: {string.Join(", ", CellClasses.Reviewable)}."];
        }

        if (string.IsNullOrWhiteSpace(request.ReviewedBy)
            || request.ReviewedBy.Length > MaxReviewerLength
            || request.ReviewedBy.Any(char.IsControl))
        {
            errors["reviewedBy"] = [$"Required, at most {MaxReviewerLength} characters, no control characters."];
        }

        return errors;
    }
}
