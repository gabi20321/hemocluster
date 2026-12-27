using System.Text.Json.Serialization;

namespace HemoCluster.Application.Cells;

// version is the value the reviewer saw, so a review based on outdated data is refused
public sealed record CellVersion(
    [property: JsonRequired] Guid Id,
    [property: JsonRequired] uint Version);

public sealed record BatchReclassifyCommand(
    IReadOnlyList<CellVersion> Cells,
    string NewClass,
    string ReviewedBy);

public sealed record BatchReclassifyResult(Guid BatchId, string NewClass, IReadOnlyList<CellVersion> Cells);

// the cells are the ones the batch returned, so a batch with a cell that changed since is not undone
public sealed record BatchUndoCommand(
    Guid BatchId,
    IReadOnlyList<CellVersion> Cells,
    string ReviewedBy);

public sealed record BatchUndoResult(Guid BatchId, Guid UndoneBatchId, IReadOnlyList<CellVersion> Cells);
