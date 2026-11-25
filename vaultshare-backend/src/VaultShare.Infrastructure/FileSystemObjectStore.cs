using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using VaultShare.Application;

namespace VaultShare.Infrastructure;

public sealed record StoredVersionMeta(string VersionId, long SizeBytes, string ContentType, long CreatedAtTicks);

public sealed class FileSystemObjectStore : IObjectStore
{
    public const long MaxChunkCiphertextBytes = 4L * 1024 * 1024 + 16;
    private readonly StorageOptions options;
    private readonly IHttpContextAccessor? httpAccessor;
    private readonly TimeProvider clock;
    private readonly string objectsRoot;
    private readonly byte[] signingKey;
    private readonly Lock writeSync = new();

    public FileSystemObjectStore(IOptions<StorageOptions> settings, TimeProvider? clock = null, IHttpContextAccessor? httpAccessor = null)
    {
        options = settings.Value;
        this.clock = clock ?? TimeProvider.System;
        this.httpAccessor = httpAccessor;
        var baseDir = Path.IsPathRooted(options.LocalDirectory)
            ? options.LocalDirectory
            : Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), options.LocalDirectory));
        objectsRoot = Path.Combine(baseDir, "objects");
        Directory.CreateDirectory(objectsRoot);
        if (string.IsNullOrWhiteSpace(options.SecretKey) || Encoding.UTF8.GetByteCount(options.SecretKey) < 24)
            throw new InvalidOperationException("Storage:SecretKey must contain at least 24 bytes of secret material for signed object URLs.");
        signingKey = SHA256.HashData(Encoding.UTF8.GetBytes("vaultshare-fs-store-v1|" + options.SecretKey));
    }

    private static bool IsSafeHost(HostString host) =>
        host.HasValue && !string.IsNullOrWhiteSpace(host.Value) && host.Value.Length <= 255 &&
        !host.Value.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '/' or '\\' or '@' or '?' or '#') &&
        Uri.CheckHostName(host.Host) != UriHostNameType.Unknown;

    private string ResolvePublicBaseUrl()
    {
        var http = httpAccessor?.HttpContext;
        var configured = options.PublicEndpoint?.Trim() ?? "";
        if ((string.IsNullOrEmpty(configured) || string.Equals(configured, "auto", StringComparison.OrdinalIgnoreCase) || string.Equals(configured, "same-origin", StringComparison.OrdinalIgnoreCase))
            && http != null && IsSafeHost(http.Request.Host))
        {
            return $"{http.Request.Scheme}://{http.Request.Host}";
        }
        if (configured.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || configured.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return configured.TrimEnd('/');
        if (http != null && IsSafeHost(http.Request.Host))
            return $"{http.Request.Scheme}://{http.Request.Host}";
        return "https://localhost:8443";
    }

    public static string NormalizeKey(string key)
    {
        Guard.Against(string.IsNullOrWhiteSpace(key) || key.Length > 512, "Invalid object key.");
        var trimmed = key.Trim('/');
        Guard.Against(trimmed.Length == 0 || trimmed.Contains('\\') || trimmed.Any(char.IsControl), "Invalid object key.");
        var segments = trimmed.Split('/');
        Guard.Against(segments.Any(s => s.Length == 0 || s is "." or ".."), "Invalid object key.");
        return string.Join('/', segments);
    }

    private static string EncodeKeySegments(string normalizedKey) =>
        string.Join('/', normalizedKey.Split('/').Select(Uri.EscapeDataString));

    private string KeyDirectory(string normalizedKey)
    {
        var combined = Path.GetFullPath(Path.Combine([objectsRoot, .. normalizedKey.Split('/')]));
        var rootPrefix = objectsRoot.EndsWith(Path.DirectorySeparatorChar) ? objectsRoot : objectsRoot + Path.DirectorySeparatorChar;
        Guard.Against(!combined.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase), "Invalid object key path.");
        return combined;
    }

    private string SignCapability(string verb, string normalizedKey, string versionId, long expiresMs, long signedBytes)
    {
        var canonical = string.Create(CultureInfo.InvariantCulture, $"{verb}\n{normalizedKey}\n{versionId}\n{expiresMs}\n{signedBytes}");
        return Convert.ToHexStringLower(HMACSHA256.HashData(signingKey, Encoding.UTF8.GetBytes(canonical)));
    }

    public bool VerifyCapability(string verb, string rawKey, string versionId, long expiresMs, long signedBytes, string signatureHex)
    {
        if (string.IsNullOrWhiteSpace(signatureHex) || signatureHex.Length != 64) return false;
        if (expiresMs <= clock.GetUtcNow().ToUnixTimeMilliseconds()) return false;
        string normalized;
        try { normalized = NormalizeKey(rawKey); }
        catch { return false; }
        byte[] provided;
        try { provided = Convert.FromHexString(signatureHex); }
        catch { return false; }
        var expected = Convert.FromHexString(SignCapability(verb.ToUpperInvariant(), normalized, versionId, expiresMs, signedBytes));
        return CryptographicOperations.FixedTimeEquals(provided, expected);
    }

    public Task<string> PutUrlAsync(string key, DateTimeOffset expiresAt, CancellationToken ct = default)
    {
        var normalized = NormalizeKey(key);
        var exp = expiresAt.ToUnixTimeMilliseconds();
        var sig = SignCapability("PUT", normalized, "", exp, -1);
        var url = $"{ResolvePublicBaseUrl()}/storage/v1/{EncodeKeySegments(normalized)}?X-Amz-Algorithm=VAULTSHARE-HMAC-SHA256&X-Amz-Expires={exp.ToString(CultureInfo.InvariantCulture)}&X-Amz-SignedBytes=-1&X-Amz-Signature={sig}";
        return Task.FromResult(url);
    }

    public Task<string> PutSizedUrlAsync(string key, DateTimeOffset expiresAt, long expectedBytes, CancellationToken ct = default)
    {
        Guard.Against(expectedBytes < 16 || expectedBytes > MaxChunkCiphertextBytes, "Invalid chunk length.");
        var normalized = NormalizeKey(key);
        var exp = expiresAt.ToUnixTimeMilliseconds();
        var sig = SignCapability("PUT", normalized, "", exp, expectedBytes);
        var url = $"{ResolvePublicBaseUrl()}/storage/v1/{EncodeKeySegments(normalized)}?X-Amz-Algorithm=VAULTSHARE-HMAC-SHA256&X-Amz-Expires={exp.ToString(CultureInfo.InvariantCulture)}&X-Amz-SignedBytes={expectedBytes.ToString(CultureInfo.InvariantCulture)}&X-Amz-Signature={sig}";
        return Task.FromResult(url);
    }

    public Task<string> GetUrlAsync(string key, string versionId, DateTimeOffset expiresAt, CancellationToken ct = default)
    {
        var normalized = NormalizeKey(key);
        Guard.Against(string.IsNullOrWhiteSpace(versionId) || versionId.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'), "Invalid object version.");
        var exp = expiresAt.ToUnixTimeMilliseconds();
        var sig = SignCapability("GET", normalized, versionId, exp, -1);
        var url = $"{ResolvePublicBaseUrl()}/storage/v1/{EncodeKeySegments(normalized)}?versionId={Uri.EscapeDataString(versionId)}&X-Amz-Algorithm=VAULTSHARE-HMAC-SHA256&X-Amz-Expires={exp.ToString(CultureInfo.InvariantCulture)}&X-Amz-SignedBytes=-1&X-Amz-Signature={sig}";
        return Task.FromResult(url);
    }

    public async Task<StoredObject> StoreSignedPutAsync(string rawKey, Stream body, string contentType, long signedBytes, CancellationToken ct = default)
    {
        var normalized = NormalizeKey(rawKey);
        var dir = KeyDirectory(normalized);
        Directory.CreateDirectory(dir);
        var versionId = Guid.NewGuid().ToString("N");
        var tempBin = Path.Combine(dir, $".tmp-{versionId}.bin");
        var finalBin = Path.Combine(dir, $"{versionId}.bin");
        var finalMeta = Path.Combine(dir, $"{versionId}.meta.json");
        long written = 0;
        var limit = signedBytes >= 0 ? signedBytes : MaxChunkCiphertextBytes;
        try
        {
            await using (var outStream = new FileStream(tempBin, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                var buffer = new byte[65536];
                int read;
                while ((read = await body.ReadAsync(buffer, ct)) > 0)
                {
                    written += read;
                    if (written > limit || written > MaxChunkCiphertextBytes)
                        throw new ApiException(400, "VALIDATION_FAILED", "Uploaded payload exceeds expected chunk size.");
                    await outStream.WriteAsync(buffer.AsMemory(0, read), ct);
                }
                await outStream.FlushAsync(ct);
            }
            if (signedBytes >= 0 && written != signedBytes)
                throw new ApiException(400, "VALIDATION_FAILED", "Uploaded payload length did not match signed capability.");
            var metaBytes = JsonSerializer.SerializeToUtf8Bytes(new StoredVersionMeta(
                versionId, written, string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType, clock.GetUtcNow().UtcTicks));
            await File.WriteAllBytesAsync(finalMeta, metaBytes, ct);
            File.Move(tempBin, finalBin, overwrite: false);
            lock (writeSync)
            {
                var latestTmp = Path.Combine(dir, $".latest-{versionId}.tmp");
                File.WriteAllText(latestTmp, versionId, Encoding.ASCII);
                File.Move(latestTmp, Path.Combine(dir, "latest.txt"), overwrite: true);
            }
            return new StoredObject(normalized, versionId, written);
        }
        finally
        {
            if (File.Exists(tempBin)) File.Delete(tempBin);
        }
    }

    public async Task<(FileStream Stream, string ContentType, long SizeBytes)?> OpenVersionAsync(string rawKey, string versionId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(versionId) || versionId.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) return null;
        string dir;
        try { dir = KeyDirectory(NormalizeKey(rawKey)); }
        catch { return null; }
        var binPath = Path.Combine(dir, $"{versionId}.bin");
        var metaPath = Path.Combine(dir, $"{versionId}.meta.json");
        if (!File.Exists(binPath)) return null;
        var contentType = "application/octet-stream";
        if (File.Exists(metaPath))
        {
            var meta = JsonSerializer.Deserialize<StoredVersionMeta>(await File.ReadAllBytesAsync(metaPath, ct));
            if (!string.IsNullOrWhiteSpace(meta?.ContentType)) contentType = meta.ContentType;
        }
        var stream = new FileStream(binPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 65536, useAsync: true);
        return (stream, contentType, stream.Length);
    }

    public async Task<ObjectInspection> InspectAsync(string key, CancellationToken ct = default)
    {
        var normalized = NormalizeKey(key);
        var dir = KeyDirectory(normalized);
        var latestPath = Path.Combine(dir, "latest.txt");
        if (!File.Exists(latestPath))
            throw new ApiException(409, "UPLOAD_INCOMPLETE", "An expected ciphertext chunk is missing.");
        var versionId = (await File.ReadAllTextAsync(latestPath, Encoding.ASCII, ct)).Trim();
        var binPath = Path.Combine(dir, $"{versionId}.bin");
        if (string.IsNullOrEmpty(versionId) || !File.Exists(binPath))
            throw new ApiException(409, "UPLOAD_INCOMPLETE", "An expected ciphertext chunk is missing.");
        await using var stream = new FileStream(binPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 65536, useAsync: true);
        Guard.Against(stream.Length < 16 || stream.Length > MaxChunkCiphertextBytes, "The stored chunk has an invalid size.", "UPLOAD_INCOMPLETE", 409);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536];
        var tail = new byte[16];
        long length = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            hash.AppendData(buffer, 0, read);
            if (read >= 16) buffer.AsSpan(read - 16, 16).CopyTo(tail);
            else { tail.AsSpan(read).CopyTo(tail); buffer.AsSpan(0, read).CopyTo(tail.AsSpan(16 - read)); }
            length += read;
        }
        return new ObjectInspection(normalized, versionId, length, hash.GetHashAndReset(), tail);
    }

    public Task DeleteAsync(string key, string versionId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(versionId) || versionId.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) return Task.CompletedTask;
        var normalized = NormalizeKey(key);
        var dir = KeyDirectory(normalized);
        if (!Directory.Exists(dir)) return Task.CompletedTask;
        var binPath = Path.Combine(dir, $"{versionId}.bin");
        var metaPath = Path.Combine(dir, $"{versionId}.meta.json");
        lock (writeSync)
        {
            if (File.Exists(binPath)) File.Delete(binPath);
            if (File.Exists(metaPath)) File.Delete(metaPath);
            if (!Directory.EnumerateFiles(dir, "*.bin").Any())
            {
                var latestPath = Path.Combine(dir, "latest.txt");
                if (File.Exists(latestPath)) File.Delete(latestPath);
                TryCleanEmptyParents(dir);
            }
        }
        return Task.CompletedTask;
    }

    public Task DeletePrefixAsync(string prefix, CancellationToken ct = default) => PrunePrefixAsync(prefix, [], ct);

    public async Task PrunePrefixAsync(string prefix, IReadOnlyList<StoredObject> keep, CancellationToken ct = default)
    {
        Guard.Against(string.IsNullOrWhiteSpace(prefix) || prefix.Length < 16, "Invalid storage prefix.");
        var normalizedPrefix = NormalizeKey(prefix);
        var prefixDir = KeyDirectory(normalizedPrefix);
        if (!Directory.Exists(prefixDir)) return;
        var binFiles = Directory.GetFiles(prefixDir, "*.bin", SearchOption.AllDirectories);
        foreach (var binFile in binFiles)
        {
            ct.ThrowIfCancellationRequested();
            var versionId = Path.GetFileNameWithoutExtension(binFile);
            var keyDir = Path.GetDirectoryName(binFile)!;
            var relativeKey = Path.GetRelativePath(objectsRoot, keyDir).Replace('\\', '/');
            if (!keep.Any(k => string.Equals(NormalizeKey(k.Key), relativeKey, StringComparison.Ordinal) && k.VersionId == versionId))
                await DeleteAsync(relativeKey, versionId, ct);
        }
    }

    public async Task<StoredObject> PutAsync(string key, Stream content, string contentType, CancellationToken ct = default) =>
        await StoreSignedPutAsync(key, content, contentType, -1, ct);

    public Task<bool> HealthyAsync(CancellationToken ct = default)
    {
        try
        {
            Directory.CreateDirectory(objectsRoot);
            return Task.FromResult(Directory.Exists(objectsRoot));
        }
        catch { return Task.FromResult(false); }
    }

    private void TryCleanEmptyParents(string directory)
    {
        var current = Path.GetFullPath(directory);
        var root = Path.GetFullPath(objectsRoot);
        while (!string.Equals(current, root, StringComparison.OrdinalIgnoreCase) && current.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            if (Directory.Exists(current) && !Directory.EnumerateFileSystemEntries(current).Any())
            {
                try { Directory.Delete(current); }
                catch { break; }
            }
            else break;
            var parent = Directory.GetParent(current)?.FullName;
            if (parent == null) break;
            current = parent;
        }
    }
}
