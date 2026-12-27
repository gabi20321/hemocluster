using HemoCluster.Application.Cells;
using HemoCluster.Domain.Cells;

namespace HemoCluster.Api.Endpoints;

// everything is nullable because clients can omit any property
internal sealed record BatchReclassifyRequest(
    IReadOnlyList<CellVersion?>? Cells,
    string? NewClass);

internal sealed record BatchUndoRequest(IReadOnlyList<CellVersion?>? Cells);

internal static class BatchReclassifyValidator
{
    private const int MaxCells = 500;

    public static Dictionary<string, string[]> Validate(BatchReclassifyRequest request)
    {
        var errors = ValidateCells(request.Cells);

        if (request.NewClass is null || !CellClasses.Reviewable.Contains(request.NewClass))
        {
            errors["newClass"] = [$"Must be one of: {string.Join(", ", CellClasses.Reviewable)}."];
        }

        return errors;
    }

    public static Dictionary<string, string[]> Validate(BatchUndoRequest request) =>
        ValidateCells(request.Cells);

    private static Dictionary<string, string[]> ValidateCells(IReadOnlyList<CellVersion?>? requestCells)
    {
        var errors = new Dictionary<string, string[]>();

        if (requestCells is not { Count: > 0 and <= MaxCells } cells
            || cells.Any(cell => cell is null)
            || cells.DistinctBy(cell => cell!.Id).Count() != cells.Count)
        {
            errors["cells"] = [$"Between 1 and {MaxCells} cells are required, each listed once."];
        }

        return errors;
    }
}
