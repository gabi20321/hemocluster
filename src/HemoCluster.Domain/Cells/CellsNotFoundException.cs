namespace HemoCluster.Domain.Cells;

public sealed class CellsNotFoundException(IEnumerable<Guid> cellIds)
    : Exception($"These cells were not found: {string.Join(", ", cellIds)}.");
