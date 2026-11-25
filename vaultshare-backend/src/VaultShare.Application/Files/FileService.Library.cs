using Microsoft.EntityFrameworkCore;
using VaultShare.Domain;

namespace VaultShare.Application.Files;

public sealed partial class FileService
{
    public async Task<object> VaultFilesAsync(Guid vaultId, Guid userId, string state, CancellationToken ct = default)
    {
        if (await reads.GetVaultRoleAsync(vaultId, userId, ct) is null) throw Missing("Vault not found.");
        Invalid(state is not ("active" or "trashed"), "State must be active or trashed.");
        var files = await db.Set<FileEntity>().Where(f => f.VaultId == vaultId && f.State == state).OrderByDescending(f => f.UpdatedAt).ToListAsync(ct);
        var items = await reads.MapFilesAsync(files, userId, ct);
        return new { items, total = items.Count };
    }

    public async Task<IReadOnlyList<FileDto>> LibraryAsync(Guid userId, string kind, CancellationToken ct = default)
    {
        var query = reads.AccessibleFiles(userId, kind == "trash" ? "trashed" : "active");
        if (kind == "favorites") query = query.Where(f => db.Set<FavoriteEntity>().Any(x => x.UserId == userId && x.FileId == f.Id));
        var files = await query.OrderByDescending(f => f.UpdatedAt).ToListAsync(ct);
        return await reads.MapFilesAsync(files, userId, ct);
    }

    public async Task<IReadOnlyList<RecentDto>> RecentAsync(Guid userId, int days = 30, CancellationToken ct = default)
    {
        Invalid(days < 1 || days > 365, "Recent history must be between 1 and 365 days.");
        var since = DateTimeOffset.UtcNow.AddDays(-days);
        var access = await db.Set<FileAccessEntity>().Where(x => x.UserId == userId && x.At >= since)
            .OrderByDescending(x => x.At).ToListAsync(ct);
        var recent = access.GroupBy(x => x.FileId).Select(g => g.First()).ToList();
        var ids = recent.Select(x => x.FileId).ToArray();
        var files = await reads.AccessibleFiles(userId).Where(f => ids.Contains(f.Id)).ToListAsync(ct);
        var map = (await reads.MapFilesAsync(files, userId, ct)).ToDictionary(x => x.Id);
        return recent.Where(x => map.ContainsKey(x.FileId)).Select(x => new RecentDto(map[x.FileId], x.At, x.Action)).ToList();
    }

    public Task ClearRecentAsync(Guid userId, CancellationToken ct = default) => db.TransactionAsync(async () =>
    {
        db.Set<FileAccessEntity>().RemoveRange(await db.Set<FileAccessEntity>().Where(x => x.UserId == userId).ToListAsync(ct));
    }, ct);

