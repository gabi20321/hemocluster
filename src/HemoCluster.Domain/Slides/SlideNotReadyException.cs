namespace HemoCluster.Domain.Slides;

public sealed class SlideNotReadyException(string externalSampleId, string reason)
    : Exception($"Slide '{externalSampleId}' cannot be signed off: {reason}");
