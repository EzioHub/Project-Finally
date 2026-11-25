using Microsoft.EntityFrameworkCore;
using VaultShare.Application;
using VaultShare.Application.Identity;
using VaultShare.Domain;
using VaultShare.Infrastructure;

namespace VaultShare.Api.Endpoints;

public static class AdminEndpoints
{
    public sealed record RetentionInput(int Days);
    public sealed record UserPatch(string? Status, string? SystemRole);
    public sealed record PreferenceInput(string Key, bool Enabled);
    public sealed record AuditInput(Guid? VaultId, Guid? ActorId, string? Action, DateTimeOffset? From, DateTimeOffset? To);
    public static RouteGroupBuilder MapAdminEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/users/lookup", async (string email, HttpContext ctx, IdentityService identity, IVaultDb db, CancellationToken ct) =>
        {
            var auth = await identity.RequireAsync(ctx, ct: ct);
            await identity.ThrottleAsync("user-lookup", auth.UserId.ToString(), 30, TimeSpan.FromMinutes(1), ct);
            var normalized = IdentityService.Email(email);
            var u = await db.Set<UserEntity>().SingleOrDefaultAsync(x => x.Email == normalized && x.Status == "active" && x.PublicKey != "", ct) ?? throw new ApiException(404, "USER_NOT_FOUND", "No eligible account found.");
            return Results.Ok(new { userId = u.Id, u.Email, u.DisplayName, u.PublicKey, u.KeyVersion, u.Fingerprint });
        });
        api.MapGet("/team/members", async (HttpContext c, IRequestSecurity s, AdminService a, CancellationToken ct) => Results.Ok(await a.TeamAsync(await s.RequireAsync(c, ct: ct), ct)));
        api.MapGet("/team/invitations", async (HttpContext c, IRequestSecurity s, AdminService a, CancellationToken ct) => Results.Ok(await a.InvitationsAsync(await s.RequireAsync(c, ct: ct), ct)));
        api.MapGet("/storage/usage", async (HttpContext c, IRequestSecurity s, AdminService a, CancellationToken ct) => Results.Ok(await a.StorageAsync(await s.RequireAsync(c, ct: ct), ct)));
        api.MapPut("/storage/retention", async (RetentionInput input, HttpContext c, IRequestSecurity s, AdminService a, CancellationToken ct) => { var auth = await s.RequireAsync(c, ct: ct); await s.StepUpAsync(c, auth, "storage.retention", ct); await a.RetentionAsync(auth, input.Days, ct); return Results.NoContent(); });
        api.MapGet("/admin/overview", async (HttpContext c, IRequestSecurity s, AdminService a, CancellationToken ct) => Results.Ok(await a.OverviewAsync(await s.RequireAsync(c, ct: ct), ct)));
        api.MapGet("/admin/sessions", async (HttpContext c, IRequestSecurity s, AdminService a, CancellationToken ct) => Results.Ok(await a.AllSessionsAsync(await s.RequireAsync(c, ct: ct), ct)));
        api.MapDelete("/admin/sessions/{id:guid}", async (Guid id, HttpContext c, IRequestSecurity s, AdminService a, CancellationToken ct) => { var auth = await s.RequireAsync(c, ct: ct); await s.StepUpAsync(c, auth, "admin.user", ct); await a.RevokeUserSessionAsync(auth, id, ct); return Results.NoContent(); });
        api.MapGet("/admin/vaults", async (HttpContext c, IRequestSecurity s, AdminService a, CancellationToken ct) => Results.Ok(await a.AllVaultsAsync(await s.RequireAsync(c, ct: ct), ct)));
        api.MapGet("/admin/users", async (HttpContext c, IRequestSecurity s, AdminService a, string? search, int? page, int? pageSize, CancellationToken ct) => Results.Ok(await a.UsersAsync(await s.RequireAsync(c, ct: ct), search, page ?? 1, pageSize ?? 50, ct)));
        api.MapPatch("/admin/users/{id:guid}", async (Guid id, UserPatch input, HttpContext c, IRequestSecurity s, AdminService a, CancellationToken ct) => { var auth = await s.RequireAsync(c, ct: ct); await s.StepUpAsync(c, auth, "admin.user", ct); await a.PatchUserAsync(auth, id, input.Status, input.SystemRole, ct); return Results.NoContent(); });
        api.MapGet("/audit", async (HttpContext c, IRequestSecurity s, AdminService a, Guid? vaultId, Guid? actorId, string? action, DateTimeOffset? from, DateTimeOffset? to, int? page, int? pageSize, long? headSeq, CancellationToken ct) => Results.Ok(await a.AuditAsync(await s.RequireAsync(c, ct: ct), vaultId, actorId, action, from, to, page ?? 1, pageSize ?? 50, headSeq, ct)));
        api.MapGet("/audit/anchors", async (HttpContext c, IRequestSecurity s, AdminService a, CancellationToken ct) => { await s.RequireAsync(c, ct: ct); return Results.Ok(await a.AnchorsAsync(ct)); });
        api.MapPost("/audit/export", async (AuditInput input, HttpContext c, IRequestSecurity s, AdminService a, CancellationToken ct) => { var auth = await s.RequireAsync(c, ct: ct); await s.StepUpAsync(c, auth, "audit.export", ct); return Results.Ok(await a.ExportAsync(auth, input.VaultId, input.ActorId, input.Action, input.From, input.To, ct)); });
        api.MapGet("/notifications", async (HttpContext c, IRequestSecurity s, IVaultDb db, CancellationToken ct) =>
        {
            var auth = await s.RequireAsync(c, ct: ct);
            return Results.Ok(await db.Set<NotificationEntity>().Where(x => x.UserId == auth.UserId).OrderByDescending(x => x.CreatedAt).Take(100).Select(x => new { x.Id, x.Key, x.Category, x.Title, x.Body, x.Link, x.FileId, x.Read, x.CreatedAt }).ToListAsync(ct));
        });
        api.MapPost("/notifications/{id:guid}/read", async (Guid id, HttpContext c, IRequestSecurity s, IVaultDb db, CancellationToken ct) =>
        {
            var auth = await s.RequireAsync(c, ct: ct);
            await db.TransactionAsync(async () => { var n = await db.Set<NotificationEntity>().SingleOrDefaultAsync(x => x.Id == id && x.UserId == auth.UserId, ct) ?? throw new ApiException(404, "NOT_FOUND", "Notification not found."); n.Read = true; }, ct);
            return Results.NoContent();
        });
        api.MapPost("/notifications/read-all", async (HttpContext c, IRequestSecurity s, IVaultDb db, CancellationToken ct) =>
        {
            var auth = await s.RequireAsync(c, ct: ct);
            await db.TransactionAsync(async () => { foreach (var n in await db.Set<NotificationEntity>().Where(x => x.UserId == auth.UserId && !x.Read).ToListAsync(ct)) n.Read = true; }, ct); return Results.NoContent();
        });
        api.MapGet("/notification-settings", async (HttpContext c, IRequestSecurity s, IVaultDb db, CancellationToken ct) =>
        {
            var auth = await s.RequireAsync(c, ct: ct); var prefs = await db.Set<NotificationPrefEntity>().Where(x => x.UserId == auth.UserId).ToDictionaryAsync(x => x.Key, ct);
            return Results.Ok(Notifications.Kinds.Select(k => new { k.Key, k.Group, k.Label, k.Channels, enabled = k.Locked || (prefs.GetValueOrDefault(k.Key)?.Enabled ?? k.DefaultOn), k.Locked }));
        });
        api.MapPut("/notification-settings", async (PreferenceInput input, HttpContext c, IRequestSecurity s, IVaultDb db, CancellationToken ct) =>
        {
            var auth = await s.RequireAsync(c, ct: ct); var kind = Notifications.Kinds.FirstOrDefault(x => x.Key == input.Key) ?? throw new ApiException(400, "VALIDATION_FAILED", "Unknown notification preference.");
            Guard.Against(kind.Locked && !input.Enabled, "Security notifications cannot be disabled.");
            await db.TransactionAsync(async () => { var pref = await db.Set<NotificationPrefEntity>().SingleOrDefaultAsync(x => x.UserId == auth.UserId && x.Key == input.Key, ct); if (pref == null) db.Set<NotificationPrefEntity>().Add(new() { UserId = auth.UserId, Key = input.Key, Enabled = input.Enabled }); else pref.Enabled = input.Enabled; }, ct);
            return Results.NoContent();
        });
        return api;
    }
}
