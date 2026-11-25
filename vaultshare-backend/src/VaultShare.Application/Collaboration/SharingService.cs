using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection;
using VaultShare.Domain;

namespace VaultShare.Application.Collaboration;

public sealed partial class CollaborationService
{
    public async Task<IReadOnlyList<FileShareView>> FileSharesAsync(Guid fileId, Guid actorId, CancellationToken ct)
    {
        var file = await Query<FileEntity>().SingleOrDefaultAsync(x => x.Id == fileId && x.State == "active", ct) ?? throw Missing("File");
        if (!await HasFileAccessAsync(file, actorId, ct)) throw Missing("File");
        var now = Now;
        var rows = await (from share in Query<ShareEntity>() join recipient in Query<UserEntity>() on share.UserId equals recipient.Id
                          where share.FileId == fileId && (share.ExpiresAt == null || share.ExpiresAt > now)
                          select new { share, recipient }).ToListAsync(ct);
        var result = new List<FileShareView>();
        foreach (var row in rows)
        {
            var by = await Query<UserEntity>().SingleOrDefaultAsync(x => x.Id == row.share.SharedBy, ct);
            result.Add(new(row.recipient.Id, row.share.Role, row.share.SharedAt, row.share.ExpiresAt,
                row.recipient.Email, row.recipient.DisplayName, new(row.share.SharedBy, by?.DisplayName ?? "Deleted account"),
                row.recipient.Status == "active" ? row.recipient.PublicKey : "", row.recipient.KeyVersion, row.recipient.Fingerprint));
        }
        return result;
    }

