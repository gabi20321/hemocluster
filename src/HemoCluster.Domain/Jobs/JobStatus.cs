namespace HemoCluster.Domain.Jobs;

public enum JobStatus
{
    Queued,
    Processing,
    Done,
    RejectedLowQuality,
    Failed,
    DeadLetter
}
