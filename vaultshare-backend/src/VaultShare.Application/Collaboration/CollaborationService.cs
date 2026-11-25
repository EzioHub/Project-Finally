using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using VaultShare.Application.Files;
using VaultShare.Domain;

namespace VaultShare.Application.Collaboration;

/// <summary>Vault membership and sharing use cases; all supplied key material remains opaque.</summary>
public sealed partial class CollaborationService(
    IVaultDb db, IAuditWriter audit, INotifications notifications,
    IDataProtectionProvider protection, IConfiguration configuration,
    FileReadService fileReads, FileService fileService, IHttpContextAccessor? httpAccessor = null)
{
    private readonly IDataProtector tokenProtector = protection.CreateProtector("VaultShare.LinkTokens.v1");
    private IQueryable<T> Query<T>() where T : class => db.Set<T>();
    private static ApiException Missing(string resource = "Resource") => new(404, "NOT_FOUND", $"{resource} not found.");
    private static ApiException Forbidden() => new(403, "FORBIDDEN_ROLE", "Your role does not permit this operation.");
    private static ApiException Gone() => new(410, "LINK_GONE", "This link no longer works.");
    private static ApiException Conflict(string detail) => new(409, "STATE_CONFLICT", detail);
    private static DateTimeOffset Now => DateTimeOffset.UtcNow;
    private static string Token() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
    private static string TokenHash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    private string PublicOrigin
    {
        get
        {
            var http = httpAccessor?.HttpContext;
            if (configuration.GetValue<bool>("Identity:AllowSameOrigin") && http != null && Identity.IdentityService.IsSafeHost(http.Request.Host))
            {
                var candidate = $"{http.Request.Scheme}://{http.Request.Host}";
                var origin = http.Request.Headers.Origin.ToString();
                if (origin.Length == 0 || string.Equals(origin, candidate, StringComparison.OrdinalIgnoreCase))
                    return candidate;
            }
            return (configuration["PublicOrigin"] ?? "https://localhost:7001").TrimEnd('/');
        }
    }

    private async Task FreshAuthAsync(AuthSession auth, CancellationToken ct)
    {
        await db.ReloadAsync(auth.User, ct);
        await db.ReloadAsync(auth.Session, ct);
        if (auth.User.Status != "active" || auth.Session.RevokedAt is not null || auth.Session.ExpiresAt <= Now)
            throw new ApiException(401, "UNAUTHENTICATED", "Your session is no longer active.");
    }

    private async Task<(VaultEntity Vault, MemberEntity Member)> VaultAccessAsync(Guid vaultId, Guid userId, bool manage, CancellationToken ct)
    {
        var vault = await Query<VaultEntity>().SingleOrDefaultAsync(x => x.Id == vaultId, ct);
        var member = await Query<MemberEntity>().SingleOrDefaultAsync(x => x.VaultId == vaultId && x.UserId == userId, ct);
        if (vault is null || member is null) throw Missing("Vault");
        if (manage && (member.Status != "active" || !CollaborationPolicy.CanManage(member.Role))) throw Forbidden();
        return (vault, member);
    }

    private async Task<(FileEntity File, MemberEntity Member)> ManagedFileAsync(Guid fileId, Guid userId, CancellationToken ct, bool includeTrash = false)
    {
        var file = await Query<FileEntity>().SingleOrDefaultAsync(x => x.Id == fileId &&
            (x.State == "active" || includeTrash && x.State == "trashed"), ct) ?? throw Missing("File");
        var (_, member) = await VaultAccessAsync(file.VaultId, userId, true, ct);
        return (file, member);
    }

    private async Task<bool> HasFileAccessAsync(FileEntity file, Guid userId, CancellationToken ct)
    {
        if (await Query<MemberEntity>().AnyAsync(x => x.VaultId == file.VaultId && x.UserId == userId && x.Status == "active", ct)) return true;
        var now = Now;
        return await Query<ShareEntity>().AnyAsync(x => x.FileId == file.Id && x.UserId == userId &&
            (x.ExpiresAt == null || x.ExpiresAt > now), ct);
    }

    private async Task<List<VersionEntity>> VaultVersionsAsync(Guid vaultId, CancellationToken ct) =>
        await (from version in Query<VersionEntity>()
               join file in Query<FileEntity>() on version.FileId equals file.Id
               where file.VaultId == vaultId && version.Committed && (file.State == "active" || file.State == "trashed")
               orderby version.FileId, version.VersionNo
               select version).ToListAsync(ct);

    private async Task<VaultView> VaultViewAsync(VaultEntity vault, MemberEntity member, CancellationToken ct)
    {
        var activeFiles = await Query<FileEntity>().Where(x => x.VaultId == vault.Id && x.State == "active").Select(x => x.Id).ToListAsync(ct);
        var versions = await Query<VersionEntity>().Where(x => activeFiles.Contains(x.FileId) && x.Committed)
            .Select(x => new { x.FileId, x.VersionNo, x.SizeBytes }).ToListAsync(ct);
        return new(vault.Id, vault.Name, vault.Description, vault.OwnerId, member.Role, member.Status,
            activeFiles.Count, await Query<MemberEntity>().CountAsync(x => x.VaultId == vault.Id, ct),
            versions.GroupBy(x => x.FileId).Sum(g => g.MaxBy(x => x.VersionNo)!.SizeBytes), vault.CreatedAt);
    }

    public async Task<IReadOnlyList<VaultView>> ListVaultsAsync(Guid userId, CancellationToken ct)
    {
        var pairs = await (from vault in Query<VaultEntity>() join member in Query<MemberEntity>() on vault.Id equals member.VaultId
                           where member.UserId == userId orderby vault.CreatedAt descending select new { vault, member }).ToListAsync(ct);
        var result = new List<VaultView>();
        foreach (var pair in pairs) result.Add(await VaultViewAsync(pair.vault, pair.member, ct));
        return result;
    }

    public async Task<VaultView> GetVaultAsync(Guid vaultId, Guid userId, CancellationToken ct)
    {
        var (vault, member) = await VaultAccessAsync(vaultId, userId, false, ct);
        return await VaultViewAsync(vault, member, ct);
    }

    public Task<VaultView> CreateVaultAsync(AuthSession auth, CreateVaultInput input, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, ct);
        var name = (input.Name ?? "").Trim();
        var description = (input.Description ?? "").Trim();
        Guard.Against(name.Length is < 1 or > 200, "Vault name must contain 1–200 characters.");
        Guard.Against(description.Length > 2000, "Vault description is too long.");
        var members = input.Members ?? [];
        Guard.Against(members.Length > 500, "A request may invite at most 500 people.");
        var emails = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in members)
        {
            var email = NormalizeEmail(member.Email);
            Guard.Against(!emails.Add(email), "A recipient may occur only once.");
            Guard.Against(!CollaborationPolicy.IsAssignableRole(member.Role), "Role must be manager, editor or viewer.");
        }
        var vault = new VaultEntity { OwnerId = auth.UserId, Name = name, Description = description };
        var owner = new MemberEntity { VaultId = vault.Id, UserId = auth.UserId, Role = "owner", Status = "active" };
        db.Set<VaultEntity>().Add(vault);
        db.Set<MemberEntity>().Add(owner);
        await db.SaveChangesAsync(ct);
        foreach (var member in members)
            if (NormalizeEmail(member.Email) != auth.User.Email)
                await CreateInvitationCoreAsync(vault, auth.User, new(member.Email, member.Role, null), ct);
        await audit.AppendAsync(auth.UserId, "vault.create", "vault", vault.Id, vault.Id, ct);
        return await VaultViewAsync(vault, owner, ct);
    }, ct);

    public Task<VaultView> UpdateVaultAsync(Guid vaultId, AuthSession auth, UpdateVaultInput input, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, ct);
        await db.LockAsync($"vault:{vaultId}", ct);
        var (vault, member) = await VaultAccessAsync(vaultId, auth.UserId, true, ct);
        if (input.Name is not null)
        {
            var name = input.Name.Trim();
            Guard.Against(name.Length is < 1 or > 200, "Vault name must contain 1–200 characters.");
            vault.Name = name;
        }
        if (input.Description is not null)
        {
            Guard.Against(input.Description.Length > 2000, "Vault description is too long.");
            vault.Description = input.Description.Trim();
        }
        await audit.AppendAsync(auth.UserId, "vault.rename", "vault", vault.Id, vault.Id, ct);
        return await VaultViewAsync(vault, member, ct);
    }, ct);

    public Task TransferVaultAsync(Guid vaultId, AuthSession auth, TransferVaultInput input, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, ct);
        await db.LockAsync($"vault:{vaultId}", ct);
        var (vault, owner) = await VaultAccessAsync(vaultId, auth.UserId, true, ct);
        if (owner.Role != "owner" || vault.OwnerId != auth.UserId) throw Forbidden();
        Guard.Against(input.NewOwnerId == auth.UserId, "Choose a different owner.");
        var target = await Query<MemberEntity>().SingleOrDefaultAsync(x => x.VaultId == vaultId && x.UserId == input.NewOwnerId && x.Status == "active", ct);
        var targetUser = await Query<UserEntity>().SingleOrDefaultAsync(x => x.Id == input.NewOwnerId && x.Status == "active", ct);
        if (target is null || targetUser is null) throw Conflict("The new owner must be an active member.");
        var versions = await VaultVersionsAsync(vaultId, ct);
        var ids = versions.Select(x => x.Id).ToArray();
        if (await Query<WrappedKeyEntity>().CountAsync(x => ids.Contains(x.VersionId) && x.UserId == target.UserId && x.KeyVersion == targetUser.KeyVersion, ct) != ids.Length)
            throw Conflict("The new owner must hold a current envelope for every version.");
        var fileIds = await Query<FileEntity>().Where(x => x.VaultId == vaultId).Select(x => x.Id).ToListAsync(ct);
        if (await Query<UploadSessionEntity>().AnyAsync(x => fileIds.Contains(x.FileId) && x.State == "pending", ct))
            throw Conflict("Finish or cancel pending uploads and rotations before transferring ownership.");
        foreach (var id in new[] { auth.UserId, target.UserId }.Order()) await db.LockAsync($"quota:{id}", ct);
        var oldOwner = await Query<UserEntity>().SingleAsync(x => x.Id == auth.UserId, ct);
        var bytes = versions.Sum(x => x.CiphertextBytes);
        if (bytes > targetUser.QuotaBytes - targetUser.UsedBytes - targetUser.ReservedBytes)
            throw new ApiException(413, "QUOTA_EXCEEDED", "The new owner's quota cannot hold this vault.");
        oldOwner.UsedBytes = Math.Max(0, oldOwner.UsedBytes - bytes);
        targetUser.UsedBytes += bytes;
        vault.OwnerId = target.UserId;
        owner.Role = "manager";
        target.Role = "owner";
        await audit.AppendAsync(auth.UserId, "vault.transfer", "vault", vaultId, vaultId, ct);
    }, ct);

    public Task DeleteVaultAsync(Guid vaultId, AuthSession auth, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, ct);
        await db.LockAsync($"vault:{vaultId}", ct);
        var (vault, owner) = await VaultAccessAsync(vaultId, auth.UserId, false, ct);
        // An owner who reset their keys may still delete the now-unrecoverable vault.
        if (owner.Role != "owner" || vault.OwnerId != auth.UserId) throw Forbidden();
        foreach (var file in await Query<FileEntity>().Where(x => x.VaultId == vaultId).ToListAsync(ct))
            await fileService.PurgeCoreAsync(file, auth.UserId, ct);
        db.Set<PendingGrantEntity>().RemoveRange(await Query<PendingGrantEntity>().Where(x => x.VaultId == vaultId).ToListAsync(ct));
        db.Set<InvitationEntity>().RemoveRange(await Query<InvitationEntity>().Where(x => x.VaultId == vaultId).ToListAsync(ct));
        db.Set<MemberEntity>().RemoveRange(await Query<MemberEntity>().Where(x => x.VaultId == vaultId).ToListAsync(ct));
        db.Set<VaultEntity>().Remove(vault);
        await audit.AppendAsync(auth.UserId, "vault.delete", "vault", vaultId, vaultId, ct);
    }, ct);

    public async Task<IReadOnlyList<MemberView>> MembersAsync(Guid vaultId, Guid userId, CancellationToken ct)
    {
        var (_, caller) = await VaultAccessAsync(vaultId, userId, false, ct);
        if (caller.Status != "active") throw Forbidden();
        return await (from member in Query<MemberEntity>() join user in Query<UserEntity>() on member.UserId equals user.Id
                      where member.VaultId == vaultId orderby member.JoinedAt
                      select new MemberView(user.Id, user.Email, user.DisplayName, member.Role, member.Status,
                          member.JoinedAt, user.Status == "active" ? user.PublicKey : "", user.KeyVersion, user.Fingerprint)).ToListAsync(ct);
    }

    public Task<MemberView> ChangeMemberAsync(Guid vaultId, Guid userId, AuthSession auth, ChangeRoleInput input, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, ct);
        await db.LockAsync($"vault:{vaultId}", ct);
        var (_, caller) = await VaultAccessAsync(vaultId, auth.UserId, true, ct);
        var target = await Query<MemberEntity>().SingleOrDefaultAsync(x => x.VaultId == vaultId && x.UserId == userId, ct) ?? throw Missing("Member");
        if (!CollaborationPolicy.CanChangeRole(caller.Role, target.Role, input.Role)) throw Forbidden();
        target.Role = input.Role;
        var user = await Query<UserEntity>().SingleAsync(x => x.Id == userId, ct);
        await audit.AppendAsync(auth.UserId, "member.role", "vault", vaultId, vaultId, ct);
        await notifications.SendAsync(userId, "share.role", "access", "Your vault role changed", $"Your role is now {input.Role}.", link: $"/vaults/{vaultId}", email: true, ct: ct);
        return new MemberView(user.Id, user.Email, user.DisplayName, target.Role, target.Status, target.JoinedAt,
            user.Status == "active" ? user.PublicKey : "", user.KeyVersion, user.Fingerprint);
    }, ct);

    public Task<AffectedVersionsView> RemoveMemberAsync(Guid vaultId, Guid userId, AuthSession auth, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, ct);
        await db.LockAsync($"vault:{vaultId}", ct);
        var (_, caller) = await VaultAccessAsync(vaultId, auth.UserId, true, ct);
        var target = await Query<MemberEntity>().SingleOrDefaultAsync(x => x.VaultId == vaultId && x.UserId == userId, ct) ?? throw Missing("Member");
        if (!CollaborationPolicy.CanRemoveMember(caller.Role, target.Role)) throw Forbidden();
        var versions = await VaultVersionsAsync(vaultId, ct);
        var now = Now;
        var stillShared = await Query<ShareEntity>().Where(x => x.UserId == userId && (x.ExpiresAt == null || x.ExpiresAt > now)).Select(x => x.FileId).ToListAsync(ct);
        var lost = versions.Where(x => !stillShared.Contains(x.FileId)).ToList();
        var ids = lost.Select(x => x.Id).ToArray();
        var keys = await Query<WrappedKeyEntity>().Where(x => x.UserId == userId && ids.Contains(x.VersionId)).ToListAsync(ct);
        var affected = lost.Where(x => keys.Any(k => k.VersionId == x.Id)).Select(x => new AffectedVersionView(x.FileId, x.Id)).ToList();
        db.Set<WrappedKeyEntity>().RemoveRange(keys);
        db.Set<MemberEntity>().Remove(target);
        db.Set<PendingGrantEntity>().RemoveRange(await Query<PendingGrantEntity>().Where(x => x.VaultId == vaultId && x.UserId == userId).ToListAsync(ct));
        var lostFiles = lost.Select(x => x.FileId).Distinct().ToArray();
        db.Set<FavoriteEntity>().RemoveRange(await Query<FavoriteEntity>().Where(x => x.UserId == userId && lostFiles.Contains(x.FileId)).ToListAsync(ct));
        await audit.AppendAsync(auth.UserId, "member.revoke", "vault", vaultId, vaultId, ct);
        await notifications.SendAsync(userId, "share.revoked", "access", "Your vault membership was removed", "Access through any remaining direct share is preserved.", ct: ct);
        return new AffectedVersionsView(affected);
    }, ct);

    private static string NormalizeEmail(string? value)
    {
        var email = (value ?? "").Trim().ToLowerInvariant();
        Guard.Against(email.Length is < 3 or > 254 || !MailAddress.TryCreate(email, out var address) || address.Address != email,
            "Enter a valid email address.");
        return email;
    }

    private async Task<InvitationView> InvitationViewAsync(InvitationEntity invitation, CancellationToken ct)
    {
        var vault = await Query<VaultEntity>().SingleAsync(x => x.Id == invitation.VaultId, ct);
        var by = await Query<UserEntity>().SingleOrDefaultAsync(x => x.Id == invitation.InvitedBy, ct);
        var status = invitation.Status == "pending" && invitation.ExpiresAt <= Now ? "expired" : invitation.Status;
        return new(invitation.Id, invitation.Email, invitation.Role, vault.Id, vault.Name, status,
            new(invitation.InvitedBy, by?.DisplayName ?? "Deleted account"), invitation.CreatedAt, invitation.ExpiresAt);
    }

    private async Task<InvitationView> CreateInvitationCoreAsync(VaultEntity vault, UserEntity inviter, InviteInput input, CancellationToken ct)
    {
        var email = NormalizeEmail(input.Email);
        Guard.Against(!CollaborationPolicy.IsAssignableRole(input.Role), "Role must be manager, editor or viewer.");
        Guard.Against(input.Message?.Length > 2000, "Invitation message is too long.");
        var existing = await Query<UserEntity>().SingleOrDefaultAsync(x => x.Email == email, ct);
        if (existing is not null && await Query<MemberEntity>().AnyAsync(x => x.VaultId == vault.Id && x.UserId == existing.Id, ct))
            throw new ApiException(409, "ALREADY_MEMBER", "That person is already a member of this vault.");
        var now = Now;
        var oldInvitations = await Query<InvitationEntity>().Where(x => x.VaultId == vault.Id && x.Email == email && x.Status == "pending").ToListAsync(ct);
        foreach (var previous in oldInvitations) previous.Status = "expired";
        var token = Token();
        var invitation = new InvitationEntity { Email = email, VaultId = vault.Id, Role = input.Role,
            InvitedBy = inviter.Id, TokenHash = TokenHash(token), ExpiresAt = now.AddDays(7) };
        db.Set<InvitationEntity>().Add(invitation);
        if (existing is { Status: "active", EmailVerified: true } && !string.IsNullOrEmpty(existing.PublicKey))
        {
            invitation.Status = "accepted";
            db.Set<MemberEntity>().Add(new() { VaultId = vault.Id, UserId = existing.Id, Role = input.Role, Status = "pending" });
            db.Set<PendingGrantEntity>().Add(new() { VaultId = vault.Id, UserId = existing.Id, InvitationId = invitation.Id });
            await notifications.SendAsync(existing.Id, "vault.added", "access", $"You were added to {vault.Name}",
                "The vault opens after its keys are wrapped to your public key.", link: $"/vaults/{vault.Id}", email: true, ct: ct);
        }
        else
        {
            notifications.QueueMail(email, $"{inviter.DisplayName} invited you to {vault.Name}",
                $"You were invited as {input.Role}. This invitation expires in seven days.\n\n{input.Message}\n\n{PublicOrigin}/invite/{token}");
        }
        await audit.AppendAsync(inviter.Id, "invite.create", "vault", vault.Id, vault.Id, ct);
        return new(invitation.Id, email, input.Role, vault.Id, vault.Name, invitation.Status,
            new(inviter.Id, inviter.DisplayName), invitation.CreatedAt, invitation.ExpiresAt);
    }

    public Task<InvitationView> InviteAsync(Guid vaultId, AuthSession auth, InviteInput input, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, ct);
        await db.LockAsync($"vault:{vaultId}", ct);
        var (vault, caller) = await VaultAccessAsync(vaultId, auth.UserId, true, ct);
        if (input.Role == "manager" && caller.Role != "owner") throw Forbidden();
        return await CreateInvitationCoreAsync(vault, auth.User, input, ct);
    }, ct);

    public async Task<IReadOnlyList<InvitationView>> InvitationsAsync(Guid vaultId, Guid userId, CancellationToken ct)
    {
        await VaultAccessAsync(vaultId, userId, true, ct);
        var now = Now;
        var invitations = await Query<InvitationEntity>().Where(x => x.VaultId == vaultId && x.Status == "pending" && x.ExpiresAt > now).ToListAsync(ct);
        var result = new List<InvitationView>();
        foreach (var invitation in invitations) result.Add(await InvitationViewAsync(invitation, ct));
        return result;
    }

    public Task CancelInvitationAsync(Guid invitationId, AuthSession auth, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, ct);
        var userId = auth.UserId;
        var invitation = await Query<InvitationEntity>().SingleOrDefaultAsync(x => x.Id == invitationId, ct);
        if (invitation is null) return;
        await db.LockAsync($"vault:{invitation.VaultId}", ct);
        await VaultAccessAsync(invitation.VaultId, userId, true, ct);
        if (invitation.Status == "accepted") throw Conflict("Remove the pending member to revoke an accepted invitation.");
        invitation.Status = "expired";
        invitation.ExpiresAt = Now;
        await audit.AppendAsync(userId, "invite.revoke", "vault", invitation.VaultId, invitation.VaultId, ct);
    }, ct);

    private async Task<InvitationEntity> OpenInvitationAsync(string token, CancellationToken ct)
    {
        if (token.Length is < 16 or > 200) throw Gone();
        var hash = TokenHash(token);
        var now = Now;
        return await Query<InvitationEntity>().SingleOrDefaultAsync(x => x.TokenHash == hash && x.Status == "pending" && x.ExpiresAt > now, ct) ?? throw Gone();
    }

    public async Task<InvitationPreviewView> PreviewInvitationAsync(string token, CancellationToken ct)
    {
        var invitation = await OpenInvitationAsync(token, ct);
        var vault = await Query<VaultEntity>().SingleOrDefaultAsync(x => x.Id == invitation.VaultId, ct) ?? throw Gone();
        var by = await Query<UserEntity>().SingleOrDefaultAsync(x => x.Id == invitation.InvitedBy, ct) ?? throw Gone();
        return new(invitation.Email, invitation.Role, vault.Name, by.DisplayName, by.Email, invitation.ExpiresAt,
            await Query<FileEntity>().CountAsync(x => x.VaultId == vault.Id && x.State == "active", ct),
            await Query<MemberEntity>().CountAsync(x => x.VaultId == vault.Id, ct));
    }

    public Task AcceptInvitationAsync(string token, AuthSession auth, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, ct);
        var invitation = await OpenInvitationAsync(token, ct);
        await db.LockAsync($"vault:{invitation.VaultId}", ct);
        if (!auth.User.EmailVerified || auth.User.Email != invitation.Email) throw Forbidden();
        if (auth.User.Status != "active" || string.IsNullOrEmpty(auth.User.PublicKey)) throw Conflict("Complete key setup and MFA before accepting an invitation.");
        if (await Query<MemberEntity>().AnyAsync(x => x.VaultId == invitation.VaultId && x.UserId == auth.UserId, ct))
            throw new ApiException(409, "ALREADY_MEMBER", "You are already a member.");
        db.Set<MemberEntity>().Add(new() { VaultId = invitation.VaultId, UserId = auth.UserId, Role = invitation.Role, Status = "pending" });
        db.Set<PendingGrantEntity>().Add(new() { VaultId = invitation.VaultId, UserId = auth.UserId, InvitationId = invitation.Id });
        invitation.Status = "accepted";
        await audit.AppendAsync(auth.UserId, "invite.accept", "vault", invitation.VaultId, invitation.VaultId, ct);
    }, ct);

    public async Task<IReadOnlyList<PendingGrantView>> PendingGrantsAsync(Guid userId, CancellationToken ct)
    {
        var managed = await Query<MemberEntity>().Where(x => x.UserId == userId && x.Status == "active" && (x.Role == "owner" || x.Role == "manager")).Select(x => x.VaultId).ToListAsync(ct);
        var grants = await Query<PendingGrantEntity>().Where(x => managed.Contains(x.VaultId)).ToListAsync(ct);
        var result = new List<PendingGrantView>();
        foreach (var grant in grants)
        {
            var user = await Query<UserEntity>().SingleOrDefaultAsync(x => x.Id == grant.UserId && x.Status == "active", ct);
            if (user is null || string.IsNullOrEmpty(user.PublicKey)) continue;
            var member = await Query<MemberEntity>().SingleOrDefaultAsync(x => x.VaultId == grant.VaultId && x.UserId == grant.UserId && x.Status == "pending", ct);
            if (member is null) continue;
            var vault = await Query<VaultEntity>().SingleAsync(x => x.Id == grant.VaultId, ct);
            var versions = await VaultVersionsAsync(vault.Id, ct);
            var ids = versions.Select(x => x.Id).ToArray();
            var keys = await Query<WrappedKeyEntity>().Where(x => ids.Contains(x.VersionId) && x.UserId == userId).ToDictionaryAsync(x => x.VersionId, ct);
            // Never advertise a partial grant as complete: another manager with all keys must handle it.
            if (keys.Count != versions.Count) continue;
            result.Add(new(grant.Id, vault.Id, vault.Name, member.Role,
                new(user.Id, user.Email, user.DisplayName, user.PublicKey, user.KeyVersion, user.Fingerprint),
                versions.Select(x => new GrantVersionView(x.FileId, x.Id,
                    new(x.Id, userId, keys[x.Id].KeyVersion, keys[x.Id].Wrapped), x.Digest)).ToList()));
        }
        return result;
    }

    public Task CompleteGrantAsync(Guid grantId, AuthSession auth, CompleteGrantInput input, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, ct);
        var actorId = auth.UserId;
        var grant = await Query<PendingGrantEntity>().SingleOrDefaultAsync(x => x.Id == grantId, ct) ?? throw Missing("Grant");
        await db.LockAsync($"vault:{grant.VaultId}", ct);
        await VaultAccessAsync(grant.VaultId, actorId, true, ct);
        var member = await Query<MemberEntity>().SingleOrDefaultAsync(x => x.VaultId == grant.VaultId && x.UserId == grant.UserId && x.Status == "pending", ct) ?? throw Conflict("The grant is no longer pending.");
        var recipient = await Query<UserEntity>().SingleOrDefaultAsync(x => x.Id == grant.UserId && x.Status == "active", ct) ?? throw Conflict("The recipient is not active.");
        var versions = await VaultVersionsAsync(grant.VaultId, ct);
        foreach (var fileId in versions.Select(x => x.FileId).Distinct().Order()) await db.LockAsync($"file:{fileId}", ct);
        var given = input.WrappedKeys ?? [];
        if (given.Length != versions.Count || given.Select(x => x.VersionId).Distinct().Count() != given.Length)
            throw new ApiException(422, "MISSING_WRAPPED_KEYS", "Every committed version needs exactly one envelope.");
        var byId = versions.ToDictionary(x => x.Id);
        foreach (var key in given)
        {
            if (!byId.TryGetValue(key.VersionId, out var version) || key.UserId != recipient.Id || key.KeyVersion != recipient.KeyVersion || key.VersionDigest != version.Digest)
                throw Conflict("The recipient or version changed; fetch the grant again.");
            Guard.Against(!CollaborationPolicy.IsRsaEnvelope(key.Wrapped), "An RSA-4096 envelope must contain 512 bytes.");
        }
        var versionIds = byId.Keys.ToArray();
        var actor = await Query<UserEntity>().SingleAsync(x => x.Id == actorId, ct);
        if (await Query<WrappedKeyEntity>().CountAsync(x => versionIds.Contains(x.VersionId) && x.UserId == actorId && x.KeyVersion == actor.KeyVersion, ct) != versions.Count)
            throw Forbidden();
        db.Set<WrappedKeyEntity>().RemoveRange(await Query<WrappedKeyEntity>().Where(x => x.UserId == recipient.Id && versionIds.Contains(x.VersionId)).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        db.Set<WrappedKeyEntity>().AddRange(given.Select(x => new WrappedKeyEntity { VersionId = x.VersionId, UserId = x.UserId, KeyVersion = x.KeyVersion, Wrapped = x.Wrapped }));
        member.Status = "active";
        db.Set<PendingGrantEntity>().Remove(grant);
        await audit.AppendAsync(actorId, "member.add", "vault", grant.VaultId, grant.VaultId, ct);
        await notifications.SendAsync(recipient.Id, "vault.added", "access", "Your vault keys are ready", "You can now open the vault.", link: $"/vaults/{grant.VaultId}", ct: ct);
    }, ct);
}
