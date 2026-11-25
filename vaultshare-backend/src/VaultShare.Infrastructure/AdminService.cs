using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VaultShare.Application;
using VaultShare.Domain;

namespace VaultShare.Infrastructure;

public sealed class AdminService(IVaultDb db, IAuditWriter audit, IObjectStore storage, AuditSigning signing, INotifications notifications)
{
    private async Task CurrentSessionAsync(AuthSession auth, CancellationToken ct)
    {
        await db.ReloadAsync(auth.User, ct);
        await db.ReloadAsync(auth.Session, ct);
        Guard.Against(auth.User.Status != "active" || auth.Session.RevokedAt != null || auth.Session.ExpiresAt <= DateTimeOffset.UtcNow,
            "Your session is no longer active.", "UNAUTHENTICATED", 401);
    }
    public static void Admin(AuthSession auth) => Guard.Against(auth.User.SystemRole != "admin", "Administrator permission is required.", "FORBIDDEN_ROLE", 403);
    public static object User(UserEntity u, bool mfa) => new { u.Id, u.Email, u.DisplayName, u.AvatarUrl, u.Locale, u.Status, u.SystemRole, u.KeyVersion, mfaEnabled = mfa, u.IdleLockMinutes, u.CreatedAt };
    public async Task<PolicyEntity> PolicyAsync(CancellationToken ct = default) =>
        await db.Set<PolicyEntity>().FirstAsync(ct);