    public Task<ShareView> CreateShareAsync(Guid fileId, AuthSession auth, CreateShareInput input, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, ct);
        var (file, _) = await ManagedFileAsync(fileId, auth.UserId, ct);
        await db.LockAsync($"vault:{file.VaultId}", ct);
        await db.LockAsync($"file:{fileId}", ct);
        if (!CollaborationPolicy.IsShareRole(input.Role)) throw new ApiException(400, "VALIDATION_FAILED", "Role must be viewer or editor.");
        Guard.Against(input.ExpiresAt is not null && input.ExpiresAt <= Now, "Share expiry must be in the future.");
        var recipient = await Query<UserEntity>().SingleOrDefaultAsync(x => x.Id == input.UserId && x.Status == "active", ct);
        if (recipient is null || string.IsNullOrEmpty(recipient.PublicKey)) throw new ApiException(404, "USER_NOT_FOUND", "That recipient has no active VaultShare keys.");
        if (await Query<MemberEntity>().AnyAsync(x => x.VaultId == file.VaultId && x.UserId == recipient.Id, ct))
            throw new ApiException(409, "ALREADY_MEMBER", "That person is already a vault member.");
        var versions = await Query<VersionEntity>().Where(x => x.FileId == fileId && x.Committed).ToListAsync(ct);
        var given = input.WrappedKeys ?? [];
        if (given.Length != versions.Count || given.Select(x => x.VersionId).Distinct().Count() != given.Length)
            throw new ApiException(422, "MISSING_WRAPPED_KEYS", "Every committed version needs exactly one envelope.");
        var byId = versions.ToDictionary(x => x.Id);
        foreach (var key in given)
        {
            if (!byId.TryGetValue(key.VersionId, out var version) || key.KeyVersion != recipient.KeyVersion || key.VersionDigest != version.Digest)
                throw Conflict("The recipient or version changed; fetch the keys again.");
            Guard.Against(!CollaborationPolicy.IsRsaEnvelope(key.Wrapped), "An RSA-4096 envelope must contain 512 bytes.");
        }
        var ids = byId.Keys.ToArray();
        if (await Query<WrappedKeyEntity>().CountAsync(x => ids.Contains(x.VersionId) && x.UserId == auth.UserId && x.KeyVersion == auth.User.KeyVersion, ct) != versions.Count)
            throw Forbidden();
        db.Set<WrappedKeyEntity>().RemoveRange(await Query<WrappedKeyEntity>().Where(x => ids.Contains(x.VersionId) && x.UserId == recipient.Id).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        db.Set<WrappedKeyEntity>().AddRange(given.Select(x => new WrappedKeyEntity { VersionId = x.VersionId, UserId = recipient.Id, KeyVersion = x.KeyVersion, Wrapped = x.Wrapped }));
        var share = await Query<ShareEntity>().SingleOrDefaultAsync(x => x.FileId == fileId && x.UserId == recipient.Id, ct);
        if (share is null)
        {
            share = new ShareEntity { FileId = fileId, UserId = recipient.Id };
            db.Set<ShareEntity>().Add(share);
        }
        share.SharedBy = auth.UserId;
        share.SharedAt = Now;
        share.Role = input.Role;
        share.ExpiresAt = input.ExpiresAt;
        await audit.AppendAsync(auth.UserId, "share.grant", "file", fileId, file.VaultId, ct);
        await notifications.SendAsync(recipient.Id, "share.received", "share", $"{auth.User.DisplayName} shared {{file}} with you",
            $"You have {input.Role} access.", fileId, $"/files/{fileId}", true, ct);
        return new ShareView(share.UserId, share.Role, share.SharedAt, share.ExpiresAt);
    }, ct);

    public Task<ShareView> ChangeShareAsync(Guid fileId, Guid userId, AuthSession auth, ChangeRoleInput input, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, ct);
        var (file, _) = await ManagedFileAsync(fileId, auth.UserId, ct);
        await db.LockAsync($"vault:{file.VaultId}", ct);
        await db.LockAsync($"file:{fileId}", ct);
        Guard.Against(!CollaborationPolicy.IsShareRole(input.Role), "Role must be viewer or editor.");
        var now = Now;
        var share = await Query<ShareEntity>().SingleOrDefaultAsync(x => x.FileId == fileId && x.UserId == userId && (x.ExpiresAt == null || x.ExpiresAt > now), ct) ?? throw Missing("Share");
        share.Role = input.Role;
        await audit.AppendAsync(auth.UserId, "share.change", "file", fileId, file.VaultId, ct);
        await notifications.SendAsync(userId, "share.role", "share", "Your file access changed", $"Your role is now {input.Role}.", fileId, $"/files/{fileId}", true, ct);
        return new ShareView(share.UserId, share.Role, share.SharedAt, share.ExpiresAt);
    }, ct);

    public Task<AffectedVersionsView> RevokeShareAsync(Guid fileId, Guid userId, AuthSession auth, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, ct);
        var (file, _) = await ManagedFileAsync(fileId, auth.UserId, ct, includeTrash: true);
        await db.LockAsync($"vault:{file.VaultId}", ct);
        await db.LockAsync($"file:{fileId}", ct);
        var share = await Query<ShareEntity>().SingleOrDefaultAsync(x => x.FileId == fileId && x.UserId == userId, ct);
        if (share is null) return new AffectedVersionsView([]);
        db.Set<ShareEntity>().Remove(share);
        var affected = new List<AffectedVersionView>();
        if (!await Query<MemberEntity>().AnyAsync(x => x.VaultId == file.VaultId && x.UserId == userId && x.Status == "active", ct))
        {
            var ids = await Query<VersionEntity>().Where(x => x.FileId == fileId && x.Committed).Select(x => x.Id).ToListAsync(ct);
            var keys = await Query<WrappedKeyEntity>().Where(x => ids.Contains(x.VersionId) && x.UserId == userId).ToListAsync(ct);
            affected.AddRange(keys.Select(x => new AffectedVersionView(fileId, x.VersionId)));
            db.Set<WrappedKeyEntity>().RemoveRange(keys);
            db.Set<FavoriteEntity>().RemoveRange(await Query<FavoriteEntity>().Where(x => x.FileId == fileId && x.UserId == userId).ToListAsync(ct));
        }
        await audit.AppendAsync(auth.UserId, "share.revoke", "file", fileId, file.VaultId, ct);
        await notifications.SendAsync(userId, "share.revoked", "access", "A direct file share was revoked", "Any separate vault membership still applies.", ct: ct);
        return new AffectedVersionsView(affected);
    }, ct);

    public async Task<IReadOnlyList<object>> IncomingSharesAsync(Guid userId, CancellationToken ct)
    {
        var now = Now;
        var shares = await Query<ShareEntity>().Where(x => x.UserId == userId && (x.ExpiresAt == null || x.ExpiresAt > now)).OrderByDescending(x => x.SharedAt).ToListAsync(ct);
        var result = new List<object>();
        foreach (var share in shares)
        {
            var file = await Query<FileEntity>().SingleOrDefaultAsync(x => x.Id == share.FileId && x.State == "active", ct);
            if (file is null) continue;
            var dto = await fileReads.ToFileAsync(file, userId, ct);
            if (dto is null) continue;
            var by = await Query<UserEntity>().SingleOrDefaultAsync(x => x.Id == share.SharedBy, ct);
            result.Add(new { file = dto, sharedBy = new { id = share.SharedBy, displayName = by?.DisplayName ?? "Deleted account", email = by?.Email ?? "" }, share.Role, share.SharedAt, share.ExpiresAt });
        }
        return result;
    }

    public async Task<IReadOnlyList<object>> OutgoingSharesAsync(Guid userId, CancellationToken ct)
    {
        var shares = await Query<ShareEntity>().Where(x => x.SharedBy == userId).OrderByDescending(x => x.SharedAt).ToListAsync(ct);
        var result = new List<object>();
        foreach (var share in shares)
        {
            var file = await Query<FileEntity>().SingleOrDefaultAsync(x => x.Id == share.FileId && x.State == "active", ct);
            if (file is null || !await HasFileAccessAsync(file, userId, ct)) continue;
            var dto = await fileReads.ToFileAsync(file, userId, ct);
            if (dto is null) continue;
            var recipient = await Query<UserEntity>().SingleOrDefaultAsync(x => x.Id == share.UserId, ct);
            if (recipient is null) continue;
            result.Add(new { file = dto, recipient = new { id = recipient.Id, recipient.DisplayName, recipient.Email }, share.Role, share.SharedAt, share.ExpiresAt, share.LastUsedAt });
        }
        return result;
    }

    private LinkView LinkView(LinkEntity link) => new(link.Id, tokenProtector.Unprotect(link.ProtectedToken), link.FileId,
        link.VersionId, link.ExpiresAt, link.MaxDownloads, link.Downloads, link.PassphraseSalt is not null,
        link.RequireSignIn, link.AllowDownload, link.Revoked, link.CreatedAt);

    public Task<LinkView> CreateLinkAsync(Guid fileId, AuthSession auth, CreateLinkInput input, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, ct);
        var (file, _) = await ManagedFileAsync(fileId, auth.UserId, ct);
        await db.LockAsync($"vault:{file.VaultId}", ct);
        await db.LockAsync($"file:{fileId}", ct);
        var version = await Query<VersionEntity>().SingleOrDefaultAsync(x => x.Id == input.VersionId && x.FileId == fileId && x.Committed, ct) ?? throw Missing("Version");
        if (version.Digest != input.VersionDigest) throw Conflict("The version was rotated; fetch it again before creating a link.");
        if (!await Query<WrappedKeyEntity>().AnyAsync(x => x.VersionId == version.Id && x.UserId == auth.UserId && x.KeyVersion == auth.User.KeyVersion, ct)) throw Forbidden();
        Guard.Base64(input.ReWrapped, 61, "reWrapped");
        var sealedName = Guard.Base64(input.EncName, field: "encName");
        Guard.Against(sealedName.Length is < 16 or > 16384, "Invalid encrypted filename size.");
        Guard.Base64(input.NameIv, 12, "nameIv");
        if (input.PassphraseSalt is not null) Guard.Base64(input.PassphraseSalt, 16, "passphraseSalt");
        var policy = await Query<PolicyEntity>().FirstOrDefaultAsync(ct);
        var now = Now;
        Guard.Against(input.ExpiresAt <= now || input.ExpiresAt > now.AddDays(policy?.LinkMaxDays ?? 90), "Link expiry must be in the future and within policy.");
        Guard.Against(input.MaxDownloads < 0, "Download limit must be zero or a positive integer.");
        var token = Token();
        var link = new LinkEntity { TokenHash = TokenHash(token), ProtectedToken = tokenProtector.Protect(token),
            FileId = fileId, VersionId = version.Id, Generation = version.Generation, CreatedBy = auth.UserId,
            ReWrapped = input.ReWrapped, PassphraseSalt = input.PassphraseSalt, EncName = input.EncName, NameIv = input.NameIv,
            ExpiresAt = input.ExpiresAt, MaxDownloads = input.MaxDownloads, RequireSignIn = input.RequireSignIn, AllowDownload = input.AllowDownload };
        db.Set<LinkEntity>().Add(link);
        await audit.AppendAsync(auth.UserId, "link.create", "link", link.Id, file.VaultId, ct);
        return LinkView(link);
    }, ct);

    public async Task<IReadOnlyList<LinkView>> LinksAsync(Guid userId, CancellationToken ct)
    {
        var links = await Query<LinkEntity>().Where(x => x.CreatedBy == userId).OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
        var result = new List<LinkView>();
        foreach (var link in links)
        {
            var file = await Query<FileEntity>().SingleOrDefaultAsync(x => x.Id == link.FileId && x.State == "active", ct);
            if (file is not null && await HasFileAccessAsync(file, userId, ct)) result.Add(LinkView(link));
        }
        return result;
    }

    public Task RevokeLinkAsync(Guid linkId, AuthSession auth, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, ct);
        var userId = auth.UserId;
        var link = await Query<LinkEntity>().SingleOrDefaultAsync(x => x.Id == linkId, ct) ?? throw Missing("Link");
        var file = await Query<FileEntity>().SingleOrDefaultAsync(x => x.Id == link.FileId, ct) ?? throw Missing("Link");
        await db.LockAsync($"vault:{file.VaultId}", ct);
        await db.LockAsync($"file:{file.Id}", ct);
        if (!await HasFileAccessAsync(file, userId, ct)) throw Missing("Link");
        var manager = await Query<MemberEntity>().AnyAsync(x => x.VaultId == file.VaultId && x.UserId == userId && x.Status == "active" && (x.Role == "owner" || x.Role == "manager"), ct);
        if (link.CreatedBy != userId && !manager) throw Forbidden();
        link.Revoked = true;
        link.ReWrapped = null;
        await audit.AppendAsync(userId, "link.revoke", "link", link.Id, file.VaultId, ct);
    }, ct);

    private async Task<(LinkEntity Link, FileEntity File, VersionEntity Version)> OpenLinkAsync(string token, CancellationToken ct)
    {
        if (token.Length is < 16 or > 200) throw Gone();
        var hash = TokenHash(token);
        var link = await Query<LinkEntity>().SingleOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (link is null || !CollaborationPolicy.IsOpenLink(link.Revoked, link.ReWrapped, link.ExpiresAt, link.MaxDownloads, link.Downloads, Now)) throw Gone();
        var file = await Query<FileEntity>().SingleOrDefaultAsync(x => x.Id == link.FileId && x.State == "active", ct) ?? throw Gone();
        var version = await Query<VersionEntity>().SingleOrDefaultAsync(x => x.Id == link.VersionId && x.Committed && x.Generation == link.Generation, ct) ?? throw Gone();
        return (link, file, version);
    }

    public async Task<bool> LinkRequiresSignInAsync(string token, CancellationToken ct) => (await OpenLinkAsync(token, ct)).Link.RequireSignIn;

    public async Task<PublicLinkView> PublicLinkAsync(string token, Guid? authenticatedUserId, CancellationToken ct)
    {
        var (link, file, version) = await OpenLinkAsync(token, ct);
        if (link.RequireSignIn && authenticatedUserId is null) throw new ApiException(401, "UNAUTHENTICATED", "Sign in to open this link.");
        return new(link.FileId, version.Id, file.MimeType, version.SizeBytes, version.ChunkCount,
            link.EncName, link.NameIv, link.ReWrapped!, link.PassphraseSalt, link.ExpiresAt,
            link.MaxDownloads == 0 ? null : link.MaxDownloads - link.Downloads, link.AllowDownload);
    }

    public Task<PublicDownloadView> PublicDownloadAsync(string token, AuthSession? auth, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        if (auth is not null) await FreshAuthAsync(auth, ct);
        var authenticatedUserId = auth?.UserId;
        await db.LockAsync($"link:{TokenHash(token)}", ct);
        var candidate = await OpenLinkAsync(token, ct);
        await db.ReloadAsync(candidate.Link, ct);
        await db.ReloadAsync(candidate.File, ct);
        await db.ReloadAsync(candidate.Version, ct);
        var (link, file, version) = await OpenLinkAsync(token, ct);
        await db.LockAsync($"file:{file.Id}", ct);
        if (link.RequireSignIn && authenticatedUserId is null) throw new ApiException(401, "UNAUTHENTICATED", "Sign in to open this link.");
        var chunks = await fileReads.DownloadChunksAsync(version.Id, ct);
        if (chunks.Count != version.ChunkCount) throw Gone();
        link.Downloads++;
        await audit.AppendAsync(authenticatedUserId, "link.download", "link", link.Id, file.VaultId, ct);
        await notifications.SendAsync(link.CreatedBy, "link.opened", "share", "Your secure link to {file} was opened",
            link.MaxDownloads == 0 ? $"{link.Downloads} opens so far." : $"{link.Downloads} of {link.MaxDownloads} opens used.",
            file.Id, $"/files/{file.Id}", ct: ct);
        return new PublicDownloadView(chunks.Select(x => new PublicChunkView(x.Index, x.Iv, x.Tag, x.Digest, x.Url)).ToList());
    }, ct);
}
