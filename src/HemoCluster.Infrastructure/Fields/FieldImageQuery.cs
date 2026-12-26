using HemoCluster.Application.Storage;
using Npgsql;

namespace HemoCluster.Infrastructure.Fields;

public sealed record FieldImage(Stream Content, string ContentType);

public sealed class FieldImageQuery(NpgsqlDataSource dataSource, IImageStorage storage)
{
    /// <summary>Returns null when the field or its file does not exist.</summary>
    public async Task<FieldImage?> ExecuteAsync(Guid fieldId, CancellationToken cancellationToken)
    {
        string? storageKey;
        // return the connection to the pool before the image is streamed
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken))
        {
            storageKey = await connection.FindStorageKeyAsync(fieldId, cancellationToken);
        }

        if (storageKey is null || await storage.OpenReadAsync(storageKey, cancellationToken) is not { } content)
        {
            return null;
        }

        // uploads only accept png and jpeg, and the key keeps the validated extension
        var contentType = storageKey.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg";
        return new FieldImage(content, contentType);
    }
}
