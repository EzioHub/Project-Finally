using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VaultShare.Application;
using VaultShare.Domain;

namespace VaultShare.Infrastructure;

public sealed class AuditOptions
{
    public string SigningKeyPath { get; set; } = "secrets/audit.pem";
    public string AnchorDirectory { get; set; } = "anchors";
}
public sealed class AuditWriter(IVaultDb db) : IAuditWriter
{
    public static string Hash(long seq, DateTimeOffset timestamp, Guid? actorId, string action, Guid resourceId, string previous)
    {
        var canonical = CanonicalJson(seq, timestamp, actorId, action, resourceId);
        return Convert.ToHexStringLower(SHA256.HashData([.. Convert.FromHexString(previous), .. Encoding.UTF8.GetBytes(canonical)]));
    }
    public static string CanonicalJson(long seq, DateTimeOffset timestamp, Guid? actorId, string action, Guid resourceId) =>
        "{\"seq\":" + seq.ToString(System.Globalization.CultureInfo.InvariantCulture) +
        ",\"timestamp\":" + Quote(Wire.Date(timestamp)) + ",\"actorId\":" + (actorId.HasValue ? Quote(actorId.Value.ToString("D")) : "null") +
        ",\"action\":" + Quote(action) + ",\"resourceId\":" + Quote(resourceId.ToString("D")) + "}";

