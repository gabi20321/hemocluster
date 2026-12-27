namespace HemoCluster.Application.Cells;

public sealed record SimilarCell(
    Guid Id,
    Guid FieldId,
    Guid SlideId,
    string ExternalSampleId,
    bool SlideSignedOff,
    int X1,
    int Y1,
    int X2,
    int Y2,
    string CellClass,
    double Confidence,
    double Similarity,
    uint Version);
