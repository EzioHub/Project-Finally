using Microsoft.AspNetCore.Mvc;
using VaultShare.Application;
using VaultShare.Application.Files;

namespace VaultShare.Api.Endpoints;

public static class FileEndpoints
{
    public static RouteGroupBuilder MapFileEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/vaults/{vaultId:guid}/files", async (Guid vaultId, string? state, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(ctx, ct: ct);
            return Results.Ok(await service.VaultFilesAsync(vaultId, auth.UserId, state ?? "active", ct));
        });
        api.MapPost("/vaults/{vaultId:guid}/uploads", async (Guid vaultId, UploadInitRequest body, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(ctx, ct: ct);
            return Results.Ok(await service.StartUploadAsync(vaultId, auth.UserId, body, ct));
        });
        api.MapPost("/uploads/{versionId:guid}/commit", async (Guid versionId, CommitRequest body, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(ctx, ct: ct);
            return Results.Ok(await service.CommitUploadAsync(versionId, auth.UserId, body, ct, auth.SessionId));
        });
        api.MapPost("/uploads/{versionId:guid}/urls", async (Guid versionId, RenewUrlsRequest body, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(ctx, ct: ct);
            return Results.Ok(await service.RenewUploadAsync(versionId, auth.UserId, body, false, ct: ct));
        });
        api.MapDelete("/uploads/{versionId:guid}", async (Guid versionId, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(ctx, ct: ct);
            await service.AbortAsync(versionId, auth.UserId, ct: ct);
            return Results.NoContent();
        });

        api.MapGet("/files/favorites", async (HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
            Results.Ok(await service.LibraryAsync((await security.RequireAsync(ctx, ct: ct)).UserId, "favorites", ct)));
        api.MapGet("/files/index", async (HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
            Results.Ok(await service.LibraryAsync((await security.RequireAsync(ctx, ct: ct)).UserId, "index", ct)));
        api.MapGet("/files/trash", async (HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
            Results.Ok(await service.LibraryAsync((await security.RequireAsync(ctx, ct: ct)).UserId, "trash", ct)));
        api.MapGet("/files/recent", async (int? days, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
            Results.Ok(await service.RecentAsync((await security.RequireAsync(ctx, ct: ct)).UserId, days ?? 30, ct)));
        api.MapDelete("/files/recent", async (HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
        {
            await service.ClearRecentAsync((await security.RequireAsync(ctx, ct: ct)).UserId, ct);
            return Results.NoContent();
        });
        api.MapPost("/files/bulk", async (BulkRequest body, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(ctx, ct: ct);
            if (body.Action == "purge") await security.StepUpAsync(ctx, auth, "file.purge", ct);
            return Results.Ok(await service.BulkAsync(auth.UserId, body, ct));
        });
        api.MapGet("/files/{fileId:guid}", async (Guid fileId, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
            Results.Ok(await service.DetailAsync(fileId, (await security.RequireAsync(ctx, ct: ct)).UserId, ct)));
        api.MapGet("/files/{fileId:guid}/versions", async (Guid fileId, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
            Results.Ok(await service.VersionsAsync(fileId, (await security.RequireAsync(ctx, ct: ct)).UserId, ct)));
        api.MapGet("/files/{fileId:guid}/versions/{versionId:guid}/download", async (Guid fileId, Guid versionId, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
            Results.Ok(await service.DownloadAsync(fileId, versionId, (await security.RequireAsync(ctx, ct: ct)).UserId, ct)));
        api.MapPatch("/files/{fileId:guid}", async (Guid fileId, RenameRequest body, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
            Results.Ok(await service.RenameAsync(fileId, (await security.RequireAsync(ctx, ct: ct)).UserId, body, ct)));
        api.MapPost("/files/{fileId:guid}/move", async (Guid fileId, MoveRequest body, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(ctx, ct: ct);
            await security.StepUpAsync(ctx, auth, "file.move", ct);
            return Results.Ok(await service.MoveAsync(fileId, auth.UserId, body, ct));
        });
        api.MapDelete("/files/{fileId:guid}", async (Guid fileId, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
        {
            await service.ActionAsync(fileId, (await security.RequireAsync(ctx, ct: ct)).UserId, "trash", ct);
            return Results.NoContent();
        });
        api.MapPost("/files/{fileId:guid}/restore", async (Guid fileId, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
            Results.Ok(await service.ActionAsync(fileId, (await security.RequireAsync(ctx, ct: ct)).UserId, "restore", ct)));
        api.MapDelete("/files/{fileId:guid}/purge", async (Guid fileId, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(ctx, ct: ct);
            await security.StepUpAsync(ctx, auth, "file.purge", ct);
            await service.ActionAsync(fileId, auth.UserId, "purge", ct);
            return Results.NoContent();
        });
        api.MapPut("/files/{fileId:guid}/favorite", async (Guid fileId, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
        {
            await service.ActionAsync(fileId, (await security.RequireAsync(ctx, ct: ct)).UserId, "favorite", ct);
            return Results.NoContent();
        });
        api.MapDelete("/files/{fileId:guid}/favorite", async (Guid fileId, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
        {
            await service.ActionAsync(fileId, (await security.RequireAsync(ctx, ct: ct)).UserId, "unfavorite", ct);
            return Results.NoContent();
        });
        api.MapPost("/versions/{versionId:guid}/rekey", async (Guid versionId, RekeyInitRequest body, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(ctx, ct: ct);
            await security.StepUpAsync(ctx, auth, "keys.rotate", ct);
            return Results.Ok(await service.StartRekeyAsync(versionId, auth.UserId, body, ct));
        });
        api.MapPost("/versions/{versionId:guid}/rekey/{rekeyId:guid}/commit", async (Guid versionId, Guid rekeyId, RekeyCommitRequest body, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(ctx, ct: ct);
            await security.StepUpAsync(ctx, auth, "keys.rotate", ct);
            await service.CommitRekeyAsync(versionId, rekeyId, auth.UserId, body, ct, auth.SessionId);
            return Results.NoContent();
        });
        api.MapPost("/versions/{versionId:guid}/rekey/{rekeyId:guid}/urls", async (Guid versionId, Guid rekeyId, RenewUrlsRequest body, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
        {
            var auth = await security.RequireAsync(ctx, ct: ct);
            return Results.Ok(await service.RenewUploadAsync(rekeyId, auth.UserId, body, true, versionId, ct));
        });
        api.MapDelete("/versions/{versionId:guid}/rekey/{rekeyId:guid}", async (Guid versionId, Guid rekeyId, HttpContext ctx, IRequestSecurity security, FileService service, CancellationToken ct) =>
        {
            await service.AbortAsync(rekeyId, (await security.RequireAsync(ctx, ct: ct)).UserId, true, versionId, ct);
            return Results.NoContent();
        });
        return api;
    }
}
