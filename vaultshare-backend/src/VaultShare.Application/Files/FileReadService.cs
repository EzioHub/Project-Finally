using Microsoft.EntityFrameworkCore;
using VaultShare.Domain;

namespace VaultShare.Application.Files;

public sealed class FileReadService(IVaultDb db, IObjectStore objects)
{
    public static bool CanWrite(string? role) => role is "owner" or "manager" or "editor";
    public static bool CanManage(string? role) => role is "owner" or "manager";

    public Task<string?> GetVaultRoleAsync(Guid vaultId, Guid userId, CancellationToken ct = default) =>
        db.Set<MemberEntity>().Where(x => x.VaultId == vaultId && x.UserId == userId && x.Status == "active")
            .Select(x => x.Role).SingleOrDefaultAsync(ct);

    public async Task<string?> GetFileRoleAsync(FileEntity file, Guid userId, CancellationToken ct = default)
    {
        var role = await GetVaultRoleAsync(file.VaultId, userId, ct);
        if (role is "owner" or "manager" or "editor") return role;
        if (file.State != "active") return role;
        var now = DateTimeOffset.UtcNow;
        var shareRole = await db.Set<ShareEntity>().Where(x => x.FileId == file.Id && x.UserId == userId &&
            (!x.ExpiresAt.HasValue || x.ExpiresAt > now)).Select(x => x.Role).SingleOrDefaultAsync(ct);
        return shareRole == "editor" ? shareRole : role ?? shareRole;
    }

    public IQueryable<FileEntity> AccessibleFiles(Guid userId, string state = "active")
    {
        var now = DateTimeOffset.UtcNow;
        return db.Set<FileEntity>().Where(f => f.State == state &&
            (db.Set<MemberEntity>().Any(m => m.VaultId == f.VaultId && m.UserId == userId && m.Status == "active") ||
             (state == "active" && db.Set<ShareEntity>().Any(s => s.FileId == f.Id && s.UserId == userId &&
                 (!s.ExpiresAt.HasValue || s.ExpiresAt > now)))));
    }

    public async Task<FileEntity> RequireFileAsync(Guid fileId, Guid userId, CancellationToken ct = default)
    {
        var f = await db.Set<FileEntity>().SingleOrDefaultAsync(x => x.Id == fileId &&
            (x.State == "active" || x.State == "trashed"), ct);
        if (f is null || await GetFileRoleAsync(f, userId, ct) is null)
            throw new ApiException(404, "NOT_FOUND", "File not found.");
        return f;
    }

    public async Task<IReadOnlyList<RecipientDto>> GetRecipientsAsync(Guid fileId, Guid vaultId, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        return await db.Set<UserEntity>().Where(u => u.Status == "active" && u.PublicKey != "" &&
            (db.Set<MemberEntity>().Any(m => m.VaultId == vaultId && m.UserId == u.Id && m.Status == "active") ||
             db.Set<ShareEntity>().Any(s => s.FileId == fileId && s.UserId == u.Id &&
                 (!s.ExpiresAt.HasValue || s.ExpiresAt > now))))
            .OrderBy(u => u.Id).Select(u => new RecipientDto(u.Id, u.PublicKey, u.KeyVersion)).ToListAsync(ct);
    }

    public async Task<WrappedKeyDto?> WrappedKeyAsync(Guid versionId, Guid userId, CancellationToken ct = default)
    {
        var k = await db.Set<WrappedKeyEntity>().SingleOrDefaultAsync(w => w.VersionId == versionId && w.UserId == userId, ct);
        return k is null ? null : new WrappedKeyDto(k.VersionId, k.UserId, k.KeyVersion, k.Wrapped);
    }

    public async Task<VersionDto> ToVersionAsync(VersionEntity version, Guid userId, CancellationToken ct = default)
    {
        var name = await db.Set<UserEntity>().Where(x => x.Id == version.CreatedBy).Select(x => x.DisplayName).SingleOrDefaultAsync(ct);
        return new VersionDto(version.Id, version.VersionNo, version.SizeBytes, version.ChunkCount, version.Digest,
            version.EncNote, version.NoteIv, version.CreatedAt, new PersonDto(version.CreatedBy, name ?? "Deleted account"),
            await WrappedKeyAsync(version.Id, userId, ct));
    }

    public async Task<FileDto?> ToFileAsync(FileEntity file, Guid callerId, CancellationToken ct = default)
    {
        if (await GetFileRoleAsync(file, callerId, ct) is null) return null;
        return (await MapFilesAsync([file], callerId, ct)).SingleOrDefault();
    }

