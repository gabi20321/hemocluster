namespace HemoCluster.Application.Cells;

/// <summary>One reviewed cell of the training data export. The box is in pixels of the image.</summary>
/// <param name="ImageKey">Object key of the whole field image, because crops are not stored.</param>
/// <param name="Label">The class a person chose.</param>
/// <param name="Corrected">False when the person confirmed the prediction.</param>
public sealed record TrainingCell(
    Guid CellId,
    Guid FieldId,
    Guid SlideId,
    string ImageKey,
    string? ImageSha256,
    double UmPerPixel,
    int BboxX,
    int BboxY,
    int BboxW,
    int BboxH,
    string PredictedClass,
    double Confidence,
    string ModelVersion,
    string Label,
    bool Corrected,
    bool SlideSignedOff);
