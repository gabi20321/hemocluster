namespace HemoCluster.Application.Fields;

public sealed record UploadFieldCommand(
    string ExternalSampleId,
    double UmPerPixel,
    string FileExtension,
    Stream Content);

public sealed record UploadFieldResult(Guid SlideId, Guid FieldId, Guid JobId);
