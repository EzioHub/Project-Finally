using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using VaultShare.Application;

namespace VaultShare.Infrastructure;

public sealed class StorageOptions
{
    public string Provider { get; set; } = "Auto";
    public string Endpoint { get; set; } = "http://localhost:9000";
    public string PublicEndpoint { get; set; } = "http://localhost:9000";
    public string AccessKey { get; set; } = "";
    public string SecretKey { get; set; } = "";
    public string Bucket { get; set; } = "vaultshare";
    public string Region { get; set; } = "us-east-1";
    public string LocalDirectory { get; set; } = "App_Data/storage";
}

public sealed class ObjectStore : IObjectStore, IDisposable
{
    private readonly AmazonS3Client client;
    private readonly AmazonS3Client signer;
    private readonly StorageOptions options;
    public ObjectStore(IOptions<StorageOptions> settings)
    {
        options = settings.Value;
        AmazonS3Client Create(string endpoint) => new(options.AccessKey, options.SecretKey,
            new AmazonS3Config { ServiceURL = endpoint, ForcePathStyle = true, AuthenticationRegion = options.Region });
        client = Create(options.Endpoint); signer = Create(options.PublicEndpoint);
    }
    public Task<string> PutUrlAsync(string key, DateTimeOffset expiresAt, CancellationToken ct = default) =>
        signer.GetPreSignedURLAsync(new GetPreSignedUrlRequest { BucketName = options.Bucket, Key = key, Verb = HttpVerb.PUT, Expires = expiresAt.UtcDateTime });
    public Task<string> GetUrlAsync(string key, string versionId, DateTimeOffset expiresAt, CancellationToken ct = default) =>
        signer.GetPreSignedURLAsync(new GetPreSignedUrlRequest { BucketName = options.Bucket, Key = key, VersionId = versionId, Verb = HttpVerb.GET, Expires = expiresAt.UtcDateTime });
    public Task<string> PutSizedUrlAsync(string key, DateTimeOffset expiresAt, long expectedBytes, CancellationToken ct = default)
    {
        Guard.Against(expectedBytes < 16 || expectedBytes > 4L * 1024 * 1024 + 16, "Invalid chunk length.");
        var request = new GetPreSignedUrlRequest { BucketName = options.Bucket, Key = key, Verb = HttpVerb.PUT, Expires = expiresAt.UtcDateTime };
        request.Headers.ContentLength = expectedBytes;
        return signer.GetPreSignedURLAsync(request);
    }
    public async Task<ObjectInspection> InspectAsync(string key, CancellationToken ct = default)
    {
        try
        {
            var head = await client.GetObjectMetadataAsync(options.Bucket, key, ct);
            Guard.Against(head.ContentLength < 16 || head.ContentLength > 4L * 1024 * 1024 + 16, "The stored chunk has an invalid size.", "UPLOAD_INCOMPLETE", 409);
            Guard.Against(string.IsNullOrEmpty(head.VersionId) || head.VersionId == "null", "Storage versioning must be enabled.", "STORAGE_UNAVAILABLE", 503);
            using var obj = await client.GetObjectAsync(new GetObjectRequest { BucketName = options.Bucket, Key = key, VersionId = head.VersionId }, ct);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[65536]; var tail = new byte[16]; long length = 0;
            int read;
            while ((read = await obj.ResponseStream.ReadAsync(buffer, ct)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                if (read >= 16) buffer.AsSpan(read - 16, 16).CopyTo(tail);
                else { tail.AsSpan(read).CopyTo(tail); buffer.AsSpan(0, read).CopyTo(tail.AsSpan(16 - read)); }
                length += read;
            }
            return new(key, head.VersionId, length, hash.GetHashAndReset(), tail);
        }
        catch (AmazonS3Exception e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
        { throw new ApiException(409, "UPLOAD_INCOMPLETE", "An expected ciphertext chunk is missing."); }
    }
    public async Task DeleteAsync(string key, string versionId, CancellationToken ct = default) =>
        await client.DeleteObjectAsync(new DeleteObjectRequest { BucketName = options.Bucket, Key = key, VersionId = versionId }, ct);
    public async Task DeletePrefixAsync(string prefix, CancellationToken ct = default)
        => await PrunePrefixAsync(prefix, [], ct);
    public async Task PrunePrefixAsync(string prefix, IReadOnlyList<StoredObject> keep, CancellationToken ct = default)
    {
        Guard.Against(string.IsNullOrWhiteSpace(prefix) || prefix.Length < 16, "Invalid storage prefix.");
        string? keyMarker = null, versionMarker = null;
        do
        {
            var page = await client.ListVersionsAsync(new ListVersionsRequest { BucketName = options.Bucket, Prefix = prefix.TrimEnd('/') + "/", KeyMarker = keyMarker, VersionIdMarker = versionMarker }, ct);
            foreach (var item in page.Versions ?? [])
                if (!keep.Any(k => k.Key == item.Key && k.VersionId == item.VersionId)) await DeleteAsync(item.Key, item.VersionId, ct);
            keyMarker = page.NextKeyMarker; versionMarker = page.NextVersionIdMarker;
            if (page.IsTruncated != true) break;
        } while (!string.IsNullOrEmpty(keyMarker));
    }
    public async Task<StoredObject> PutAsync(string key, Stream content, string contentType, CancellationToken ct = default)
    {
        var length = content.Length;
        var response = await client.PutObjectAsync(new PutObjectRequest { BucketName = options.Bucket, Key = key, InputStream = content, ContentType = contentType, AutoCloseStream = false }, ct);
        return new(key, response.VersionId, length);
    }
    public async Task<bool> HealthyAsync(CancellationToken ct = default)
    {
        try { var response = await client.GetBucketVersioningAsync(new GetBucketVersioningRequest { BucketName = options.Bucket }, ct); return response.VersioningConfig.Status == VersionStatus.Enabled; }
        catch { return false; }
    }
    public void Dispose() { client.Dispose(); signer.Dispose(); }
}
