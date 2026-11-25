using VaultShare.Application;
using VaultShare.Application.Collaboration;

namespace VaultShare.Api.Endpoints;

public static class CollaborationEndpoints
{
    public static RouteGroupBuilder MapCollaborationEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/vaults", async (HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
            Results.Ok(await service.ListVaultsAsync((await security.RequireAsync(http, ct: ct)).UserId, ct)));
        api.MapPost("/vaults", async (CreateVaultInput body, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(http, ct: ct);
            if (body.Members?.Length > 0) await security.StepUpAsync(http, auth, "member.invite", ct);
            var result = await service.CreateVaultAsync(auth, body, ct);
            return Results.Created($"/api/v1/vaults/{result.Id}", result);
        });
        api.MapGet("/vaults/{vaultId:guid}", async (Guid vaultId, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
            Results.Ok(await service.GetVaultAsync(vaultId, (await security.RequireAsync(http, ct: ct)).UserId, ct)));
        api.MapPatch("/vaults/{vaultId:guid}", async (Guid vaultId, UpdateVaultInput body, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
            Results.Ok(await service.UpdateVaultAsync(vaultId, await security.RequireAsync(http, ct: ct), body, ct)));
        api.MapPost("/vaults/{vaultId:guid}/transfer", async (Guid vaultId, TransferVaultInput body, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(http, ct: ct);
            await security.StepUpAsync(http, auth, "vault.transfer", ct);
            await service.TransferVaultAsync(vaultId, auth, body, ct);
            return Results.NoContent();
        });
        api.MapDelete("/vaults/{vaultId:guid}", async (Guid vaultId, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(http, ct: ct);
            await security.StepUpAsync(http, auth, "vault.delete", ct);
            await service.DeleteVaultAsync(vaultId, auth, ct);
            return Results.NoContent();
        });
        api.MapGet("/vaults/{vaultId:guid}/members", async (Guid vaultId, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
            Results.Ok(await service.MembersAsync(vaultId, (await security.RequireAsync(http, ct: ct)).UserId, ct)));
        api.MapPatch("/vaults/{vaultId:guid}/members/{userId:guid}", async (Guid vaultId, Guid userId, ChangeRoleInput body, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(http, ct: ct);
            await security.StepUpAsync(http, auth, "member.role", ct);
            return Results.Ok(await service.ChangeMemberAsync(vaultId, userId, auth, body, ct));
        });
        api.MapDelete("/vaults/{vaultId:guid}/members/{userId:guid}", async (Guid vaultId, Guid userId, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(http, ct: ct);
            await security.StepUpAsync(http, auth, "member.revoke", ct);
            return Results.Ok(await service.RemoveMemberAsync(vaultId, userId, auth, ct));
        });
        api.MapGet("/vaults/{vaultId:guid}/invitations", async (Guid vaultId, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
            Results.Ok(await service.InvitationsAsync(vaultId, (await security.RequireAsync(http, ct: ct)).UserId, ct)));
        api.MapPost("/vaults/{vaultId:guid}/invitations", async (Guid vaultId, InviteInput body, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(http, ct: ct);
            await security.StepUpAsync(http, auth, "member.invite", ct);
            var result = await service.InviteAsync(vaultId, auth, body, ct);
            return Results.Created($"/api/v1/invitations/{result.Id}", result);
        });
        api.MapDelete("/invitations/{invitationId:guid}", async (Guid invitationId, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(http, ct: ct);
            await security.StepUpAsync(http, auth, "member.invite", ct);
            await service.CancelInvitationAsync(invitationId, auth, ct);
            return Results.NoContent();
        });
        api.MapGet("/invitations/by-token/{token}", async (string token, HttpContext http, VaultShare.Application.Identity.IdentityService identity, CollaborationService service, CancellationToken ct) =>
        {
            await identity.ThrottleAsync("invite-token-ip", http.Connection.RemoteIpAddress?.ToString() ?? "unknown", 60, TimeSpan.FromMinutes(1), ct);
            return Results.Ok(await service.PreviewInvitationAsync(token, ct));
        });
        api.MapPost("/invitations/by-token/{token}/accept", async (string token, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
        {
            await service.AcceptInvitationAsync(token, await security.RequireAsync(http, ct: ct), ct);
            return Results.NoContent();
        });
        api.MapGet("/grants/pending", async (HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
            Results.Ok(await service.PendingGrantsAsync((await security.RequireAsync(http, ct: ct)).UserId, ct)));
        api.MapPost("/grants/{grantId:guid}/complete", async (Guid grantId, CompleteGrantInput body, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(http, ct: ct);
            await security.StepUpAsync(http, auth, "member.invite", ct);
            await service.CompleteGrantAsync(grantId, auth, body, ct);
            return Results.NoContent();
        });
        api.MapGet("/files/{fileId:guid}/shares", async (Guid fileId, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
            Results.Ok(await service.FileSharesAsync(fileId, (await security.RequireAsync(http, ct: ct)).UserId, ct)));
        api.MapPost("/files/{fileId:guid}/shares", async (Guid fileId, CreateShareInput body, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(http, ct: ct);
            await security.StepUpAsync(http, auth, "share.grant", ct);
            var result = await service.CreateShareAsync(fileId, auth, body, ct);
            return Results.Created($"/api/v1/files/{fileId}/shares/{result.UserId}", result);
        });
        api.MapPatch("/files/{fileId:guid}/shares/{userId:guid}", async (Guid fileId, Guid userId, ChangeRoleInput body, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(http, ct: ct);
            await security.StepUpAsync(http, auth, "share.change", ct);
            return Results.Ok(await service.ChangeShareAsync(fileId, userId, auth, body, ct));
        });
        api.MapDelete("/files/{fileId:guid}/shares/{userId:guid}", async (Guid fileId, Guid userId, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(http, ct: ct);
            await security.StepUpAsync(http, auth, "share.revoke", ct);
            return Results.Ok(await service.RevokeShareAsync(fileId, userId, auth, ct));
        });
        api.MapGet("/shares/incoming", async (HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
            Results.Ok(await service.IncomingSharesAsync((await security.RequireAsync(http, ct: ct)).UserId, ct)));
        api.MapGet("/shares/outgoing", async (HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
            Results.Ok(await service.OutgoingSharesAsync((await security.RequireAsync(http, ct: ct)).UserId, ct)));
        api.MapPost("/files/{fileId:guid}/links", async (Guid fileId, CreateLinkInput body, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(http, ct: ct);
            await security.StepUpAsync(http, auth, "link.create", ct);
            var result = await service.CreateLinkAsync(fileId, auth, body, ct);
            return Results.Created($"/api/v1/links/{result.Id}", result);
        });
        api.MapGet("/links", async (HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
            Results.Ok(await service.LinksAsync((await security.RequireAsync(http, ct: ct)).UserId, ct)));
        api.MapDelete("/links/{linkId:guid}", async (Guid linkId, HttpContext http, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(http, ct: ct);
            await security.StepUpAsync(http, auth, "link.revoke", ct);
            await service.RevokeLinkAsync(linkId, auth, ct);
            return Results.NoContent();
        });
        api.MapGet("/public/links/{token}", async (string token, HttpContext http, VaultShare.Application.Identity.IdentityService identity, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
        {
            await identity.ThrottleAsync("public-link-ip", http.Connection.RemoteIpAddress?.ToString() ?? "unknown", 60, TimeSpan.FromMinutes(1), ct);
            Guid? userId = await service.LinkRequiresSignInAsync(token, ct) ? (await security.RequireAsync(http, ct: ct)).UserId : null;
            return Results.Ok(await service.PublicLinkAsync(token, userId, ct));
        });
        api.MapPost("/public/links/{token}/download", async (string token, HttpContext http, VaultShare.Application.Identity.IdentityService identity, IRequestSecurity security, CollaborationService service, CancellationToken ct) =>
        {
            await identity.ThrottleAsync("public-link-dl-ip", http.Connection.RemoteIpAddress?.ToString() ?? "unknown", 60, TimeSpan.FromMinutes(1), ct);
            var auth = await service.LinkRequiresSignInAsync(token, ct) ? await security.RequireAsync(http, ct: ct) : null;
            return Results.Ok(await service.PublicDownloadAsync(token, auth, ct));
        });
        return api;
    }
}
