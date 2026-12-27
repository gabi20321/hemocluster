using Dapper;
using HemoCluster.Application.Cells;
using Npgsql;

namespace HemoCluster.Infrastructure.Cells;

public sealed class SimilarCellsQuery(NpgsqlDataSource dataSource)
{
    private const string SourceSql = """
        SELECT model_version AS ModelVersion, embedding IS NOT NULL AS HasEmbedding
        FROM detected_cells
        WHERE id = @cellId
        """;

    // the index is scanned before the model filter applies, so a plain scan could return too few rows.
    // iterative scans exist since pgvector 0.8; older versions reject the setting and are skipped here.
    // set_config(..., true) is SET LOCAL, so pooled connections stay clean
    private const string IterativeScanSql = """
        SELECT set_config('hnsw.iterative_scan', 'relaxed_order', true)
        FROM pg_extension
        WHERE extname = 'vector' AND string_to_array(extversion, '.')::int[] >= ARRAY[0, 8]
        """;

    // relaxed_order may return neighbors slightly out of order; "+ 0" forces postgres to sort them again
    private const string NeighborsSql = """
        WITH nearest AS MATERIALIZED (
            SELECT id, field_id, bbox_x, bbox_y, bbox_w, bbox_h, confidence, xmin AS version,
                   COALESCE(final_class, predicted_class) AS cell_class,
                   embedding <=> (SELECT embedding FROM detected_cells WHERE id = @cellId) AS distance
            FROM detected_cells
            WHERE model_version = @modelVersion AND id <> @cellId
            ORDER BY distance
            LIMIT @limit)
        SELECT n.id AS Id,
               n.field_id AS FieldId,
               f.slide_id AS SlideId,
               s.external_sample_id AS ExternalSampleId,
               s.status = 'SIGNED_OFF' AS SlideSignedOff,
               n.bbox_x AS X1,
               n.bbox_y AS Y1,
               n.bbox_x + n.bbox_w AS X2,
               n.bbox_y + n.bbox_h AS Y2,
               n.cell_class AS CellClass,
               n.confidence AS Confidence,
               1 - n.distance AS Similarity,
               n.version AS Version
        FROM nearest n
        JOIN microscope_fields f ON f.id = n.field_id
        JOIN slides s ON s.id = f.slide_id
        WHERE n.distance IS NOT NULL
        ORDER BY n.distance + 0
        """;

    /// <summary>Returns null when the source cell does not exist.</summary>
    public async Task<IReadOnlyList<SimilarCell>?> ExecuteAsync(
        Guid cellId, int limit, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        CommandDefinition Command(string sql, object? parameters = null) => new(
            sql, parameters, transaction, cancellationToken: cancellationToken);

        var source = await connection.QuerySingleOrDefaultAsync<SourceRow>(Command(SourceSql, new { cellId }));
        if (source is null)
        {
            return null;
        }

        if (!source.HasEmbedding)
        {
            return [];
        }

        await connection.ExecuteAsync(Command(IterativeScanSql));
        var neighbors = await connection.QueryAsync<SimilarCell>(
            Command(NeighborsSql, new { cellId, source.ModelVersion, limit }));

        return neighbors.AsList();
    }

    private sealed record SourceRow(string ModelVersion, bool HasEmbedding);
}
