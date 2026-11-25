using System.Text.Json;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MimeKit;
using VaultShare.Application;
using VaultShare.Application.Files;
using VaultShare.Domain;

namespace VaultShare.Infrastructure;

public sealed class MaintenanceWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<MaintenanceWorker> logger) : BackgroundService
{
    private readonly string worker = Guid.NewGuid().ToString("N");
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Workers:Enabled", true)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<IVaultDb>();
                var files = scope.ServiceProvider.GetRequiredService<FileService>();
                await files.ExpireUploadsAsync(stoppingToken);
                await ExpireAccessAsync(db, scope.ServiceProvider.GetRequiredService<IAuditWriter>(), stoppingToken);
                await db.TransactionAsync(async () =>
                {
                    var now = DateTimeOffset.UtcNow;
                    var expired = await db.Set<FileEntity>().Where(f => f.State == "trashed" && f.PurgeAt <= now).Take(25).ToListAsync(stoppingToken);
                    foreach (var file in expired) await files.PurgeCoreAsync(file, null, stoppingToken);
                    foreach (var challenge in await db.Set<ChallengeEntity>().Where(c => c.ExpiresAt < now.AddDays(-1)).Take(500).ToListAsync(stoppingToken)) db.Set<ChallengeEntity>().Remove(challenge);
                }, stoppingToken);
                await scope.ServiceProvider.GetRequiredService<AuditSigning>().AnchorAsync(db, stoppingToken);
                for (var i = 0; i < 50 && !stoppingToken.IsCancellationRequested; i++) if (!await ProcessAsync(stoppingToken)) break;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception e) { logger.LogError("Maintenance iteration failed ({FailureType})", e.GetType().Name); }
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }
    private async Task<bool> ProcessAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IVaultDb>();
        var item = await db.TransactionAsync(async () =>
        {
            var now = DateTimeOffset.UtcNow;
            var found = await db.Set<WorkItemEntity>().Where(x => x.State != "done" && x.State != "dead" && x.AvailableAt <= now && (x.LeaseUntil == null || x.LeaseUntil < now)).OrderBy(x => x.AvailableAt).FirstOrDefaultAsync(ct);
            if (found != null) { found.LeaseOwner = worker; found.LeaseUntil = now.AddMinutes(10); found.State = "running"; found.Attempts++; }
            return found;
        }, ct);
        if (item == null) return false;
        try
        {
            using var doc = JsonDocument.Parse(item.Payload); var p = doc.RootElement;
            var store = scope.ServiceProvider.GetRequiredService<IObjectStore>();
            switch (item.Kind)
            {
                case "mail": await MailAsync(p, ct); break;
                case "delete-object": await store.DeleteAsync(p.GetProperty("key").GetString()!, p.GetProperty("versionId").GetString()!, ct); break;
                case "delete-prefix": await store.DeletePrefixAsync(p.GetProperty("prefix").GetString()!, ct); break;
                case "prune-prefix": await store.PrunePrefixAsync(p.GetProperty("prefix").GetString()!, JsonSerializer.Deserialize<List<StoredObject>>(p.GetProperty("keep"), new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [], ct); break;
                default: throw new InvalidOperationException("Unknown work item type.");
            }
            await db.TransactionAsync(async () =>
            {
                await db.ReloadAsync(item, ct);
                if (item.State == "done" || item.LeaseOwner != worker) return;
                await ReleaseAsync(p, "ownerId", "bytes", "used", db, ct);
                await ReleaseAsync(p, "reservationOwnerId", "reservationBytes", "reserved", db, ct);
                await ReleaseAsync(p, "stagingOwnerId", "stagingBytes", "staging", db, ct);
                if (item.Kind == "delete-prefix" && p.TryGetProperty("sessionId", out var sessionId))
                {
                    var session = await db.Set<UploadSessionEntity>().FindAsync([sessionId.GetGuid()], ct);
                    if (session != null && session.State == "aborted")
                    {
                        db.Set<UploadSessionEntity>().Remove(session);
                        if (session.Kind == "upload")
                        {
                            var version = await db.Set<VersionEntity>().FindAsync([session.VersionId], ct);
                            if (version != null && !version.Committed) db.Set<VersionEntity>().Remove(version);
                            await db.SaveChangesAsync(ct);
                            var file = await db.Set<FileEntity>().FindAsync([session.FileId], ct);
                            if (file?.State == "uploading" && !await db.Set<VersionEntity>().AnyAsync(v => v.FileId == file.Id, ct)) db.Set<FileEntity>().Remove(file);
                        }
                    }
                }
                item.State = "done"; item.LeaseUntil = null; item.Payload = "{}";
            }, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e)
        {
            await db.TransactionAsync(async () =>
            {
                await db.ReloadAsync(item, ct); if (item.LeaseOwner != worker || item.State == "done") return;
                item.State = item.Attempts >= 10 ? "dead" : "pending";
                item.LeaseUntil = null; item.LastError = e.GetType().Name;
                item.AvailableAt = DateTimeOffset.UtcNow.AddSeconds(Math.Min(3600, Math.Pow(2, item.Attempts) * 5));
            }, ct);
            logger.LogWarning("Background work {WorkId} failed ({FailureType})", item.Id, e.GetType().Name);
        }
        return true;
    }
    private static async Task ReleaseAsync(JsonElement payload, string ownerField, string bytesField, string kind, IVaultDb db, CancellationToken ct)
    {
        if (!payload.TryGetProperty(ownerField, out var owner) || owner.ValueKind == JsonValueKind.Null || !payload.TryGetProperty(bytesField, out var bytes)) return;
        var id = owner.GetGuid(); await db.LockAsync("quota:" + id, ct);
        var user = await db.Set<UserEntity>().FindAsync([id], ct); if (user == null) return;
        var amount = Math.Max(0, bytes.GetInt64());
        switch (kind) { case "used": user.UsedBytes = Math.Max(0, user.UsedBytes - amount); break; case "reserved": user.ReservedBytes = Math.Max(0, user.ReservedBytes - amount); break; case "staging": user.RekeyStagingBytes = Math.Max(0, user.RekeyStagingBytes - amount); break; }
    }
    private static Task ExpireAccessAsync(IVaultDb db, IAuditWriter audit, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var share in await db.Set<ShareEntity>().Where(s => s.ExpiresAt <= now).Take(100).ToListAsync(ct))
        {
            var file = await db.Set<FileEntity>().FindAsync([share.FileId], ct);
            if (file != null)
            {
                if (!await db.Set<MemberEntity>().AnyAsync(m => m.VaultId == file.VaultId && m.UserId == share.UserId && m.Status == "active", ct))
                {
                    var versionIds = await db.Set<VersionEntity>().Where(v => v.FileId == file.Id).Select(v => v.Id).ToArrayAsync(ct);
                    db.Set<WrappedKeyEntity>().RemoveRange(await db.Set<WrappedKeyEntity>().Where(k => k.UserId == share.UserId && versionIds.Contains(k.VersionId)).ToListAsync(ct));
                }
                db.Set<ShareEntity>().Remove(share);
                await audit.AppendAsync(null, "share.expire", "file", file.Id, file.VaultId, ct);
            }
        }
        foreach (var link in await db.Set<LinkEntity>().Where(l => !l.Revoked && l.ExpiresAt <= now).Take(100).ToListAsync(ct))
        {
            link.Revoked = true; link.ReWrapped = null;
            var vaultId = await db.Set<FileEntity>().Where(f => f.Id == link.FileId).Select(f => (Guid?)f.VaultId).SingleOrDefaultAsync(ct);
            await audit.AppendAsync(null, "link.expire", "link", link.Id, vaultId, ct);
        }
        foreach (var invitation in await db.Set<InvitationEntity>().Where(i => i.Status == "pending" && i.ExpiresAt <= now).Take(100).ToListAsync(ct))
        { invitation.Status = "expired"; await audit.AppendAsync(null, "invite.expire", "vault", invitation.VaultId, invitation.VaultId, ct); }
    }, ct);
    private async Task MailAsync(JsonElement payload, CancellationToken ct)
    {
        var host = config["Smtp:Host"];
        if (string.IsNullOrWhiteSpace(host) || string.Equals(host, "sandbox", StringComparison.OrdinalIgnoreCase) || string.Equals(host, "disabled", StringComparison.OrdinalIgnoreCase))
            return;
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(config["Smtp:From"] ?? "VaultShare <noreply@localhost>"));
        message.To.Add(MailboxAddress.Parse(payload.GetProperty("to").GetString()!));
        message.Subject = payload.GetProperty("subject").GetString() ?? "VaultShare"; message.Body = new TextPart("plain") { Text = payload.GetProperty("body").GetString() ?? "" };
        using var client = new SmtpClient();
        var secure = Enum.Parse<SecureSocketOptions>(config["Smtp:Security"] ?? "StartTls", true);
        await client.ConnectAsync(host, config.GetValue("Smtp:Port", 587), secure, ct);
        var username = config["Smtp:Username"];
        if (!string.IsNullOrEmpty(username)) await client.AuthenticateAsync(username, config["Smtp:Password"] ?? "", ct);
        await client.SendAsync(message, ct); await client.DisconnectAsync(true, ct);
    }
}
