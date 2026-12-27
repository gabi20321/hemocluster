namespace HemoCluster.Domain.Cells;

public sealed class StaleCellsException(IEnumerable<Guid> cellIds)
    : Exception($"These cells changed since they were loaded, reload them and try again: {string.Join(", ", cellIds)}.");
