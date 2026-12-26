namespace HemoCluster.Application.Slides;

public sealed record SlideSummaryResponse(
    Guid SlideId,
    string ExternalSampleId,
    string Status,
    int TotalCells,
    IReadOnlyList<ClassCount> Differential,
    RbcSizeDispersion RbcSize);

// the white cell share is null for red cells, platelets and erythroblasts, which are not leukocytes
public sealed record ClassCount(
    string CellClass,
    int Count,
    double PercentOfCells,
    double? PercentOfWhiteCells);

// statistics are null when there are too few red cells to compute them
public sealed record RbcSizeDispersion(
    int Count,
    double? MeanAreaUm2,
    double? StdDevAreaUm2,
    double? CoefficientOfVariationPercent,
    double? P25AreaUm2,
    double? MedianAreaUm2,
    double? P75AreaUm2);
