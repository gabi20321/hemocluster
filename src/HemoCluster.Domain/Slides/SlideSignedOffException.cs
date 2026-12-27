namespace HemoCluster.Domain.Slides;

public sealed class SlideSignedOffException(string externalSampleId)
    : Exception($"Slide '{externalSampleId}' is signed off and can no longer be changed.");