    // JSON.stringify leaves line separators and valid surrogate pairs literal, and escapes lone surrogates.
    // System.Text.Json encoders escape additional characters, so they cannot define the browser hash bytes.
    private static string Quote(string value)
    {
        var output = new StringBuilder(value.Length + 2).Append('"');
        for (var index = 0; index < value.Length; index++)
        {
            var c = value[index];
            switch (c)
            {
                case '"': output.Append("\\\""); break;
                case '\\': output.Append("\\\\"); break;
                case '\b': output.Append("\\b"); break;
                case '\f': output.Append("\\f"); break;
                case '\n': output.Append("\\n"); break;
                case '\r': output.Append("\\r"); break;
                case '\t': output.Append("\\t"); break;
                default:
                    if (char.IsHighSurrogate(c) && index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]))
                    { output.Append(c).Append(value[++index]); }
                    else if (c < 0x20 || char.IsSurrogate(c)) output.Append("\\u").Append(((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
                    else output.Append(c);
                    break;
            }
        }
        return output.Append('"').ToString();
    }
    public Task AppendAsync(Guid? actorId, string action, string resourceType, Guid resourceId, Guid? vaultId = null, CancellationToken ct = default) => db.TransactionAsync(async () =>
    {
        await db.LockAsync("vaultshare:audit", ct);
        // Flush earlier entries in this transaction before obtaining the next sequence.
        await db.SaveChangesAsync(ct);
        var previous = await db.Set<AuditEntryEntity>().OrderByDescending(x => x.Seq).FirstOrDefaultAsync(ct);
        var entry = new AuditEntryEntity { Seq = (previous?.Seq ?? 0) + 1, Timestamp = DateTimeOffset.UtcNow, ActorId = actorId, Action = action, ResourceType = resourceType, ResourceId = resourceId, VaultId = vaultId, PrevHash = previous?.Hash ?? new string('0', 64) };
        entry.Timestamp = DateTimeOffset.Parse(Wire.Date(entry.Timestamp), System.Globalization.CultureInfo.InvariantCulture);
        entry.Hash = Hash(entry.Seq, entry.Timestamp, actorId, action, resourceId, entry.PrevHash);
        db.Set<AuditEntryEntity>().Add(entry);
        await db.SaveChangesAsync(ct);
    }, ct);
}

public sealed class AuditSigning(IOptions<AuditOptions> settings)
{
    private readonly AuditOptions options = settings.Value;
    public string PublicKey { get { using var rsa = Open(); return Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()); } }
    private RSA Open() { var rsa = RSA.Create(); rsa.ImportFromPem(File.ReadAllText(options.SigningKeyPath)); return rsa; }
    public string Sign(byte[] payload) { using var rsa = Open(); return Convert.ToBase64String(rsa.SignData(payload, HashAlgorithmName.SHA256, RSASignaturePadding.Pss)); }
    public static byte[] AnchorPayload(string date, long headSeq, string headHash) => JsonSerializer.SerializeToUtf8Bytes(new { date, headSeq, headHash });
    public async Task AnchorAsync(IVaultDb db, CancellationToken ct)
    {
        var firstEvent = await db.Set<AuditEntryEntity>().OrderBy(x => x.Seq).Select(x => (DateTimeOffset?)x.Timestamp).FirstOrDefaultAsync(ct);
        if (firstEvent is null) return;
        var lastDay = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);
        var firstDay = DateOnly.FromDateTime(firstEvent.Value.UtcDateTime);
        var existingDates = (await db.Set<AuditAnchorEntity>().Select(x => x.Date).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var processed = 0;
        // Catch up after downtime, but bound each maintenance iteration so delivery/cleanup is not starved.
        for (var day = firstDay; day <= lastDay && processed < 32; day = day.AddDays(1))
        {
            var date = day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            if (existingDates.Contains(date)) continue;
            processed++;
            await db.TransactionAsync(async () =>
            {
                if (await db.Set<AuditAnchorEntity>().AnyAsync(x => x.Date == date, ct)) return;
                var end = new DateTimeOffset(day.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
                var head = await db.Set<AuditEntryEntity>().Where(x => x.Timestamp < end).OrderByDescending(x => x.Seq).FirstOrDefaultAsync(ct);
                if (head is null) return;
                Directory.CreateDirectory(options.AnchorDirectory);
                var path = Path.Combine(options.AnchorDirectory, date + ".json");
                AuditAnchorEntity anchor;
                if (File.Exists(path)) anchor = await ReadAnchorAsync(path, date, head.Seq, head.Hash, ct);
                else
                {
                    anchor = new() { Date = date, HeadSeq = head.Seq, HeadHash = head.Hash,
                        Signature = Sign(AnchorPayload(date, head.Seq, head.Hash)), PublicKey = PublicKey };
                    var bytes = JsonSerializer.SerializeToUtf8Bytes(new { date, headSeq = head.Seq, headHash = head.Hash,
                        signature = anchor.Signature, publicKey = anchor.PublicKey });
                    var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                        {
                            await stream.WriteAsync(bytes, ct);
                            await stream.FlushAsync(ct);
                        }
                        try { File.Move(temporary, path, overwrite: false); }
                        catch (IOException) when (File.Exists(path))
                        {
                            anchor = await ReadAnchorAsync(path, date, head.Seq, head.Hash, ct);
                        }
                    }
                    finally { if (File.Exists(temporary)) File.Delete(temporary); }
                }
                db.Set<AuditAnchorEntity>().Add(anchor);
            }, ct);
        }
    }

    private async Task<AuditAnchorEntity> ReadAnchorAsync(string path, string expectedDate, long expectedSeq, string expectedHash, CancellationToken ct)
    {
        using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(path, ct));
        var value = document.RootElement;
        var anchor = new AuditAnchorEntity { Date = value.GetProperty("date").GetString()!, HeadSeq = value.GetProperty("headSeq").GetInt64(),
            HeadHash = value.GetProperty("headHash").GetString()!, Signature = value.GetProperty("signature").GetString()!, PublicKey = value.GetProperty("publicKey").GetString()! };
        Guard.Against(anchor.Date != expectedDate || anchor.HeadSeq != expectedSeq || anchor.HeadHash != expectedHash || anchor.PublicKey != PublicKey,
            "The external audit anchor conflicts with the database or configured signing key.", "STATE_CONFLICT", 409);
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(anchor.PublicKey), out _);
        Guard.Against(!rsa.VerifyData(AnchorPayload(anchor.Date, anchor.HeadSeq, anchor.HeadHash), Convert.FromBase64String(anchor.Signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pss),
            "The external audit anchor has an invalid signature.", "STATE_CONFLICT", 409);
        // Reuse the original PSS signature after a crash between file publication and SQL commit.
        return anchor;
    }
}
