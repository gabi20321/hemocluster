namespace HemoCluster.Domain.Fields;

public sealed class MicroscopeField
{
    private MicroscopeField() { }

    public MicroscopeField(Guid id, Guid slideId, string storageKey, double umPerPixel)
    {
        Id = id;
        SlideId = slideId;
        StorageKey = storageKey;
        UmPerPixel = umPerPixel;
    }

    public Guid Id { get; private set; }
    public Guid SlideId { get; private set; }
    public string StorageKey { get; private set; } = null!;
    public double UmPerPixel { get; private set; }
    public double? QualityScore { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}
