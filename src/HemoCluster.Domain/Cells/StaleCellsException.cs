namespace HemoCluster.Domain.Cells;

public sealed class StaleCellsException(IReadOnlyList<Guid> cellIds)
    : Exception($"These cells changed since they were loaded, reload them and try again: {string.Join(", ", cellIds)}.")
{
    public IReadOnlyList<Guid> CellIds { get; } = cellIds;
}