    public async Task<object> StorageAsync(AuthSession auth, CancellationToken ct)
    {
        var vaults = await db.Set<VaultEntity>().Where(x => x.OwnerId == auth.UserId).ToListAsync(ct);
        var ids = vaults.Select(x => x.Id).ToArray();
        var files = await db.Set<FileEntity>().Where(x => ids.Contains(x.VaultId)).ToListAsync(ct);
        var fileIds = files.Select(x => x.Id).ToArray();
        var versions = await db.Set<VersionEntity>().Where(x => fileIds.Contains(x.FileId) && x.Committed).ToListAsync(ct);
        var members = await db.Set<MemberEntity>().Where(x => ids.Contains(x.VaultId)).ToListAsync(ct);
        var policy = await PolicyAsync(ct);
        return new
        {
            usedBytes = auth.User.UsedBytes, quotaBytes = auth.User.QuotaBytes,
            reservedBytes = auth.User.ReservedBytes, accounting = "vault-owner",
            overheadBytes = versions.Sum(x => 28L * x.ChunkCount),
            trashBytes = versions.Where(x => files.Any(f => f.Id == x.FileId && f.State == "trashed")).Sum(x => x.CiphertextBytes),
            retentionDays = policy.RetentionDays,
            byVault = vaults.Select(v => new { vaultId = v.Id, name = v.Name,
                sizeBytes = versions.Where(x => files.Any(f => f.Id == x.FileId && f.VaultId == v.Id)).Sum(x => x.CiphertextBytes),
                fileCount = files.Count(f => f.VaultId == v.Id && f.State == "active"),
                versionCount = versions.Count(x => files.Any(f => f.Id == x.FileId && f.VaultId == v.Id)),
                memberCount = members.Count(m => m.VaultId == v.Id) })
        };
    }
    public Task RetentionAsync(AuthSession auth, int days, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await CurrentSessionAsync(auth, ct); Admin(auth);
        Guard.Against(!new[] { 7, 14, 30, 60, 90 }.Contains(days), "Choose 7, 14, 30, 60 or 90 days.");
        var policy = await PolicyAsync(ct); policy.RetentionDays = days;
        foreach (var f in await db.Set<FileEntity>().Where(x => x.State == "trashed" && x.DeletedAt != null).ToListAsync(ct)) f.PurgeAt = f.DeletedAt!.Value.AddDays(days);
        await audit.AppendAsync(auth.UserId, "storage.retention", "user", auth.UserId, ct: ct);
    }, ct);
    public async Task<object> TeamAsync(AuthSession auth, CancellationToken ct)
    {
        var mine = await db.Set<MemberEntity>().Where(x => x.UserId == auth.UserId && x.Status == "active").Select(x => x.VaultId).ToArrayAsync(ct);
        var memberships = await db.Set<MemberEntity>().Where(x => auth.User.SystemRole == "admin" || mine.Contains(x.VaultId)).ToListAsync(ct);
        var ids = memberships.Select(x => x.UserId).Append(auth.UserId).ToArray();
        var users = await db.Set<UserEntity>().Where(x => x.Status != "deleted" && (auth.User.SystemRole == "admin" || ids.Contains(x.Id))).ToListAsync(ct);
        var vaultIds = memberships.Select(x => x.VaultId).Distinct().ToArray();
        var vaults = await db.Set<VaultEntity>().Where(x => vaultIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var userIds = users.Select(x => x.Id).ToArray();
        var factors = await db.Set<FactorEntity>().Where(x => userIds.Contains(x.UserId) && x.Confirmed).ToListAsync(ct);
        return users.Select(u => new { userId = u.Id, u.DisplayName, u.Email, u.SystemRole, u.Status, u.LastActiveAt,
            vaults = memberships.Where(m => m.UserId == u.Id && vaults.ContainsKey(m.VaultId)).Select(m => new { m.VaultId, name = vaults[m.VaultId].Name, m.Role, m.Status }),
            mfa = factors.Where(f => f.UserId == u.Id).Select(f => f.Type).Distinct(), fingerprint = string.IsNullOrEmpty(u.PublicKey) ? null : u.Fingerprint });
    }
    public async Task<object> InvitationsAsync(AuthSession auth, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var invitations = await db.Set<InvitationEntity>().Where(x => x.InvitedBy == auth.UserId && x.Status == "pending" && x.ExpiresAt > now).ToListAsync(ct);
        var ids = invitations.Select(x => x.VaultId).ToArray();
        var vaults = await db.Set<VaultEntity>().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        return invitations.Select(i => new { i.Id, i.Email, i.Role, i.VaultId, vaultName = vaults.GetValueOrDefault(i.VaultId)?.Name ?? "", i.Status, invitedBy = new { id = auth.UserId, auth.User.DisplayName }, i.CreatedAt, i.ExpiresAt });
    }
    private static (string Browser, string Os) DescribeAgent(string agent)
    {
        var browser = agent.Contains("Edg/") ? "Edge" : agent.Contains("Firefox/") ? "Firefox" : agent.Contains("Chrome/") ? "Chrome" : agent.Contains("Safari/") ? "Safari" : "Browser";
        var os = agent.Contains("Windows") ? "Windows" : agent.Contains("Android") ? "Android" : agent.Contains("iPhone") || agent.Contains("iPad") ? "iOS" : agent.Contains("Macintosh") ? "macOS" : agent.Contains("Linux") ? "Linux" : "Unknown device";
        return (browser, os);
    }

    public async Task<object> OverviewAsync(AuthSession auth, CancellationToken ct)
    {
        Admin(auth); var now = DateTimeOffset.UtcNow; var since = now.AddDays(-14);
        var users = await db.Set<UserEntity>().Where(x => x.Status != "deleted").ToListAsync(ct);
        var activeUserIds = users.Where(x => x.Status != "disabled").Select(x => x.Id).ToHashSet();
        var sessions = await db.Set<SessionEntity>().Select(x => new { x.UserId, x.RevokedAt, x.ExpiresAt }).ToListAsync(ct);
        var vaultsCount = await db.Set<VaultEntity>().CountAsync(ct);
        var files = await db.Set<FileEntity>().Select(x => new { x.State }).ToListAsync(ct);
        var committedVersions = await db.Set<VersionEntity>().CountAsync(x => x.Committed, ct);
        var activeShares = await db.Set<ShareEntity>().CountAsync(x => x.ExpiresAt == null || x.ExpiresAt > now, ct);
        var activeLinks = await db.Set<LinkEntity>().CountAsync(x => !x.Revoked && x.ExpiresAt > now, ct);
        var events = await db.Set<AuditEntryEntity>().Where(x => x.Timestamp >= since).Select(x => new { x.Timestamp, x.Action }).ToListAsync(ct);
        var factors = await db.Set<FactorEntity>().Where(x => x.Confirmed).Select(x => x.UserId).Distinct().CountAsync(ct);
        var grants = await (from m in db.Set<MemberEntity>() join u in db.Set<UserEntity>() on m.UserId equals u.Id join v in db.Set<VaultEntity>() on m.VaultId equals v.Id where m.Status == "pending" select new { displayName = u.DisplayName, vaultName = v.Name, since = m.CreatedAt }).ToListAsync(ct);
        var expiry = now.AddDays(14);
        var expiring = await db.Set<ShareEntity>().CountAsync(x => x.ExpiresAt > now && x.ExpiresAt <= expiry, ct);
        var policy = await PolicyAsync(ct);
        return new {
            accounts = new { total = users.Count, active = users.Count(x => x.Status == "active"), pendingKeys = users.Count(x => x.Status is "pendingKeys" or "pendingMfa"), disabled = users.Count(x => x.Status == "disabled") },
            sessions = new { active = sessions.Count(x => x.RevokedAt == null && x.ExpiresAt > now && activeUserIds.Contains(x.UserId)), totalLogins = sessions.Count, uniqueLoggedInUsers = sessions.Select(x => x.UserId).Distinct().Count() },
            vaults = new { total = vaultsCount, activeFiles = files.Count(x => x.State == "active"), trashedFiles = files.Count(x => x.State == "trashed"), totalVersions = committedVersions, activeShares, activeLinks },
            storage = new { usedBytes = users.Sum(x => x.UsedBytes), quotaBytes = users.Sum(x => x.QuotaBytes) },
            activity = Enumerable.Range(0, 14).Select(i => { var date = now.AddDays(i - 13).ToString("yyyy-MM-dd"); var daily = events.Where(e => e.Timestamp.ToString("yyyy-MM-dd") == date); return new { date, logins = daily.Count(e => e.Action == "auth.login"), uploads = daily.Count(e => e.Action is "file.upload" or "file.version"), downloads = daily.Count(e => e.Action is "file.download" or "link.download"), shares = daily.Count(e => e.Action is "share.grant" or "link.create") }; }),
            health = new { api = "ok", database = "ok", storage = await storage.HealthyAsync(ct) ? "ok" : "down" },
            policy = new { idleLockMinutes = 15, trashRetentionDays = policy.RetentionDays, policy.LinkMaxDays, policy.MfaRequired },
            security = new { mfaEnrolled = factors, pendingKeyExchanges = grants, failedSignIns7d = events.Count(x => x.Action == "auth.login_failed" && x.Timestamp >= now.AddDays(-7)), sharesExpiring14d = expiring }
        };
    }

    public async Task<object[]> AllSessionsAsync(AuthSession auth, CancellationToken ct)
    {
        Admin(auth);
        var now = DateTimeOffset.UtcNow;
        var rows = await db.Set<SessionEntity>().OrderByDescending(x => x.CreatedAt).Take(250).ToListAsync(ct);
        var userIds = rows.Select(x => x.UserId).Distinct().ToArray();
        var users = await db.Set<UserEntity>().Where(x => userIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        return rows
            .Select(s =>
            {
                var u = users.GetValueOrDefault(s.UserId);
                var (browser, os) = DescribeAgent(s.UserAgent);
                var isActive = s.RevokedAt == null && s.ExpiresAt > now && u != null && u.Status != "disabled" && u.Status != "deleted";
                return new
                {
                    s.Id,
                    s.UserId,
                    displayName = u?.DisplayName ?? "Deleted account",
                    email = u?.Email ?? "",
                    systemRole = u?.SystemRole ?? "user",
                    userStatus = u?.Status ?? "deleted",
                    device = $"{os} · {browser}",
                    browser,
                    os,
                    s.IpMasked,
                    s.MfaSatisfied,
                    trusted = s.Remember,
                    active = isActive,
                    current = s.Id == auth.SessionId,
                    createdAt = Wire.Date(s.CreatedAt),
                    lastActiveAt = Wire.Date(s.LastActiveAt),
                    expiresAt = Wire.Date(s.ExpiresAt),
                    revokedAt = s.RevokedAt.HasValue ? Wire.Date(s.RevokedAt.Value) : null
                };
            })
            .OrderByDescending(x => x.current)
            .ThenByDescending(x => x.active)
            .ThenByDescending(x => x.lastActiveAt)
            .Cast<object>()
            .ToArray();
    }

    public Task RevokeUserSessionAsync(AuthSession auth, Guid sessionId, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await CurrentSessionAsync(auth, ct);
        Admin(auth);
        Guard.Against(sessionId == auth.SessionId, "Use sign out to end your current session.", "CURRENT_SESSION", 409);
        var session = await db.Set<SessionEntity>().SingleOrDefaultAsync(x => x.Id == sessionId, ct)
            ?? throw new ApiException(404, "NOT_FOUND", "Session not found.");
        if (session.RevokedAt == null)
        {
            session.RevokedAt = DateTimeOffset.UtcNow;
            await audit.AppendAsync(auth.UserId, "session.revoke", "session", sessionId, ct: ct);
        }
    }, ct);

    public async Task<object[]> AllVaultsAsync(AuthSession auth, CancellationToken ct)
    {
        Admin(auth);
        var vaults = await db.Set<VaultEntity>().OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
        var vaultIds = vaults.Select(x => x.Id).ToArray();
        var ownerIds = vaults.Select(x => x.OwnerId).Distinct().ToArray();
        var owners = await db.Set<UserEntity>().Where(x => ownerIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var members = await db.Set<MemberEntity>().Where(x => vaultIds.Contains(x.VaultId)).Select(x => new { x.VaultId, x.Status }).ToListAsync(ct);
        var files = await db.Set<FileEntity>().Where(x => vaultIds.Contains(x.VaultId)).Select(x => new { x.Id, x.VaultId, x.State }).ToListAsync(ct);
        var fileIds = files.Select(x => x.Id).ToArray();
        var versions = await db.Set<VersionEntity>().Where(x => fileIds.Contains(x.FileId) && x.Committed).Select(x => new { x.FileId, x.CiphertextBytes }).ToListAsync(ct);
        var fileVaultMap = files.ToDictionary(x => x.Id, x => x.VaultId);
        return vaults.Select(v =>
        {
            var owner = owners.GetValueOrDefault(v.OwnerId);
            var vFiles = files.Where(f => f.VaultId == v.Id).ToList();
            var vVersions = versions.Where(ver => fileVaultMap.GetValueOrDefault(ver.FileId) == v.Id).ToList();
            return (object)new
            {
                v.Id,
                v.Name,
                v.Description,
                v.OwnerId,
                ownerName = owner?.DisplayName ?? "Deleted account",
                ownerEmail = owner?.Email ?? "",
                memberCount = members.Count(m => m.VaultId == v.Id && m.Status == "active"),
                pendingMemberCount = members.Count(m => m.VaultId == v.Id && m.Status == "pending"),
                activeFileCount = vFiles.Count(f => f.State == "active"),
                trashedFileCount = vFiles.Count(f => f.State == "trashed"),
                versionCount = vVersions.Count,
                ciphertextBytes = vVersions.Sum(ver => ver.CiphertextBytes),
                createdAt = Wire.Date(v.CreatedAt)
            };
        }).ToArray();
    }

    public async Task<object> UsersAsync(AuthSession auth, string? q, int page, int pageSize, CancellationToken ct)
    {
        Admin(auth); page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
        var now = DateTimeOffset.UtcNow;
        var query = db.Set<UserEntity>().Where(x => x.Status != "deleted");
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            Guard.Against(term.Length > 120 || term.Any(char.IsControl), "Search query is invalid or too long.");
            var escaped = term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");
            var pattern = $"%{escaped}%";
            query = query.Where(x => EF.Functions.Like(x.Email, pattern, "\\") || EF.Functions.Like(x.DisplayName, pattern, "\\"));
        }
        var total = await query.CountAsync(ct); var users = await query.OrderBy(x => x.Email).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var ids = users.Select(x => x.Id).ToArray();
        var factors = await db.Set<FactorEntity>().Where(x => ids.Contains(x.UserId) && x.Confirmed).ToListAsync(ct);
        var sessions = await db.Set<SessionEntity>().Where(x => ids.Contains(x.UserId)).Select(x => new { x.UserId, x.RevokedAt, x.ExpiresAt }).ToListAsync(ct);
        var memberships = await db.Set<MemberEntity>().Where(x => ids.Contains(x.UserId) && x.Status == "active").Select(x => new { x.UserId, x.VaultId }).ToListAsync(ct);
        return new
        {
            items = users.Select(u => new
            {
                u.Id,
                u.Email,
                u.DisplayName,
                u.Status,
                u.SystemRole,
                storageBytes = u.UsedBytes,
                u.CreatedAt,
                u.LastActiveAt,
                fingerprint = string.IsNullOrEmpty(u.PublicKey) ? null : u.Fingerprint,
                mfa = factors.Where(f => f.UserId == u.Id).Select(f => f.Type).Distinct(),
                activeSessions = u.Status == "disabled" ? 0 : sessions.Count(s => s.UserId == u.Id && s.RevokedAt == null && s.ExpiresAt > now),
                loginCount = sessions.Count(s => s.UserId == u.Id),
                vaultCount = memberships.Count(m => m.UserId == u.Id)
            }),
            total,
            page,
            pageSize
        };
    }
    public Task PatchUserAsync(AuthSession auth, Guid id, string? status, string? systemRole, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await CurrentSessionAsync(auth, ct); Admin(auth);
        Guard.Against(id == auth.UserId, "Use account settings for your own account.", "FORBIDDEN_ROLE", 403);
        var user = await db.Set<UserEntity>().FindAsync([id], ct) ?? throw new ApiException(404, "NOT_FOUND", "Account not found.");
        Guard.Against(user.Status == "deleted", "Account not found.", "NOT_FOUND", 404);
        Guard.Against(status != null && status is not ("active" or "disabled"), "Invalid status.");
        Guard.Against(systemRole != null && systemRole is not ("user" or "admin" or "auditor"), "Invalid system role.");
        var reactivating = user.Status == "disabled" && status == "active";
        if (user.SystemRole == "admin" && user.Status == "active" && (status == "disabled" || (systemRole != null && systemRole != "admin")))
            Guard.Against(await db.Set<UserEntity>().CountAsync(x => x.SystemRole == "admin" && x.Status == "active", ct) <= 1, "The last administrator cannot be removed.", "STATE_CONFLICT", 409);
        if (systemRole != null) user.SystemRole = systemRole;
        if (status == "active") user.Status = !user.EmailVerified || user.PublicKey == "" ? "pendingKeys" : await db.Set<FactorEntity>().AnyAsync(x => x.UserId == id && x.Confirmed, ct) ? "active" : "pendingMfa";
        if (status == "disabled") user.Status = "disabled";
        if (status == "disabled" || systemRole != null)
            foreach (var session in await db.Set<SessionEntity>().Where(x => x.UserId == id && x.RevokedAt == null).ToListAsync(ct)) session.RevokedAt = DateTimeOffset.UtcNow;
        if (reactivating) await ReconcileReactivationAsync(auth.UserId, user, ct);
        await audit.AppendAsync(auth.UserId, "admin.user", "user", id, ct: ct);
    }, ct);

    private async Task ReconcileReactivationAsync(Guid actorId, UserEntity user, CancellationToken ct)
    {
        var memberships = await db.Set<MemberEntity>().Where(x => x.UserId == user.Id).ToListAsync(ct);
        var shares = await db.Set<ShareEntity>().Where(x => x.UserId == user.Id).ToListAsync(ct);
        var memberVaultIds = memberships.Select(x => x.VaultId).ToArray();
        var sharedFileIds = shares.Select(x => x.FileId).ToArray();
        var files = await db.Set<FileEntity>().Where(x => memberVaultIds.Contains(x.VaultId) || sharedFileIds.Contains(x.Id)).ToListAsync(ct);
        foreach (var vaultId in files.Select(x => x.VaultId).Concat(memberVaultIds).Distinct().Order())
            await db.LockAsync("vault:" + vaultId, ct);
        foreach (var fileId in files.Select(x => x.Id).Order()) await db.LockAsync("file:" + fileId, ct);
        var fileIds = files.Select(x => x.Id).ToArray();
        // Historical and trashed versions have the same envelope requirement as current content.
        var versions = await db.Set<VersionEntity>().Where(x => fileIds.Contains(x.FileId) && x.Committed)
            .Select(x => new { x.Id, x.FileId }).ToListAsync(ct);
        var versionIds = versions.Select(x => x.Id).ToArray();
        var held = (await db.Set<WrappedKeyEntity>().Where(x => x.UserId == user.Id && x.KeyVersion == user.KeyVersion &&
            versionIds.Contains(x.VersionId)).Select(x => x.VersionId).ToListAsync(ct)).ToHashSet();
        var ready = user.Status == "active" && !string.IsNullOrEmpty(user.PublicKey);
        var grants = await db.Set<PendingGrantEntity>().Where(x => x.UserId == user.Id).ToListAsync(ct);
        var affectedVaults = new HashSet<Guid>();
        foreach (var member in memberships)
        {
            var vaultFileIds = files.Where(x => x.VaultId == member.VaultId).Select(x => x.Id).ToHashSet();
            var missing = versions.Any(x => vaultFileIds.Contains(x.FileId) && !held.Contains(x.Id));
            // Accounts returning to onboarding cannot receive new upload envelopes yet. Keep their
            // memberships pending until a browser grants the final, current version set.
            if (ready && !missing && member.Status == "active") continue;
            var changed = member.Status != "pending";
            member.Status = "pending";
            if (!grants.Any(x => x.VaultId == member.VaultId))
            {
                var grant = new PendingGrantEntity { UserId = user.Id, VaultId = member.VaultId };
                db.Set<PendingGrantEntity>().Add(grant);
                grants.Add(grant);
                changed = true;
            }
            if (!changed) continue;
            affectedVaults.Add(member.VaultId);
            await audit.AppendAsync(actorId, "member.revoke", "vault", member.VaultId, member.VaultId, ct);
            await notifications.SendAsync(user.Id, "security.recovery", "security", "Vault access needs a fresh key grant",
                "Your account was reactivated. An authorized vault member must supply the missing encrypted keys before this vault can be opened. Ownership and stored data are unchanged.",
                link: "/vaults/" + member.VaultId, ct: ct);
        }
        foreach (var share in shares)
        {
            var file = files.SingleOrDefault(x => x.Id == share.FileId);
            if (file == null || (ready && !versions.Any(x => x.FileId == file.Id && !held.Contains(x.Id)))) continue;
            db.Set<ShareEntity>().Remove(share);
            affectedVaults.Add(file.VaultId);
            // Keep existing membership envelopes for the pending-grant workflow. With no
            // membership, the removed share is the last possible access path for this file.
            if (!memberships.Any(x => x.VaultId == file.VaultId))
            {
                var ids = versions.Where(x => x.FileId == file.Id).Select(x => x.Id).ToArray();
                db.Set<WrappedKeyEntity>().RemoveRange(await db.Set<WrappedKeyEntity>().Where(x => x.UserId == user.Id && ids.Contains(x.VersionId)).ToListAsync(ct));
            }
            db.Set<FavoriteEntity>().RemoveRange(await db.Set<FavoriteEntity>().Where(x => x.UserId == user.Id && x.FileId == file.Id).ToListAsync(ct));
            await audit.AppendAsync(actorId, "share.revoke", "file", file.Id, file.VaultId, ct);
            await notifications.SendAsync(user.Id, "security.recovery", "security", "Access to {file} needs a fresh grant",
                "Your account was reactivated, but this share did not include every required encrypted key. A vault owner or manager must grant access again.", file.Id, ct: ct);
        }
        foreach (var vaultId in affectedVaults)
        {
            var managers = await (from member in db.Set<MemberEntity>() join manager in db.Set<UserEntity>() on member.UserId equals manager.Id
                                  where member.VaultId == vaultId && member.UserId != user.Id && member.Status == "active" &&
                                        (member.Role == "owner" || member.Role == "manager") && manager.Status == "active"
                                  select member.UserId).Distinct().ToListAsync(ct);
            foreach (var managerId in managers)
                await notifications.SendAsync(managerId, "share.role", "access", "Reactivated account needs a key grant",
                    $"{user.DisplayName} needs current encrypted keys. Complete the pending vault grant, or share the affected file again if the account is not a member.",
                    link: "/vaults/" + vaultId + "/members", ct: ct);
        }
    }

    public async Task<IQueryable<AuditEntryEntity>> AuditScopeAsync(AuthSession auth, Guid? vaultId, CancellationToken ct)
    {
        var query = db.Set<AuditEntryEntity>().AsNoTracking();
        if (auth.User.SystemRole is not ("admin" or "auditor"))
        {
            if (vaultId.HasValue)
                Guard.Against(!await db.Set<MemberEntity>().AnyAsync(x => x.UserId == auth.UserId && x.VaultId == vaultId && x.Status == "active" && (x.Role == "owner" || x.Role == "manager"), ct), "Vault not found.", "NOT_FOUND", 404);
            else query = query.Where(x => x.ActorId == auth.UserId);
        }
        if (vaultId.HasValue) query = query.Where(x => x.VaultId == vaultId);
        return query;
    }
    public async Task<object[]> AuditDtosAsync(List<AuditEntryEntity> entries, CancellationToken ct)
    {
        var ids = entries.Where(x => x.ActorId.HasValue).Select(x => x.ActorId!.Value).Distinct().ToArray();
        var users = await db.Set<UserEntity>().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        return entries.Select(e => (object)new { e.Seq, timestamp = Wire.Date(e.Timestamp), e.ActorId, actorName = e.ActorId.HasValue ? users.GetValueOrDefault(e.ActorId.Value)?.DisplayName ?? "deleted account" : null, e.Action, e.ResourceType, e.ResourceId, e.PrevHash, e.Hash }).ToArray();
    }
    public async Task<object> AuditAsync(AuthSession auth, Guid? vaultId, Guid? actorId, string? action, DateTimeOffset? from, DateTimeOffset? to, int page, int pageSize, long? headSeq, CancellationToken ct)
    {
        var query = await AuditScopeAsync(auth, vaultId, ct);
        Guard.Against(headSeq < 0, "The audit snapshot must be a nonnegative sequence number.");
        var currentHead = await query.Select(x => (long?)x.Seq).MaxAsync(ct) ?? 0;
        var snapshot = Math.Min(headSeq ?? currentHead, currentHead);
        query = query.Where(x => x.Seq <= snapshot);
        if (actorId.HasValue) query = query.Where(x => x.ActorId == actorId);
        if (!string.IsNullOrEmpty(action)) query = query.Where(x => x.Action == action);
        if (from.HasValue) query = query.Where(x => x.Timestamp >= from);
        if (to.HasValue) query = query.Where(x => x.Timestamp <= to);
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 2000);
        var total = await query.CountAsync(ct);
        var entries = await query.OrderByDescending(x => x.Seq).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new { items = await AuditDtosAsync(entries, ct), total, page, pageSize, headSeq = snapshot };
    }
    public async Task<object[]> AnchorsAsync(CancellationToken ct) => (await db.Set<AuditAnchorEntity>().OrderBy(x => x.Date).ToListAsync(ct)).Select(a => (object)new { a.Date, a.HeadSeq, a.HeadHash, a.Signature, a.PublicKey }).ToArray();
    public async Task<object> ExportAsync(AuthSession auth, Guid? vaultId, Guid? actorId, string? action, DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        Guard.Against(auth.User.SystemRole is not ("admin" or "auditor"), "Audit export requires an administrator or auditor.", "FORBIDDEN_ROLE", 403);
        return await db.TransactionAsync(async () =>
        {
            await CurrentSessionAsync(auth, ct);
            Guard.Against(auth.User.SystemRole is not ("admin" or "auditor"), "Audit export requires an administrator or auditor.", "FORBIDDEN_ROLE", 403);
            await audit.AppendAsync(auth.UserId, "audit.export", "user", auth.UserId, vaultId, ct);
            var query = await AuditScopeAsync(auth, vaultId, ct);
            if (actorId.HasValue) query = query.Where(x => x.ActorId == actorId);
            if (action != null) query = query.Where(x => x.Action == action);
            if (from.HasValue) query = query.Where(x => x.Timestamp >= from);
            if (to.HasValue) query = query.Where(x => x.Timestamp <= to);
            var entries = await AuditDtosAsync(await query.OrderBy(x => x.Seq).ToListAsync(ct), ct);
            var anchors = await AnchorsAsync(ct);
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            var payload = JsonSerializer.SerializeToUtf8Bytes(new { entries, anchors }, options);
            return (object)new { entries, anchors, signature = signing.Sign(payload), publicKey = signing.PublicKey, signingVersion = 1, signedPayload = Convert.ToBase64String(payload) };
        }, ct);
    }
}
