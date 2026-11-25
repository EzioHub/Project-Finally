using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using VaultShare.Application;
using VaultShare.Application.Collaboration;
using VaultShare.Application.Files;
using VaultShare.Domain;

namespace VaultShare.Api.Endpoints;

public static class AccountEndpoints
{
    public sealed record DeleteAccountInput(string ConfirmEmail);
    public sealed record AvatarUpload(IFormFile File);
    public sealed record AvatarResult(string AvatarUrl);
    public static RouteGroupBuilder MapAccountEndpoints(this RouteGroupBuilder api)
    {
        api.MapPut("/me/avatar", async (HttpContext ctx, IRequestSecurity security, IVaultDb db, IObjectStore store, IAuditWriter audit, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(ctx, ct: ct);
            Guard.Against(!ctx.Request.HasFormContentType || ctx.Request.ContentLength > 1_020_000, "Upload a PNG or JPEG of at most 1,000,000 bytes.");
            var form = await ctx.Request.ReadFormAsync(ct); var file = form.Files.GetFile("file");
            Guard.Against(file == null || file.Length <= 0 || file.Length > 1_000_000, "Upload a PNG or JPEG of at most 1,000,000 bytes.");
            using var input = new MemoryStream(); await file!.CopyToAsync(input, ct); input.Position = 0;
            using var data = SKData.CreateCopy(input.ToArray());
            using var codec = SKCodec.Create(data);
            Guard.Against(codec == null || codec.Info.Width <= 0 || codec.Info.Height <= 0 || codec.Info.Width > 2048 || codec.Info.Height > 2048 || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg), "Use a PNG or JPEG up to 2048 × 2048 pixels.");
            using var bitmap = SKBitmap.Decode(codec);
            Guard.Against(bitmap == null, "The avatar could not be decoded.");
            var scale = Math.Min(1d, 256d / Math.Max(bitmap!.Width, bitmap.Height));
            using var resized = bitmap.Resize(new SKImageInfo(Math.Max(1, (int)(bitmap.Width * scale)), Math.Max(1, (int)(bitmap.Height * scale))), new SKSamplingOptions(SKFilterMode.Linear));
            using var image = SKImage.FromBitmap(resized ?? bitmap);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            using var output = new MemoryStream(encoded.ToArray());
            var id = Guid.NewGuid(); var stored = await store.PutAsync("avatars/" + id.ToString("N"), output, "image/png", ct);
            try
            {
                await db.TransactionAsync(async () =>
                {
                    await db.ReloadAsync(auth.User, ct);
                    await db.ReloadAsync(auth.Session, ct);
                    Guard.Against(auth.User.Status != "active" || auth.Session.RevokedAt != null || auth.Session.ExpiresAt <= DateTimeOffset.UtcNow, "Account unavailable.", "UNAUTHENTICATED", 401);
                    foreach (var old in await db.Set<AvatarEntity>().Where(x => x.UserId == auth.UserId).ToListAsync(ct))
                    {
                        db.Set<WorkItemEntity>().Add(new() { Kind = "delete-object", Payload = JsonSerializer.Serialize(new { key = old.ObjectKey, versionId = old.ObjectVersionId }) });
                        db.Set<AvatarEntity>().Remove(old);
                    }
                    db.Set<AvatarEntity>().Add(new() { Id = id, UserId = auth.UserId, ObjectKey = stored.Key, ObjectVersionId = stored.VersionId });
                    auth.User.AvatarUrl = "/api/v1/avatars/" + id;
                    await audit.AppendAsync(auth.UserId, "account.avatar", "user", auth.UserId, ct: ct);
                }, ct);
            }
            catch { await store.DeleteAsync(stored.Key, stored.VersionId, ct); throw; }
            return Results.Ok(new AvatarResult(auth.User.AvatarUrl!));
        }).Accepts<AvatarUpload>("multipart/form-data").Produces<AvatarResult>().DisableAntiforgery();
        api.MapGet("/avatars/{id:guid}", async (Guid id, IVaultDb db, IObjectStore store, CancellationToken ct) =>
        {
            var avatar = await db.Set<AvatarEntity>().FindAsync([id], ct) ?? throw new ApiException(404, "NOT_FOUND", "Avatar not found.");
            return Results.Redirect(await store.GetUrlAsync(avatar.ObjectKey, avatar.ObjectVersionId, DateTimeOffset.UtcNow.AddMinutes(5), ct));
        });
        api.MapDelete("/me", async ([Microsoft.AspNetCore.Mvc.FromBody] DeleteAccountInput input, HttpContext ctx, IRequestSecurity security, IVaultDb db, CollaborationService collaboration, FileReadService files, FileService fileService, IAuditWriter audit, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(ctx, ct: ct); await security.StepUpAsync(ctx, auth, "account.delete", ct);
            await db.TransactionAsync(async () =>
            {
                await db.ReloadAsync(auth.User, ct);
                await db.ReloadAsync(auth.Session, ct);
                Guard.Against(auth.User.Status != "active" || auth.Session.RevokedAt != null || auth.Session.ExpiresAt <= DateTimeOffset.UtcNow, "Your session is no longer active.", "UNAUTHENTICATED", 401);
                Guard.Against(input.ConfirmEmail != auth.User.Email, "Type your exact email address to confirm.");
                if (auth.User.SystemRole == "admin") Guard.Against(await db.Set<UserEntity>().CountAsync(x => x.SystemRole == "admin" && x.Status == "active", ct) <= 1, "Transfer administrator responsibility first.", "STATE_CONFLICT", 409);
                var vaults = await db.Set<VaultEntity>().Where(x => x.OwnerId == auth.UserId).ToListAsync(ct);
                var ids = vaults.Select(v => v.Id).ToArray();
                Guard.Against(await db.Set<MemberEntity>().AnyAsync(x => ids.Contains(x.VaultId) && x.UserId != auth.UserId, ct), "Transfer shared vault ownership before deleting the account.", "OWNS_SHARED_VAULTS", 409);
                foreach (var vault in vaults) await collaboration.DeleteVaultAsync(vault.Id, auth, ct);
                foreach (var upload in await db.Set<UploadSessionEntity>().Where(x => x.CreatedBy == auth.UserId && x.State == "pending").ToListAsync(ct))
                    await fileService.AbortAsync(upload.Id, auth.UserId, upload.Kind == "rekey", upload.VersionId, ct);
                var shares = await db.Set<ShareEntity>().Where(x => x.UserId == auth.UserId || x.SharedBy == auth.UserId).ToListAsync(ct);
                db.Set<ShareEntity>().RemoveRange(shares);
                foreach (var link in await db.Set<LinkEntity>().Where(x => x.CreatedBy == auth.UserId).ToListAsync(ct)) { link.Revoked = true; link.ReWrapped = null; }
                db.Set<WrappedKeyEntity>().RemoveRange(await db.Set<WrappedKeyEntity>().Where(x => x.UserId == auth.UserId).ToListAsync(ct));
                db.Set<MemberEntity>().RemoveRange(await db.Set<MemberEntity>().Where(x => x.UserId == auth.UserId).ToListAsync(ct));
                db.Set<PendingGrantEntity>().RemoveRange(await db.Set<PendingGrantEntity>().Where(x => x.UserId == auth.UserId).ToListAsync(ct));
                db.Set<InvitationEntity>().RemoveRange(await db.Set<InvitationEntity>().Where(x => x.InvitedBy == auth.UserId || x.Email == auth.User.Email).ToListAsync(ct));
                db.Set<FactorEntity>().RemoveRange(await db.Set<FactorEntity>().Where(x => x.UserId == auth.UserId).ToListAsync(ct));
                db.Set<RecoveryCodeEntity>().RemoveRange(await db.Set<RecoveryCodeEntity>().Where(x => x.UserId == auth.UserId).ToListAsync(ct));
                db.Set<ChallengeEntity>().RemoveRange(await db.Set<ChallengeEntity>().Where(x => x.UserId == auth.UserId).ToListAsync(ct));
                db.Set<NotificationEntity>().RemoveRange(await db.Set<NotificationEntity>().Where(x => x.UserId == auth.UserId).ToListAsync(ct));
                db.Set<NotificationPrefEntity>().RemoveRange(await db.Set<NotificationPrefEntity>().Where(x => x.UserId == auth.UserId).ToListAsync(ct));
                db.Set<FavoriteEntity>().RemoveRange(await db.Set<FavoriteEntity>().Where(x => x.UserId == auth.UserId).ToListAsync(ct));
                db.Set<FileAccessEntity>().RemoveRange(await db.Set<FileAccessEntity>().Where(x => x.UserId == auth.UserId).ToListAsync(ct));
                var sessions = await db.Set<SessionEntity>().Where(x => x.UserId == auth.UserId).ToListAsync(ct);
                var sessionIds = sessions.Select(x => x.Id).ToArray();
                db.Set<RefreshTokenEntity>().RemoveRange(await db.Set<RefreshTokenEntity>().Where(x => sessionIds.Contains(x.SessionId)).ToListAsync(ct));
                db.Set<SessionEntity>().RemoveRange(sessions);
                db.Set<KeyHistoryEntity>().RemoveRange(await db.Set<KeyHistoryEntity>().Where(x => x.UserId == auth.UserId).ToListAsync(ct));
                foreach (var avatar in await db.Set<AvatarEntity>().Where(x => x.UserId == auth.UserId).ToListAsync(ct)) { db.Set<WorkItemEntity>().Add(new() { Kind = "delete-object", Payload = JsonSerializer.Serialize(new { key = avatar.ObjectKey, versionId = avatar.ObjectVersionId }) }); db.Set<AvatarEntity>().Remove(avatar); }
                await db.SaveChangesAsync(ct);
                foreach (var share in shares.Where(x => x.UserId != auth.UserId))
                {
                    var f = await db.Set<FileEntity>().FindAsync([share.FileId], ct);
                    if (f == null || await files.GetFileRoleAsync(f, share.UserId, ct) != null) continue;
                    var versions = await db.Set<VersionEntity>().Where(x => x.FileId == share.FileId).Select(x => x.Id).ToArrayAsync(ct);
                    db.Set<WrappedKeyEntity>().RemoveRange(await db.Set<WrappedKeyEntity>().Where(x => x.UserId == share.UserId && versions.Contains(x.VersionId)).ToListAsync(ct));
                }
                auth.User.Email = "deleted-" + auth.UserId.ToString("N") + "@invalid"; auth.User.DisplayName = "deleted account"; auth.User.AvatarUrl = null; auth.User.Status = "deleted";
                auth.User.SaltAuth = auth.User.SaltWrap = auth.User.VerifierHash = auth.User.PublicKey = auth.User.SealedPrivateKey = auth.User.SealedRecoveryKey = auth.User.Fingerprint = "";
                await audit.AppendAsync(auth.UserId, "account.delete", "user", auth.UserId, ct: ct);
            }, ct);
            ctx.Response.Cookies.Delete("vs_refresh", new CookieOptions { Path = "/api/v1/auth", Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict });
            return Results.NoContent();
        });
        return api;
    }
}
