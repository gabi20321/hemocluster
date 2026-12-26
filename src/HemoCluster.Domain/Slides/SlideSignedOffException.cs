namespace HemoCluster.Domain.Slides;

public sealed class SlideSignedOffException(string externalSampleId)
    : Exception($"Slide '{externalSampleId}' is signed off and no longer accepts new fields.");
