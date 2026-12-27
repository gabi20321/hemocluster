using HemoCluster.Domain.Jobs;
using HemoCluster.Domain.Slides;

namespace HemoCluster.Application.Slides;

public sealed record SlideStatusResponse(
    Guid SlideId,
    string ExternalSampleId,
    SlideStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? SignedBy,
    DateTimeOffset? SignedAt,
    IReadOnlyList<FieldJobStatus> Fields);

public sealed record FieldJobStatus(
    Guid FieldId,
    Guid JobId,
    JobStatus JobStatus,
    int Attempts,
    double? QualityScore,
    string? ErrorMessage);
