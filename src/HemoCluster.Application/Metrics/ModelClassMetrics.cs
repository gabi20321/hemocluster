namespace HemoCluster.Application.Metrics;

// based on reviewed cells only; a ratio is null when nothing was predicted as, or reviewed as, the class
public sealed record ModelClassMetrics(
    string ModelVersion,
    string CellClass,
    int TruePositives,
    int PredictedCount,
    int ActualCount,
    double? Precision,
    double? Recall,
    double F1);