    public async Task<object> DetailAsync(Guid fileId, Guid userId, CancellationToken ct = default)
    {
        var file = await reads.RequireFileAsync(fileId, userId, ct);
        var dto = await reads.ToFileAsync(file, userId, ct) ?? throw Missing();
        var current = dto.CurrentVersion;
        var members = await db.Set<MemberEntity>().Where(m => m.VaultId == file.VaultId && m.Status == "active").ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var shares = await db.Set<ShareEntity>().Where(s => s.FileId == fileId && (!s.ExpiresAt.HasValue || s.ExpiresAt > now)).ToListAsync(ct);
        var userIds = members.Select(m => m.UserId).Concat(shares.Select(s => s.UserId)).Distinct().ToArray();
        var people = await db.Set<UserEntity>().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
        var holders = (await db.Set<WrappedKeyEntity>().Where(k => k.VersionId == current.Id).Select(k => k.UserId).ToListAsync(ct)).ToHashSet();
        var access = members.Where(m => people.ContainsKey(m.UserId)).Select(m => new FileAccessDto(m.UserId, people[m.UserId].DisplayName, people[m.UserId].Email, m.Role, "vault", holders.Contains(m.UserId)))
            .Concat(shares.Where(s => people.ContainsKey(s.UserId)).Select(s => new FileAccessDto(s.UserId, people[s.UserId].DisplayName, people[s.UserId].Email, s.Role, "share", holders.Contains(s.UserId)))).ToList();
        var auditRows = await db.Set<AuditEntryEntity>().Where(e => e.ResourceId == fileId).OrderByDescending(e => e.Seq).Take(5).ToListAsync(ct);
        var actorIds = auditRows.Where(e => e.ActorId.HasValue).Select(e => e.ActorId!.Value).Distinct().ToArray();
        var actorNames = await db.Set<UserEntity>().Where(u => actorIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var recentActivity = auditRows.Select(e => new { e.Seq, e.Timestamp, e.ActorId,
            actorName = e.ActorId is Guid id ? actorNames.GetValueOrDefault(id, "Deleted account") : null,
            e.Action, e.ResourceType, e.ResourceId, e.PrevHash, e.Hash });
        return new
        {
            file = dto, access, wrappedKeyCount = holders.Count,
            versionCount = await db.Set<VersionEntity>().CountAsync(v => v.FileId == fileId && v.Committed, ct), recentActivity,
            myRole = await reads.GetFileRoleAsync(file, userId, ct), via = await reads.GetVaultRoleAsync(file.VaultId, userId, ct) is null ? "share" : "vault"
        };
    }

    public async Task<IReadOnlyList<VersionDto>> VersionsAsync(Guid fileId, Guid userId, CancellationToken ct = default)
    {
        await reads.RequireFileAsync(fileId, userId, ct);
        var versions = await db.Set<VersionEntity>().Where(v => v.FileId == fileId && v.Committed).OrderByDescending(v => v.VersionNo).ToListAsync(ct);
        var ids = versions.Select(v => v.Id).ToArray();
        var actorIds = versions.Select(v => v.CreatedBy).Distinct().ToArray();
        var names = await db.Set<UserEntity>().Where(u => actorIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var keys = await db.Set<WrappedKeyEntity>().Where(k => ids.Contains(k.VersionId) && k.UserId == userId).ToDictionaryAsync(k => k.VersionId, ct);
        return versions.Select(v => new VersionDto(v.Id, v.VersionNo, v.SizeBytes, v.ChunkCount, v.Digest,
            v.EncNote, v.NoteIv, v.CreatedAt, new(v.CreatedBy, names.GetValueOrDefault(v.CreatedBy, "Deleted account")),
            keys.TryGetValue(v.Id, out var k) ? new(k.VersionId, k.UserId, k.KeyVersion, k.Wrapped) : null)).ToList();
    }

    public Task<DownloadResponse> DownloadAsync(Guid fileId, Guid versionId, Guid userId, CancellationToken ct = default) => db.TransactionAsync(async () =>
    {
        var file = await LockFileAsync(fileId, ct);
        if (file.State is not ("active" or "trashed") || await reads.GetFileRoleAsync(file, userId, ct) is null) throw Missing();
        var v = await db.Set<VersionEntity>().SingleOrDefaultAsync(v => v.Id == versionId && v.FileId == fileId && v.Committed, ct) ?? throw Missing("Version not found.");
        var key = await reads.WrappedKeyAsync(versionId, userId, ct) ?? throw new ApiException(403, "FORBIDDEN_ROLE", "You hold no key for this version.");
        var person = await db.Set<UserEntity>().SingleAsync(u => u.Id == userId, ct);
        if (key.KeyVersion != person.KeyVersion) throw Conflict("The key envelope belongs to a retired user key.");
        var chunks = await reads.DownloadChunksAsync(versionId, ct);
        if (chunks.Count != v.ChunkCount) throw Conflict("Committed storage metadata is incomplete.");
        db.Set<FileAccessEntity>().Add(new() { UserId = userId, FileId = fileId, Action = "download" });
        var share = await db.Set<ShareEntity>().SingleOrDefaultAsync(s => s.FileId == fileId && s.UserId == userId, ct);
        if (share != null) share.LastUsedAt = DateTimeOffset.UtcNow;
        await audit.AppendAsync(userId, "file.download", "file", fileId, file.VaultId, ct);
        return new DownloadResponse(versionId, file.MimeType, v.SizeBytes, v.ChunkCount, key, chunks);
    }, ct);

    public Task<FileDto> RenameAsync(Guid fileId, Guid userId, RenameRequest request, CancellationToken ct = default) => db.TransactionAsync(async () =>
    {
        Invalid(!FileProtocol.IsCiphertext(request.EncName, 16384) || !FileProtocol.IsBase64(request.NameIv, 12), "Invalid encrypted filename.");
        var file = await LockFileAsync(fileId, ct);
        if (file.State != "active" || await reads.GetFileRoleAsync(file, userId, ct) is null) throw Missing();
        Demand(FileReadService.CanWrite(await reads.GetVaultRoleAsync(file.VaultId, userId, ct)));
        var current = await db.Set<VersionEntity>().Where(v => v.FileId == fileId && v.Committed).OrderByDescending(v => v.VersionNo).FirstAsync(ct);
        if (request.VersionId != current.Id || request.VersionDigest != current.Digest) throw Conflict("The current encryption version changed. Reload before renaming.");
        file.EncName = request.EncName;
        file.NameIv = request.NameIv;
        file.UpdatedAt = DateTimeOffset.UtcNow;
        file.UpdatedBy = userId;
        await audit.AppendAsync(userId, "file.rename", "file", fileId, file.VaultId, ct);
        await db.SaveChangesAsync(ct);
        return (await reads.ToFileAsync(file, userId, ct))!;
    }, ct);

    public Task<FileDto> MoveAsync(Guid fileId, Guid userId, MoveRequest request, CancellationToken ct = default) => db.TransactionAsync(async () =>
    {
        var sourceId = await db.Set<FileEntity>().AsNoTracking().Where(f => f.Id == fileId).Select(f => (Guid?)f.VaultId).SingleOrDefaultAsync(ct) ?? throw Missing();
        Invalid(sourceId == request.TargetVaultId, "The file is already in that vault.");
        foreach (var id in new[] { sourceId, request.TargetVaultId }.Order()) await db.LockAsync($"vault:{id}", ct);
        await db.LockAsync($"file:{fileId}", ct);
        var file = await db.Set<FileEntity>().SingleAsync(f => f.Id == fileId, ct);
        await db.ReloadAsync(file, ct);
        if (file.VaultId != sourceId) throw Conflict("File moved during the operation.");
        if (file.State != "active" || await reads.GetVaultRoleAsync(sourceId, userId, ct) is not { } sourceRole) throw Missing();
        var targetRole = await reads.GetVaultRoleAsync(request.TargetVaultId, userId, ct);
        if (targetRole is null) throw Missing("Target vault not found.");
        Demand(FileReadService.CanWrite(sourceRole) && FileReadService.CanWrite(targetRole));
        var source = await db.Set<VaultEntity>().SingleAsync(v => v.Id == sourceId, ct);
        var target = await db.Set<VaultEntity>().SingleAsync(v => v.Id == request.TargetVaultId, ct);
        var versions = await db.Set<VersionEntity>().Where(v => v.FileId == fileId && v.Committed).ToListAsync(ct);
        var recipients = await reads.GetRecipientsAsync(fileId, target.Id, ct);
        var keys = request.WrappedKeys ?? throw new ApiException(400, "VALIDATION_FAILED", "Wrapped keys are required.");
        Invalid(keys.Count != versions.Count * recipients.Count, "Supply one envelope per version and destination recipient.");
        Invalid(keys.Any(k => k is null || !FileProtocol.IsBase64(k.Wrapped, 512)) || keys.Select(k => (k.VersionId, k.UserId)).Distinct().Count() != keys.Count, "Invalid or duplicate wrapped keys.");
        foreach (var version in versions)
            foreach (var r in recipients)
                if (!keys.Any(k => k.VersionId == version.Id && k.VersionDigest == version.Digest && k.UserId == r.UserId && k.KeyVersion == r.KeyVersion))
                    throw Conflict("A version or recipient key changed. Rewrap current data keys and retry.");
        if (source.OwnerId != target.OwnerId)
        {
            var owners = new Dictionary<Guid, UserEntity>();
            foreach (var ownerId in new[] { source.OwnerId, target.OwnerId }.Order()) owners[ownerId] = await QuotaOwnerAsync(ownerId, ct);
            var bytes = versions.Sum(v => v.CiphertextBytes);
            EnsureCapacity(owners[target.OwnerId], bytes);
            if (owners[source.OwnerId].UsedBytes < bytes) throw Conflict("Source storage accounting requires reconciliation.");
            owners[source.OwnerId].UsedBytes -= bytes;
            owners[target.OwnerId].UsedBytes += bytes;
        }
        var ids = versions.Select(v => v.Id).ToArray();
        db.Set<WrappedKeyEntity>().RemoveRange(await db.Set<WrappedKeyEntity>().Where(k => ids.Contains(k.VersionId)).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        foreach (var key in keys) db.Set<WrappedKeyEntity>().Add(new() { VersionId = key.VersionId, UserId = key.UserId, KeyVersion = key.KeyVersion, Wrapped = key.Wrapped });
        file.VaultId = target.Id;
        file.UpdatedAt = DateTimeOffset.UtcNow;
        file.UpdatedBy = userId;
        await audit.AppendAsync(userId, "file.move", "file", fileId, source.Id, ct);
        await audit.AppendAsync(userId, "file.move", "file", fileId, target.Id, ct);
        await db.SaveChangesAsync(ct);
        return (await reads.ToFileAsync(file, userId, ct))!;
    }, ct);

    public Task<FileDto?> ActionAsync(Guid fileId, Guid userId, string action, CancellationToken ct = default) => db.TransactionAsync(async () =>
    {
        var file = await LockFileAsync(fileId, ct);
        if (file.State is not ("active" or "trashed") || await reads.GetFileRoleAsync(file, userId, ct) is null) throw Missing();
        if (action is "favorite" or "unfavorite")
        {
            var existing = await db.Set<FavoriteEntity>().SingleOrDefaultAsync(x => x.FileId == fileId && x.UserId == userId, ct);
            if (existing != null && action == "unfavorite") db.Set<FavoriteEntity>().Remove(existing);
            if (existing == null && action == "favorite") db.Set<FavoriteEntity>().Add(new() { FileId = fileId, UserId = userId });
            return null;
        }
        var role = await reads.GetVaultRoleAsync(file.VaultId, userId, ct);
        Demand(action == "purge" ? FileReadService.CanManage(role) : FileReadService.CanWrite(role));
        if (action == "purge")
        {
            Invalid(file.State != "trashed", "Only trashed files may be purged.");
            await PurgeCoreAsync(file, userId, ct);
            return null;
        }
        if (action == "trash")
        {
            Invalid(file.State != "active", "The file is not active.");
            var days = await db.Set<PolicyEntity>().Select(p => (int?)p.RetentionDays).FirstOrDefaultAsync(ct) ?? 30;
            file.State = "trashed";
            file.DeletedAt = DateTimeOffset.UtcNow;
            file.DeletedBy = userId;
            file.PurgeAt = file.DeletedAt.Value.AddDays(days);
            foreach (var m in await db.Set<MemberEntity>().Where(m => m.VaultId == file.VaultId && m.Status == "active" && m.UserId != userId).ToListAsync(ct))
                await notifications.SendAsync(m.UserId, "vault.trash", "vault", "{file} was moved to trash", "It can be restored until the retention deadline.", file.Id, "/trash", ct: ct);
        }
        else if (action == "restore")
        {
            Invalid(file.State != "trashed", "The file is not in trash.");
            file.State = "active";
            file.DeletedAt = null;
            file.DeletedBy = null;
            file.PurgeAt = null;
        }
        else throw new ApiException(400, "VALIDATION_FAILED", "Unknown file operation.");
        file.UpdatedAt = DateTimeOffset.UtcNow;
        file.UpdatedBy = userId;
        await audit.AppendAsync(userId, "file." + action, "file", fileId, file.VaultId, ct);
        await db.SaveChangesAsync(ct);
        return await reads.ToFileAsync(file, userId, ct);
    }, ct);

    public async Task<BulkResponse> BulkAsync(Guid userId, BulkRequest request, CancellationToken ct = default)
    {
        Invalid(request.Action is not ("trash" or "restore" or "purge" or "favorite" or "unfavorite"), "Unknown bulk operation.");
        Invalid(request.FileIds is null || request.FileIds.Count is < 1 or > 500, "Pick between 1 and 500 files.");
        var done = new List<Guid>();
        var failed = new List<BulkFailure>();
        foreach (var id in request.FileIds!.Distinct())
        {
            try { await ActionAsync(id, userId, request.Action, ct); done.Add(id); }
            catch (ApiException e) { failed.Add(new(id, e.Code)); }
        }
        return new(done, failed);
    }

    // Called only after the caller has checked its role, or by the retention/account cleanup worker.
    // Every S3 generation is queued with its current charged owner before relational metadata is removed.
    public Task PurgeFileAsync(FileEntity file, Guid? actorId, CancellationToken ct = default) => PurgeCoreAsync(file, actorId, ct);

    public async Task PurgeCoreAsync(FileEntity file, Guid? actorId, CancellationToken ct = default)
    {
        var vault = await db.Set<VaultEntity>().SingleAsync(v => v.Id == file.VaultId, ct);
        var versions = await db.Set<VersionEntity>().Where(v => v.FileId == file.Id).ToListAsync(ct);
        var ids = versions.Select(v => v.Id).ToArray();
        var chunks = await db.Set<ChunkEntity>().Where(c => ids.Contains(c.VersionId)).ToListAsync(ct);
        foreach (var c in chunks) QueueObjectDelete(c, ownerId: vault.OwnerId);
        var sessions = await db.Set<UploadSessionEntity>().Where(s => s.FileId == file.Id).ToListAsync(ct);
        foreach (var session in sessions.Where(s => s.State == "pending")) QueueAbortedCleanup(session);
        db.Set<WrappedKeyEntity>().RemoveRange(await db.Set<WrappedKeyEntity>().Where(k => ids.Contains(k.VersionId)).ToListAsync(ct));
        db.Set<ChunkEntity>().RemoveRange(chunks);
        db.Set<UploadSessionEntity>().RemoveRange(sessions);
        db.Set<ShareEntity>().RemoveRange(await db.Set<ShareEntity>().Where(s => s.FileId == file.Id).ToListAsync(ct));
        db.Set<LinkEntity>().RemoveRange(await db.Set<LinkEntity>().Where(s => s.FileId == file.Id).ToListAsync(ct));
        db.Set<FavoriteEntity>().RemoveRange(await db.Set<FavoriteEntity>().Where(s => s.FileId == file.Id).ToListAsync(ct));
        db.Set<FileAccessEntity>().RemoveRange(await db.Set<FileAccessEntity>().Where(s => s.FileId == file.Id).ToListAsync(ct));
        db.Set<VersionEntity>().RemoveRange(versions);
        db.Set<FileEntity>().Remove(file);
        await audit.AppendAsync(actorId, "file.purge", "file", file.Id, file.VaultId, ct);
    }

    public Task ExpireUploadsAsync(CancellationToken ct = default) => db.TransactionAsync(async () =>
    {
        await db.LockAsync("maintenance:expire-uploads", ct);
        var now = DateTimeOffset.UtcNow;
        var expired = await db.Set<UploadSessionEntity>().Where(s => s.State == "pending" && s.ExpiresAt <= now).Take(100).ToListAsync(ct);
        foreach (var s in expired)
        {
            await db.LockAsync($"file:{s.FileId}", ct);
            await db.ReloadAsync(s, ct);
            if (s.State != "pending" || s.ExpiresAt > DateTimeOffset.UtcNow) continue;
            s.State = "aborted";
            QueueAbortedCleanup(s);
        }
    }, ct);
}
