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