    // Batch joins avoid a query per file on the encrypted index and 1,000-file vault views.
    public async Task<IReadOnlyList<FileDto>> MapFilesAsync(IReadOnlyList<FileEntity> files, Guid callerId, CancellationToken ct = default)
    {
        if (files.Count == 0) return [];
        var ids = files.Select(x => x.Id).ToArray();
        var vaultIds = files.Select(x => x.VaultId).Distinct().ToArray();
        var versions = await db.Set<VersionEntity>().Where(v => ids.Contains(v.FileId) && v.Committed &&
            !db.Set<VersionEntity>().Any(newer => newer.FileId == v.FileId && newer.Committed && newer.VersionNo > v.VersionNo)).ToListAsync(ct);
        var latest = versions.GroupBy(v => v.FileId).ToDictionary(g => g.Key, g => g.MaxBy(v => v.VersionNo)!);
        var versionIds = latest.Values.Select(v => v.Id).ToArray();
        // Only the caller's envelope crosses this query boundary; other holders need identity fields for the people list.
        var keys = await db.Set<WrappedKeyEntity>().Where(k => versionIds.Contains(k.VersionId))
            .Select(k => new { k.VersionId, k.UserId, k.KeyVersion, Wrapped = k.UserId == callerId ? k.Wrapped : null }).ToListAsync(ct);
        var peopleIds = files.SelectMany(f => new[] { f.OwnerId, f.UpdatedBy, f.DeletedBy ?? Guid.Empty })
            .Concat(latest.Values.Select(v => v.CreatedBy)).Concat(keys.Select(k => k.UserId)).Distinct().ToArray();
        var names = await db.Set<UserEntity>().Where(u => peopleIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var vaultNames = await db.Set<VaultEntity>().Where(v => vaultIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Name, ct);
        var favorites = (await db.Set<FavoriteEntity>().Where(f => f.UserId == callerId && ids.Contains(f.FileId)).Select(f => f.FileId).ToListAsync(ct)).ToHashSet();
        var keyMap = keys.GroupBy(k => k.VersionId).ToDictionary(g => g.Key, g => g.ToList());
        string Name(Guid id) => names.GetValueOrDefault(id, "Deleted account");
        var result = new List<FileDto>(files.Count);
        foreach (var f in files)
        {
            if (!latest.TryGetValue(f.Id, out var v)) continue;
            var holders = keyMap.GetValueOrDefault(v.Id) ?? [];
            var k = holders.SingleOrDefault(x => x.UserId == callerId);
            var version = new VersionDto(v.Id, v.VersionNo, v.SizeBytes, v.ChunkCount, v.Digest,
                v.EncNote, v.NoteIv, v.CreatedAt, new(v.CreatedBy, Name(v.CreatedBy)),
                k is null ? null : new(k.VersionId, k.UserId, k.KeyVersion, k.Wrapped!));
            result.Add(new FileDto(f.Id, f.VaultId, vaultNames.GetValueOrDefault(f.VaultId, ""), f.EncName, f.NameIv,
                f.MimeType, v.SizeBytes, f.OwnerId, Name(f.OwnerId), f.State, favorites.Contains(f.Id), f.DeletedAt,
                f.DeletedBy is Guid deletedBy ? new(deletedBy, Name(deletedBy)) : null, f.PurgeAt, f.UpdatedAt,
                new(f.UpdatedBy == Guid.Empty ? v.CreatedBy : f.UpdatedBy, Name(f.UpdatedBy == Guid.Empty ? v.CreatedBy : f.UpdatedBy)),
                version, holders.Select(h => new FilePersonDto(h.UserId, Name(h.UserId))).ToList()));
        }
        return result;
    }

    public async Task<IReadOnlyList<DownloadChunkDto>> DownloadChunksAsync(Guid versionId, CancellationToken ct = default)
    {
        var chunks = await db.Set<ChunkEntity>().Where(c => c.VersionId == versionId).OrderBy(c => c.Index).ToListAsync(ct);
        var expiry = DateTimeOffset.UtcNow.AddMinutes(5);
        var output = new List<DownloadChunkDto>(chunks.Count);
        foreach (var c in chunks)
            output.Add(new(c.Index, c.Iv, c.Tag, c.Digest, await objects.GetUrlAsync(c.ObjectKey, c.ObjectVersionId, expiry, ct)));
        return output;
    }
}
