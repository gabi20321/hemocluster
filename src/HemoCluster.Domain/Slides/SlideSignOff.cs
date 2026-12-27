using HemoCluster.Domain.Users;

namespace HemoCluster.Domain.Slides;

public sealed class SlideSignOff
{
    private SlideSignOff() { }

    public SlideSignOff(Guid slideId, string stateSha256, int formatVersion, Actor signer, DateTimeOffset signedAt)
    {
        SlideId = slideId;
        StateSha256 = stateSha256;
        FormatVersion = formatVersion;
        SignedById = signer.Id;
        SignedBy = signer.Name;
        SignedAt = signedAt;
    }

    public Guid SlideId { get; private set; }
    public string StateSha256 { get; private set; } = null!;
    public int FormatVersion { get; private set; }
    public Guid SignedById { get; private set; }
    public string SignedBy { get; private set; } = null!;
    public DateTimeOffset SignedAt { get; private set; }
}
