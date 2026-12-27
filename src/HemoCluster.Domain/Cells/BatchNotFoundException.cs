namespace HemoCluster.Domain.Cells;

public sealed class BatchNotFoundException(Guid batchId)
    : Exception($"Batch '{batchId}' was not found, or it is an undo and cannot be undone itself.");
