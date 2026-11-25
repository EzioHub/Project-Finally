using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VaultShare.Application.Files;

/// <summary>Validation of public metadata and ciphertext only; no file key is accepted here.</summary>
public static class FileProtocol
{
    public const int ChunkSize = 4 * 1024 * 1024;
    public const long MaximumFileSize = 5L * 1024 * 1024 * 1024;
    public const int MaximumChunkCount = 1280;
    public const int TagSize = 16;

    public static int ChunkCount(long plaintextBytes) => checked((int)Math.Max(1, (plaintextBytes + ChunkSize - 1) / ChunkSize));
    public static long CiphertextSize(long plaintextBytes) => checked(plaintextBytes + (long)ChunkCount(plaintextBytes) * TagSize);
    public static long ChunkCiphertextSize(long plaintextBytes, int index)
    {
        if (plaintextBytes < 0 || plaintextBytes > MaximumFileSize || index < 0 || index >= ChunkCount(plaintextBytes))
            throw new ArgumentOutOfRangeException(nameof(index));
        return Math.Min(ChunkSize, Math.Max(0, plaintextBytes - (long)index * ChunkSize)) + TagSize;
    }

    public static bool IsBase64(string? value, int bytes)
    {
        if (value is null || value.Length != ((bytes + 2) / 3) * 4) return false;
        try { return Convert.FromBase64String(value).Length == bytes; }
        catch (FormatException) { return false; }
    }

    public static bool IsCiphertext(string? value, int maximumBytes)
    {
        if (string.IsNullOrEmpty(value) || value.Length > ((maximumBytes + 2) / 3) * 4) return false;
        try { var n = Convert.FromBase64String(value).Length; return n >= TagSize && n <= maximumBytes; }
        catch (FormatException) { return false; }
    }

    public static string VersionDigest(IEnumerable<string> chunkDigests)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var value in chunkDigests) hash.AppendData(Convert.FromBase64String(value));
        return Convert.ToBase64String(hash.GetHashAndReset());
    }

    public static string RecipientSnapshot(IEnumerable<RecipientDto> recipients)
    {
        var canonical = string.Join("\n", recipients.OrderBy(x => x.UserId).Select(x =>
            $"{x.UserId:D}|{x.KeyVersion}|{x.PublicKey}"));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    public static string CommitFingerprint(CommitRequest request) => Fingerprint(new
    {
        request.EncName, request.NameIv, request.EncNote, request.NoteIv, request.Digest,
        Chunks = request.Chunks.OrderBy(x => x.Index),
        WrappedKeys = request.WrappedKeys.OrderBy(x => x.UserId)
    });

    public static string RekeyFingerprint(RekeyCommitRequest request) => Fingerprint(new
    {
        request.EncName, request.NameIv, request.EncNote, request.NoteIv, request.Digest,
        Chunks = request.Chunks.OrderBy(x => x.Index),
        WrappedKeys = request.WrappedKeys.OrderBy(x => x.UserId)
    });

    private static string Fingerprint<T>(T request) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
}
