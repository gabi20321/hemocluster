namespace HemoCluster.Domain.Slides;

public sealed class Slide
{
    private Slide() { }

    public Guid Id { get; private set; }
    public string ExternalSampleId { get; private set; } = null!;
    public SlideStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public void EnsureNotSignedOff()
    {
        if (Status == SlideStatus.SignedOff)
        {
            throw new SlideSignedOffException(ExternalSampleId);
        }
    }

    public void SignOff(DateTimeOffset signedAt)
    {
        EnsureNotSignedOff();
        if (Status != SlideStatus.ReviewRequired)
        {
            throw new SlideNotReadyException(ExternalSampleId, "its analysis is still running.");
        }

        Status = SlideStatus.SignedOff;
        UpdatedAt = signedAt;
    }

    public void AcceptNewField()
    {
        EnsureNotSignedOff();

        // a new field makes the reviewed summary stale, but must not hide work already in progress
        if (Status == SlideStatus.ReviewRequired)
        {
            Status = SlideStatus.Queued;
        }
    }
}
