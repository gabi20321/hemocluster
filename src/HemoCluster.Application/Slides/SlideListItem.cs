using HemoCluster.Domain.Slides;

namespace HemoCluster.Application.Slides;

public sealed record SlideListItem(
    Guid SlideId,
    string ExternalSampleId,
    SlideStatus Status,
    DateTimeOffset CreatedAt,
    int FieldCount);
