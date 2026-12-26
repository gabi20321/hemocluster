namespace HemoCluster.Application.Storage;

public interface IImageStorage
{
    Task SaveAsync(string storageKey, Stream content, CancellationToken cancellationToken);

    /// <summary>Returns null when the image does not exist; the caller disposes the stream.</summary>
    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken);

    Task DeleteAsync(string storageKey, CancellationToken cancellationToken);
}
