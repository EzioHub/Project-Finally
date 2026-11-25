using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VaultShare.Application;
using VaultShare.Domain;

namespace VaultShare.Infrastructure;

public sealed record NotificationKind(string Key, string Group, string Label, string Channels, bool Locked, bool DefaultOn);
public sealed class Notifications(IVaultDb db, SandboxInbox? sandboxInbox = null) : INotifications
{
    public static readonly NotificationKind[] Kinds = [
        new("security.new_sign_in", "security", "Sign-in from a new device", "email + in-app", true, true),
        new("security.failed_factor", "security", "Failed second factor", "email + in-app", true, true),
        new("security.recovery", "security", "Password, recovery kit, codes or factors changed", "email + in-app", true, true),
        new("security.key_rotated", "security", "Key rotation completed", "in-app", false, true),
        new("share.received", "sharing", "Someone shares a file with you", "email + in-app", false, true),
        new("share.role", "sharing", "Your role in a vault changes", "email + in-app", false, true),
        new("share.revoked", "sharing", "Access is revoked from you", "in-app", false, false),
        new("vault.added", "vault", "You were added to a vault", "email + in-app", false, true),
        new("vault.version", "vault", "New version committed", "in-app", false, true),
        new("vault.trash", "vault", "File moved to trash", "in-app", false, false),
        new("vault.quota", "vault", "Storage quota warning", "email + in-app", false, true)
    ];
    public void QueueMail(string to, string subject, string body) =>
        db.Set<WorkItemEntity>().Add(new() { Kind = "mail", Payload = JsonSerializer.Serialize(new { to, subject, body }) });

    public void QueueVerificationMail(string to, string subject, string body)
    {
        QueueMail(to, subject, body);
        sandboxInbox?.Record(to, subject, body);
    }
    public async Task SendAsync(Guid userId, string key, string category, string title, string body, Guid? fileId = null, string? link = null, bool email = false, CancellationToken ct = default)
    {
        var kind = Kinds.FirstOrDefault(x => x.Key == key);
        var pref = await db.Set<NotificationPrefEntity>().SingleOrDefaultAsync(x => x.UserId == userId && x.Key == key, ct);
        if (kind?.Locked != true && !(pref?.Enabled ?? kind?.DefaultOn ?? true)) return;
        db.Set<NotificationEntity>().Add(new() { UserId = userId, Key = key, Category = category, Title = title, Body = body, FileId = fileId, Link = link });
        if (email || kind?.Channels.Contains("email") == true)
        {
            var user = await db.Set<UserEntity>().FindAsync([userId], ct);
            if (user != null) QueueMail(user.Email, title, body);
        }
    }
}
