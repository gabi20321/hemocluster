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

    /// <summary>Restores the state before <paramref name="entry"/>, which must be the latest review of this cell.</summary>
    public HitlAuditLog Undo(HitlAuditLog entry, bool wasReviewedBefore, string reviewedBy, Guid batchId)
    {
        var audit = new HitlAuditLog(
            batchId, Id, FinalClass ?? PredictedClass, entry.PreviousClass, reviewedBy, entry.BatchId);
        // an unreviewed cell logs its prediction as previous class; keeping that would count it as a confirmed prediction
        FinalClass = wasReviewedBefore ? entry.PreviousClass : null;
        return audit;
    }
}
