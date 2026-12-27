using System.Data;
using System.Data.Common;
using Dapper;
using HemoCluster.Application.Slides;
using Npgsql;

namespace HemoCluster.Infrastructure.Slides;

public sealed class SlideSummaryQuery(NpgsqlDataSource dataSource)
{
    private const string SlideSql = """
        SELECT external_sample_id AS ExternalSampleId, status AS Status
        FROM slides
        WHERE id = @slideId
        """;

    // exists instead of a join, so a field with several jobs is still counted once.
    // a worker run inserts all its cells in one transaction, so they share created_at;
    // keeping only the newest run stops a reprocessed field from counting twice
    private const string ValidCells = """
        WITH valid_cells AS (
            SELECT cell.cell_class, cell.area_um2
            FROM (
                SELECT COALESCE(c.final_class, c.predicted_class) AS cell_class,
                       c.area_um2,
                       rank() OVER (PARTITION BY c.field_id ORDER BY c.created_at DESC) AS run
                FROM detected_cells c
                JOIN microscope_fields f ON f.id = c.field_id
                WHERE f.slide_id = @slideId
                  AND EXISTS (SELECT 1 FROM processing_jobs j WHERE j.field_id = f.id AND j.status = 'DONE')
            ) cell
            WHERE cell.run = 1)
        """;

    private const string DifferentialSql = ValidCells + """

        SELECT cell_class AS CellClass,
               count(*)::int AS Count,
               (100.0 * count(*) / NULLIF(sum(count(*)) OVER (), 0))::float8 AS PercentOfCells,
               CASE WHEN cell_class <> ALL (@nonWhiteClasses) THEN
                   (100.0 * count(*) / NULLIF(
                       sum(count(*)) FILTER (WHERE cell_class <> ALL (@nonWhiteClasses)) OVER (), 0))::float8
               END AS PercentOfWhiteCells
        FROM valid_cells
        GROUP BY cell_class
        ORDER BY Count DESC, CellClass
        """;

    private const string RbcSizeSql = ValidCells + """

        SELECT count(*)::int AS Count,
               avg(area_um2) AS MeanAreaUm2,
               stddev_samp(area_um2) AS StdDevAreaUm2,
               100 * stddev_samp(area_um2) / NULLIF(avg(area_um2), 0) AS CoefficientOfVariationPercent,
               percentile_cont(0.25) WITHIN GROUP (ORDER BY area_um2) AS P25AreaUm2,
               percentile_cont(0.5) WITHIN GROUP (ORDER BY area_um2) AS MedianAreaUm2,
               percentile_cont(0.75) WITHIN GROUP (ORDER BY area_um2) AS P75AreaUm2
        FROM valid_cells
        WHERE cell_class = 'RBC'
        """;

    private static readonly string[] NonWhiteClasses = ["RBC", "PLATELET", "ERYTHROBLAST"];

    public async Task<SlideSummaryResponse?> ExecuteAsync(Guid slideId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        // one snapshot, so a field finishing in between cannot make counts and sizes disagree
        await using var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead, cancellationToken);

        return await LoadAsync(transaction, slideId, cancellationToken);
    }

    /// <summary>The transaction must be a snapshot.</summary>
    internal static async Task<SlideSummaryResponse?> LoadAsync(
        DbTransaction transaction, Guid slideId, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;

        CommandDefinition Command(string sql) => new(
            sql, new { slideId, nonWhiteClasses = NonWhiteClasses }, transaction, cancellationToken: cancellationToken);

        var slide = await connection.QuerySingleOrDefaultAsync<SlideRow>(Command(SlideSql));
        if (slide is null)
        {
            return null;
        }

        var differential = (await connection.QueryAsync<ClassCount>(Command(DifferentialSql))).AsList();
        var rbcSize = await connection.QuerySingleAsync<RbcSizeDispersion>(Command(RbcSizeSql));

        return new SlideSummaryResponse(
            slideId, slide.ExternalSampleId, slide.Status, differential.Sum(row => row.Count), differential, rbcSize);
    }

    private sealed record SlideRow(string ExternalSampleId, string Status);
}
