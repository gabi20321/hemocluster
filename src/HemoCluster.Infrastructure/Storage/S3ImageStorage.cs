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
            Timeout = TimeSpan.FromSeconds(30)
        });

    public Task SaveAsync(string storageKey, Stream content, CancellationToken cancellationToken) =>
        _client.PutObjectAsync(
            new PutObjectRequest
            {
                BucketName = _bucket,
                Key = storageKey,
                InputStream = content,
                AutoCloseStream = false
            },
            cancellationToken);

    public async Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken)
    {
        try
        {
            return (await _client.GetObjectAsync(_bucket, storageKey, cancellationToken)).ResponseStream;
        }
        // a missing bucket is also a 404, but it is a setup error and must not look like a missing image
        catch (AmazonS3Exception exception)
            when (exception.StatusCode == HttpStatusCode.NotFound && exception.ErrorCode == "NoSuchKey")
        {
            return null;
        }
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken) =>
        _client.DeleteObjectAsync(_bucket, storageKey, cancellationToken);

    public void Dispose() => _client.Dispose();
}
