namespace HemoCluster.Domain.Slides;

public sealed class SlideChangedException(string externalSampleId)
    : Exception($"Slide '{externalSampleId}' changed after it was checked for sign-off.");
