using Dapper;
using HemoCluster.Application.Fields;
using HemoCluster.Application.Storage;
using HemoCluster.Infrastructure.Storage;
using Npgsql;

namespace HemoCluster.Infrastructure.Fields;

public sealed class FieldCellsQuery(NpgsqlDataSource dataSource, IImageStorage storage)
{
    // cells of one worker run share created_at, so this hides boxes from earlier runs of the same field
    private const string CellsSql = """
        SELECT id AS Id,
               bbox_x AS X1,
               bbox_y AS Y1,
               bbox_x + bbox_w AS X2,
               bbox_y + bbox_h AS Y2,
               COALESCE(final_class, predicted_class) AS CellClass,
               predicted_class AS PredictedClass,
               confidence AS Confidence,
               area_um2 AS AreaUm2,
               circularity AS Circularity,
               nc_ratio AS NcRatio,
               model_version AS ModelVersion,
               xmin AS Version
        FROM detected_cells
        WHERE field_id = @fieldId
          AND created_at = (SELECT max(created_at) FROM detected_cells WHERE field_id = @fieldId)
        ORDER BY bbox_y, bbox_x, id
        """;

    /// <summary>Returns null when the field does not exist.</summary>
    public async Task<FieldCellsResponse?> ExecuteAsync(Guid fieldId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        if (await connection.FindStorageKeyAsync(fieldId, cancellationToken) is not { } storageKey)
        {
            return null;
        }

        var cells = await connection.QueryAsync<FieldCell>(
            new CommandDefinition(CellsSql, new { fieldId }, cancellationToken: cancellationToken));

        // return the connection to the pool before the slower image request
        await connection.CloseAsync();

        await using var image = await storage.OpenReadAsync(storageKey, cancellationToken);
        var size = image is null ? null : await ImageSizeReader.ReadAsync(image, cancellationToken);

        return new FieldCellsResponse(fieldId, size?.Width, size?.Height, cells.AsList());
    }
}
