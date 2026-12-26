using HemoCluster.Application.Storage;
using Microsoft.Extensions.Options;

namespace HemoCluster.Infrastructure.Storage;

public sealed class LocalDiskImageStorage(IOptions<ImageStorageOptions> options) : IImageStorage
{
    private readonly string _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.Value.RootPath));

    public async Task SaveAsync(string storageKey, Stream content, CancellationToken cancellationToken)
    {
        var path = ResolvePath(storageKey);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // createnew guarantees an existing image is never overwritten
        var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        try
        {
            await using (file)
            {
                await content.CopyToAsync(file, cancellationToken);
            }
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = ResolvePath(storageKey);
        try
        {
            return Task.FromResult<Stream?>(
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true));
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return Task.FromResult<Stream?>(null);
        }
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        File.Delete(ResolvePath(storageKey));
        return Task.CompletedTask;
    }

    private string ResolvePath(string storageKey)
    {
        // backslashes and colons (drives, ntfs streams) only have a special meaning on windows
        if (string.IsNullOrWhiteSpace(storageKey) || storageKey.IndexOfAny(['\\', ':', '\0']) >= 0)
        {
            throw new ArgumentException("Invalid storage key.", nameof(storageKey));
        }

        var path = Path.GetFullPath(Path.Combine(_root, storageKey));

        // compare with the trailing separator so a sibling such as "uploads-old" is not accepted
        if (!path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException("Storage key escapes the storage root.", nameof(storageKey));
        }

        return path;
    }
}
