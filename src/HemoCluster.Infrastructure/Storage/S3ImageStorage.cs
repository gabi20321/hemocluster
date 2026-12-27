using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using HemoCluster.Application.Storage;
using Microsoft.Extensions.Options;

namespace HemoCluster.Infrastructure.Storage;

/// <summary>Works with any S3-compatible server, such as MinIO.</summary>
public sealed class S3ImageStorage(IOptions<ImageStorageOptions> options) : IImageStorage, IDisposable
{
    private readonly string _bucket = options.Value.Bucket;

    private readonly AmazonS3Client _client = new(
        new BasicAWSCredentials(options.Value.AccessKey, options.Value.SecretKey),
        new AmazonS3Config
        {
            ServiceURL = options.Value.ServiceUrl,
            // bucket names as subdomains would need dns entries
            ForcePathStyle = true,
            // the storage is close by, so a slow answer means trouble and the user should hear about it soon
            // windows needs 2 seconds to give up on ipv6 when the address is "localhost"
            ConnectTimeout = TimeSpan.FromSeconds(3),
            Timeout = TimeSpan.FromSeconds(10),
            MaxErrorRetry = 1
        });

    public Task SaveAsync(string storageKey, Stream content, CancellationToken cancellationToken) =>
        CallAsync(
            () => _client.PutObjectAsync(
                new PutObjectRequest
                {
                    BucketName = _bucket,
                    Key = storageKey,
                    InputStream = content,
                    AutoCloseStream = false
                },
                cancellationToken),
            cancellationToken);

    public async Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        try
        {
            var response = await CallAsync(
                () => _client.GetObjectAsync(_bucket, storageKey, cancellationToken), cancellationToken);
            return response.ResponseStream;
        }
        // a missing bucket is also a 404, but it is a setup error and must not look like a missing image
        catch (AmazonS3Exception exception)
            when (exception.StatusCode == HttpStatusCode.NotFound && exception.ErrorCode == "NoSuchKey")
        {
            return null;
        }
    }

    public async Task<bool> ExistsAsync(string storageKey, CancellationToken cancellationToken)
    {
        try
        {
            await CallAsync(
                () => _client.GetObjectMetadataAsync(_bucket, storageKey, cancellationToken), cancellationToken);
            return true;
        }
        // this request has no body that could tell a missing bucket apart, but saving to it fails right after
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken) =>
        CallAsync(() => _client.DeleteObjectAsync(_bucket, storageKey, cancellationToken), cancellationToken);

    public Task EnsureReachableAsync(CancellationToken cancellationToken) =>
        CallAsync(
            () => _client.HeadBucketAsync(new HeadBucketRequest { BucketName = _bucket }, cancellationToken),
            cancellationToken);

    public void Dispose() => _client.Dispose();

    private static async Task<T> CallAsync<T>(Func<Task<T>> call, CancellationToken cancellationToken)
    {
        try
        {
            return await call();
        }
        // no status code means that no answer arrived at all
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested
            && exception is HttpRequestException or HttpIOException or TimeoutException or OperationCanceledException
                or AmazonServiceException { StatusCode: 0 or >= HttpStatusCode.InternalServerError })
        {
            throw new StorageUnavailableException(exception);
        }
    }
}
