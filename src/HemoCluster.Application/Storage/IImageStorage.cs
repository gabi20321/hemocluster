namespace HemoCluster.Application.Storage;

public interface IImageStorage
{
    Task SaveAsync(string storageKey, Stream content, CancellationToken cancellationToken);

    Task DeleteAsync(string storageKey, CancellationToken cancellationToken);
}
