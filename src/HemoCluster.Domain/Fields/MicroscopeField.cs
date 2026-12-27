namespace HemoCluster.Domain.Fields;

public sealed class MicroscopeField
{
    private MicroscopeField() { }

    public MicroscopeField(Guid id, Guid slideId, string storageKey, double umPerPixel, string contentSha256)
    {
        Id = id;
        SlideId = slideId;
        StorageKey = storageKey;
        UmPerPixel = umPerPixel;
        ContentSha256 = contentSha256;
    }

    public Guid Id { get; private set; }
    public Guid SlideId { get; private set; }
    public string StorageKey { get; private set; } = null!;
    public double UmPerPixel { get; private set; }
    /// <summary>Null only for images uploaded before repeated uploads were detected.</summary>
    public string? ContentSha256 { get; private set; }
    public double? QualityScore { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}
