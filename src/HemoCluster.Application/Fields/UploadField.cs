using System.Text.Json.Serialization;

namespace HemoCluster.Application.Fields;

public sealed record UploadFieldCommand(
    string ExternalSampleId,
    double UmPerPixel,
    string FileExtension,
    Stream Content);

/// <param name="AlreadyUploaded">True when nothing was queued, because the slide already has this image at this scale.</param>
public sealed record UploadFieldResult(Guid SlideId, Guid FieldId, Guid JobId, bool AlreadyUploaded)
{
    /// <summary>True when the stored image was missing and this upload put it back. Only for telemetry.</summary>
    [JsonIgnore]
    public bool ImageRestored { get; init; }
}
