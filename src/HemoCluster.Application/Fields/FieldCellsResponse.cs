namespace HemoCluster.Application.Fields;

// dimensions are null when the stored image is missing or unreadable
public sealed record FieldCellsResponse(
    Guid FieldId,
    int? ImageWidth,
    int? ImageHeight,
    IReadOnlyList<FieldCell> Cells);

// boxes are in native image pixels; x2 and y2 are exclusive, so width is x2 - x1
public sealed record FieldCell(
    Guid Id,
    int X1,
    int Y1,
    int X2,
    int Y2,
    string CellClass,
    string PredictedClass,
    double Confidence,
    double AreaUm2,
    double Circularity,
    double NcRatio,
    string ModelVersion,
    uint Version);
