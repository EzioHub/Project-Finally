using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using VaultShare.Application;
using VaultShare.Application.Identity;

namespace VaultShare.Api.Endpoints;

public static class IdentityEndpoints
{
    public static RouteGroupBuilder MapIdentityEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/auth/prelogin", async (EmailRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
            Results.Ok(await service.PreloginAsync(body, Device(http), ct)));
        api.MapPost("/auth/register", async (RegisterRequest body, HttpContext http, IdentityService service, IConfiguration config, CancellationToken ct) =>
        {
            await service.RegisterAsync(body, Device(http), ct);
            if (config.GetValue<bool>("Demo:PublicInbox")) RegProofCookie(http, service.CreateRegistrationProof(body.Email));
            return Results.Accepted();
        });
        api.MapPost("/auth/resend-verification", async (EmailRequest body, HttpContext http, IdentityService service, IConfiguration config, CancellationToken ct) =>
        {
            await service.ResendAsync(body, Device(http), ct);
            if (config.GetValue<bool>("Demo:PublicInbox")) RegProofCookie(http, service.CreateRegistrationProof(body.Email));
            return Results.Accepted();
        });
        api.MapPost("/auth/verify-email", async (VerifyEmailRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
        {
            var verified = await service.VerifyEmailAsync(body, Device(http), ct);
            http.Response.Cookies.Delete("vs_reg_proof", RegProofCookieSettings());
            return Session(http, verified);
        });
        api.MapPost("/auth/login", async (LoginRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
        {
            var result = await service.LoginAsync(body, Device(http), ct);
            return result is SessionIssue session ? Session(http, session) : Results.Ok(result);
        });
        api.MapPost("/auth/login/mfa", async (LoginMfaRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
            Session(http, await service.LoginMfaAsync(body, Device(http), ct)));
        api.MapPost("/auth/login/webauthn/options", async (WebAuthnOptionsRequest body, IdentityService service, CancellationToken ct) =>
            Results.Ok(await service.WebAuthnLoginOptionsAsync(body, ct)));
        api.MapPost("/auth/login/webauthn", async (WebAuthnLoginRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
            Session(http, await service.WebAuthnLoginAsync(body, Device(http), ct)));
        api.MapPost("/auth/refresh", async (HttpContext http, IdentityService service, IOptions<IdentityOptions> options, CancellationToken ct) =>
        {
            Origin(http, options.Value);
            try
            {
                var result = await service.RefreshAsync(http.Request.Cookies["vs_refresh"], ct);
                Cookie(http, result.RefreshToken, result.Remember, result.RefreshExpiresAt);
                return Results.Ok(new { result.AccessToken, expiresIn = 600 });
            }
            catch (ApiException) { ClearCookie(http); throw; }
        });
        api.MapPost("/auth/logout", async (HttpContext http, IdentityService service, IOptions<IdentityOptions> options, CancellationToken ct) =>
        {
            Origin(http, options.Value);
            await service.LogoutAsync(http.Request.Cookies["vs_refresh"], ct);
            ClearCookie(http); return Results.NoContent();
        });
        api.MapPost("/auth/step-up", async (StepUpRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
            Results.Ok(await service.StepUpAsync(await service.RequireAsync(http, ct: ct), body, ct)));
        api.MapPost("/auth/step-up/webauthn/options", async (ActionRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
            Results.Ok(await service.StepUpOptionsAsync(await service.RequireAsync(http, ct: ct), body, ct)));
        api.MapPost("/auth/recovery/start", async (RecoveryStartRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
        { await service.RecoveryStartAsync(body, Device(http), ct); return Results.Accepted(); });
        api.MapPost("/auth/recovery/verify", async (TokenRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
        {
            await service.ThrottleAsync("recovery-verify-ip", Device(http).IpAddress, 30, TimeSpan.FromMinutes(15), ct);
            return Results.Ok(await service.RecoveryVerifyAsync(body, ct));
        });
        api.MapPost("/auth/recovery/complete", async (RecoveryCompleteRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
        {
            await service.ThrottleAsync("recovery-complete-ip", Device(http).IpAddress, 10, TimeSpan.FromMinutes(15), ct);
            await service.RecoveryCompleteAsync(body, ct); ClearCookie(http); return Results.NoContent();
        });
        api.MapPost("/mfa/totp/setup", async (HttpContext http, IdentityService service, CancellationToken ct) =>
        {
            var auth = await service.RequireAsync(http, true, ct);
            if (auth.User.Status == "active") await service.StepUpAsync(http, auth, "mfa.add", ct);
            return Results.Ok(await service.TotpSetupAsync(auth, ct));
        });
        api.MapPost("/mfa/totp/confirm", async (TotpConfirmRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
            Results.Ok(await service.TotpConfirmAsync(await service.RequireAsync(http, true, ct), body, ct)));
        api.MapPost("/mfa/webauthn/options", async (HttpContext http, IdentityService service, CancellationToken ct) =>
        {
            var auth = await service.RequireAsync(http, true, ct);
            if (auth.User.Status == "active") await service.StepUpAsync(http, auth, "mfa.add", ct);
            return Results.Ok(await service.WebAuthnRegisterOptionsAsync(auth, ct));
        });
        api.MapPost("/mfa/webauthn/register", async (WebAuthnRegisterRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
            Results.Ok(await service.WebAuthnRegisterAsync(await service.RequireAsync(http, true, ct), body, ct)));
        api.MapPost("/mfa/recovery-codes", async (HttpContext http, IdentityService service, CancellationToken ct) =>
            Results.Ok(await service.RecoveryCodesAsync(http, await service.RequireAsync(http, true, ct), ct)));
        api.MapPost("/mfa/recovery-codes/confirm", async (CodeRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
        { await service.ConfirmRecoveryCodeAsync(await service.RequireAsync(http, true, ct), body, ct); return Results.NoContent(); });
        api.MapGet("/mfa/factors", async (HttpContext http, IdentityService service, CancellationToken ct) =>
            Results.Ok(await service.FactorsAsync(await service.RequireAsync(http, true, ct), ct)));
        api.MapDelete("/mfa/factors/{id:guid}", async (Guid id, HttpContext http, IdentityService service, CancellationToken ct) =>
        {
            var auth = await service.RequireAsync(http, ct: ct); await service.StepUpAsync(http, auth, "mfa.remove", ct);
            await service.RemoveFactorAsync(auth, id, ct); return Results.NoContent();
        });
        api.MapPost("/keys/setup", async (KeySetupRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
        { await service.KeySetupAsync(await service.RequireAsync(http, true, ct), body, ct); return Results.NoContent(); });
        api.MapGet("/keys/me", async (HttpContext http, IdentityService service, CancellationToken ct) =>
            Results.Ok(service.MyKeys(await service.RequireAsync(http, true, ct))));
        api.MapGet("/me", async (HttpContext http, IdentityService service, CancellationToken ct) =>
            Results.Ok(await service.UserDtoAsync((await service.RequireAsync(http, true, ct)).User, ct)));
        api.MapPatch("/me", async (ProfileRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
            Results.Ok(await service.UpdateProfileAsync(await service.RequireAsync(http, ct: ct), body, ct)));
        api.MapPost("/me/password", async (ChangePasswordRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
        { await service.ChangePasswordAsync(await service.RequireAsync(http, ct: ct), body, ct); return Results.NoContent(); });
        api.MapPut("/security/idle-lock", async (IdleLockRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
        { await service.IdleLockAsync(await service.RequireAsync(http, ct: ct), body, ct); return Results.NoContent(); });
        api.MapGet("/security/overview", async (HttpContext http, IdentityService service, CancellationToken ct) =>
            Results.Ok(await service.SecurityOverviewAsync(await service.RequireAsync(http, ct: ct), ct)));
        api.MapGet("/sessions", async (HttpContext http, IdentityService service, CancellationToken ct) =>
            Results.Ok(await service.SessionsAsync(await service.RequireAsync(http, ct: ct), ct)));
        api.MapDelete("/sessions/{id:guid}", async (Guid id, HttpContext http, IdentityService service, CancellationToken ct) =>
        { await service.RevokeSessionAsync(await service.RequireAsync(http, ct: ct), id, ct); return Results.NoContent(); });
        api.MapDelete("/sessions", async (HttpContext http, IdentityService service, CancellationToken ct) =>
        { await service.RevokeOthersAsync(await service.RequireAsync(http, ct: ct), ct); return Results.NoContent(); });
        api.MapGet("/keys/history", async (HttpContext http, IdentityService service, CancellationToken ct) =>
            Results.Ok(await service.KeyHistoryAsync(await service.RequireAsync(http, ct: ct), ct)));
        api.MapGet("/keys/me/wrapped", async (HttpContext http, IdentityService service, CancellationToken ct) =>
            Results.Ok(await service.WrappedKeysAsync(await service.RequireAsync(http, ct: ct), ct)));
        api.MapPost("/keys/rotate", async (RotateKeysRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
        {
            var auth = await service.RequireAsync(http, ct: ct); await service.StepUpAsync(http, auth, "keys.rotate", ct);
            await service.RotateKeysAsync(auth, body, ct); return Results.NoContent();
        });
        api.MapPost("/keys/reset", async (RotateKeysRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
        {
            var auth = await service.RequireAsync(http, ct: ct); await service.StepUpAsync(http, auth, "keys.rotate", ct);
            await service.ResetKeysAsync(auth, body, ct); ClearCookie(http); return Results.NoContent();
        });
        api.MapPost("/keys/recovery-kit", async (RecoveryKitRequest body, HttpContext http, IdentityService service, CancellationToken ct) =>
        {
            var auth = await service.RequireAsync(http, ct: ct); await service.StepUpAsync(http, auth, "keys.recovery", ct);
            await service.RecoveryKitAsync(auth, body, ct); return Results.NoContent();
        });
        return api;
    }

    private static RequestDevice Device(HttpContext http) => new(http.Request.Headers.UserAgent.ToString(), http.Connection.RemoteIpAddress?.ToString() ?? "unknown");
    private static void Origin(HttpContext http, IdentityOptions options)
    {
        if (!IdentityService.IsOriginAllowed(http, options))
            throw new ApiException(403, "FORBIDDEN_ROLE", "This request origin is not allowed.");
    }
    private static IResult Session(HttpContext http, SessionIssue session)
    { Cookie(http, session.RefreshToken, session.Remember, session.RefreshExpiresAt); return Results.Ok(session.Body); }
    private static CookieOptions CookieSettings() => new() { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/api/v1/auth", IsEssential = true };
    private static void Cookie(HttpContext http, string value, bool remember, DateTimeOffset expires)
    {
        var cookie = CookieSettings();
        if (remember) cookie.Expires = expires;
        http.Response.Cookies.Append("vs_refresh", value, cookie);
        http.Response.Headers.CacheControl = "no-store";
    }
    private static void ClearCookie(HttpContext http) => http.Response.Cookies.Delete("vs_refresh", CookieSettings());
    private static CookieOptions RegProofCookieSettings() => new() { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/api/v1/public/test-inbox", MaxAge = TimeSpan.FromMinutes(10), IsEssential = true };
    private static void RegProofCookie(HttpContext http, string value) => http.Response.Cookies.Append("vs_reg_proof", value, RegProofCookieSettings());
}
