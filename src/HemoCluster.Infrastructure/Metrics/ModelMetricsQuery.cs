using Dapper;
using HemoCluster.Application.Metrics;
using Npgsql;

namespace HemoCluster.Infrastructure.Metrics;

public sealed class ModelMetricsQuery(NpgsqlDataSource dataSource)
{
    private const string MetricsSql = """
        SELECT model_version AS ModelVersion,
               cell_class AS CellClass,
               true_positives AS TruePositives,
               predicted_count AS PredictedCount,
               actual_count AS ActualCount,
               true_positives::float8 / NULLIF(predicted_count, 0) AS Precision,
               true_positives::float8 / NULLIF(actual_count, 0) AS Recall,
               2 * true_positives::float8 / (predicted_count + actual_count) AS F1
        FROM mv_model_metrics
        ORDER BY model_version, cell_class
        """;

    public async Task<IReadOnlyList<ModelClassMetrics>> ExecuteAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var metrics = await connection.QueryAsync<ModelClassMetrics>(
            new CommandDefinition(MetricsSql, cancellationToken: cancellationToken));

        return metrics.AsList();
    }
}
