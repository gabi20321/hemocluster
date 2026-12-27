using System.Runtime.CompilerServices;
using Dapper;
using HemoCluster.Application.Cells;
using Npgsql;

namespace HemoCluster.Infrastructure.Cells;

public sealed class TrainingCellsQuery(NpgsqlDataSource dataSource)
{
    // only cells with a human label: a signed off slide still contains plain predictions,
    // and training on those would teach the model its own mistakes.
    // only the newest run of a field, so a reprocessed cell is not exported twice
    private const string Sql = """
        SELECT c.id AS CellId,
               c.field_id AS FieldId,
               s.id AS SlideId,
               f.storage_key AS ImageKey,
               f.content_sha256 AS ImageSha256,
               f.um_per_pixel AS UmPerPixel,
               c.bbox_x AS BboxX,
               c.bbox_y AS BboxY,
               c.bbox_w AS BboxW,
               c.bbox_h AS BboxH,
               c.predicted_class AS PredictedClass,
               c.confidence AS Confidence,
               c.model_version AS ModelVersion,
               c.final_class AS Label,
               c.final_class <> c.predicted_class AS Corrected,
               s.status = 'SIGNED_OFF' AS SlideSignedOff
        FROM detected_cells c
        JOIN microscope_fields f ON f.id = c.field_id
        JOIN slides s ON s.id = f.slide_id
        WHERE c.final_class IS NOT NULL
          AND (s.status = 'SIGNED_OFF' OR NOT @signedOffOnly)
          AND NOT EXISTS (
              SELECT 1 FROM detected_cells newer
              WHERE newer.field_id = c.field_id AND newer.created_at > c.created_at)
        ORDER BY c.id
        """;

    /// <summary>Reads row by row, so the size of the export does not matter for the memory.</summary>
    public async IAsyncEnumerable<TrainingCell> ExecuteAsync(
        bool signedOffOnly, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var cells = connection.QueryUnbufferedAsync<TrainingCell>(Sql, new { signedOffOnly });
        await foreach (var cell in cells.WithCancellation(cancellationToken))
        {
            yield return cell;
        }
    }
}
