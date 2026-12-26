namespace HemoCluster.Domain.Jobs;

public sealed class ProcessingJob
{
    private ProcessingJob() { }

    public ProcessingJob(Guid fieldId)
    {
        Id = Guid.CreateVersion7();
        FieldId = fieldId;
        Status = JobStatus.Queued;
    }

    public Guid Id { get; private set; }
    public Guid FieldId { get; private set; }
    public JobStatus Status { get; private set; }
    public int Attempts { get; private set; }
    public int MaxAttempts { get; private set; }
    public DateTimeOffset? LockedUntil { get; private set; }
    public string? ErrorMessage { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }
}
