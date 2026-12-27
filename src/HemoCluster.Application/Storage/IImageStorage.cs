namespace HemoCluster.Application.Storage;

/// <summary>Every method throws <see cref="StorageUnavailableException"/> when the storage does not answer.</summary>
public interface IImageStorage
{
    Task SaveAsync(string storageKey, Stream content, CancellationToken cancellationToken);

    /// <summary>Returns null when the image does not exist; the caller disposes the stream.</summary>
    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken);

    Task<bool> ExistsAsync(string storageKey, CancellationToken cancellationToken);

    Task DeleteAsync(string storageKey, CancellationToken cancellationToken);

    /// <summary>Also fails when the bucket is missing or the login is refused.</summary>
    Task EnsureReachableAsync(CancellationToken cancellationToken);
}
