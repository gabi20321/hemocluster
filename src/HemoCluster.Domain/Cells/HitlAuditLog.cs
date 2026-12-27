namespace HemoCluster.Domain.Cells;

public sealed class HitlAuditLog
{
    private HitlAuditLog() { }

    internal HitlAuditLog(Guid batchId, Guid cellId, string previousClass, string newClass, string reviewedBy,
        Guid? revertsBatchId = null)
    {
        Id = Guid.CreateVersion7();
        BatchId = batchId;
        CellId = cellId;
        PreviousClass = previousClass;
        NewClass = newClass;
        ReviewedBy = reviewedBy;
        RevertsBatchId = revertsBatchId;
    }

    public Guid Id { get; private set; }
    public Guid BatchId { get; private set; }
    public Guid CellId { get; private set; }
    public string PreviousClass { get; private set; } = null!;
    public string NewClass { get; private set; } = null!;
    public string ReviewedBy { get; private set; } = null!;
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? RevertsBatchId { get; private set; }
}
