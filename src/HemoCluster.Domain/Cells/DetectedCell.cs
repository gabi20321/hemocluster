namespace HemoCluster.Domain.Cells;

public sealed class DetectedCell
{
    private DetectedCell() { }

    public Guid Id { get; private set; }
    public string PredictedClass { get; private set; } = null!;
    public string? FinalClass { get; private set; }
    public uint Version { get; private set; }

    public HitlAuditLog Review(string newClass, string reviewedBy, Guid batchId)
    {
        var audit = new HitlAuditLog(batchId, Id, FinalClass ?? PredictedClass, newClass, reviewedBy);
        FinalClass = newClass;
        return audit;
    }
}
