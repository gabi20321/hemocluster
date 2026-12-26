using Dapper;
using Npgsql;

namespace HemoCluster.Infrastructure.Fields;

internal static class FieldStorageKey
{
    public static Task<string?> FindStorageKeyAsync(
        this NpgsqlConnection connection, Guid fieldId, CancellationToken cancellationToken) =>
        connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT storage_key FROM microscope_fields WHERE id = @fieldId",
            new { fieldId },
            cancellationToken: cancellationToken));
}
