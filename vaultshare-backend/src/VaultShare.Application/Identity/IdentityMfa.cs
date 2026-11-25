using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using VaultShare.Domain;

namespace VaultShare.Application.Identity;

public sealed partial class IdentityService
{
    private async Task FailedFactorAsync(Guid userId, CancellationToken ct)
    {
        await audit.AppendAsync(userId, "auth.login_failed", "user", userId, ct: ct);
        await notifications.SendAsync(userId, "security.failed_factor", "security", "A second factor was rejected",
            "A sign-in or sensitive action failed second-factor verification.", link: "/settings/security", email: true, ct: ct);
    }

    private async Task<bool> SecondFactorAsync(Guid userId, string method, string? code, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(code) || code.Length > 64) return false;
        if (method == "totp")
        {
            var factors = await db.Set<FactorEntity>().Where(x => x.UserId == userId && x.Type == "totp" && x.Confirmed).ToListAsync(ct);
            foreach (var factor in factors)
            {
                if (factor.ProtectedSecret == null) continue;
                if (IdentityCrypto.VerifyTotp(protector.Unprotect(factor.ProtectedSecret), code, Now, factor.LastTotpStep, out var step))
                { factor.LastTotpStep = step; factor.LastUsedAt = Now; return true; }
            }
        }
        if (method == "recovery")
        {
            var codes = await db.Set<RecoveryCodeEntity>().Where(c => c.UserId == userId && c.UsedAt == null).ToListAsync(ct);
            foreach (var row in codes)
            {
                if (await crypto.VerifyAsync(IdentityCrypto.NormalizeCode(code), row.Hash)) { row.UsedAt = Now; return true; }
            }
        }
        return false;
    }

    private static void RequireKeys(AuthSession auth)
    { Guard.Against(auth.User.Status == "pendingKeys" || auth.User.KeyVersion < 1, "Complete key setup before enrolling a factor.", "FORBIDDEN_ROLE", 403); }

    public Task<object> TotpSetupAsync(AuthSession auth, CancellationToken ct) => db.TransactionAsync<object>(async () =>
    {
        RequireKeys(auth);
        await db.LockAsync("identity:" + auth.UserId, ct);
            await FreshAuthAsync(auth, true, ct);
        var pending = await db.Set<FactorEntity>().Where(f => f.UserId == auth.UserId && f.Type == "totp" && !f.Confirmed).ToListAsync(ct);
        db.Set<FactorEntity>().RemoveRange(pending);
        var secret = IdentityCrypto.NewTotpSecret();
        db.Set<FactorEntity>().Add(new FactorEntity { UserId = auth.UserId, Type = "totp", Label = "Authenticator app",
            ProtectedSecret = protector.Protect(secret), CreatedAt = Now });
        return new { secret, otpauthUri = $"otpauth://totp/{Uri.EscapeDataString("VaultShare:" + auth.User.Email)}?secret={secret}&issuer=VaultShare&algorithm=SHA1&digits=6&period=30" };
    }, ct);

    public async Task<object> TotpConfirmAsync(AuthSession auth, TotpConfirmRequest body, CancellationToken ct)
    {
        RequireKeys(auth);
        await ThrottleAsync("totp-enrollment", auth.UserId.ToString(), 10, TimeSpan.FromMinutes(15), ct);
        Guid? id = null;
        await db.TransactionAsync(async () =>
        {
            await db.LockAsync("identity:" + auth.UserId, ct);
            await FreshAuthAsync(auth, true, ct);
            var pending = await db.Set<FactorEntity>().Where(f => f.UserId == auth.UserId && f.Type == "totp" && !f.Confirmed).OrderByDescending(f => f.CreatedAt).FirstOrDefaultAsync(ct);
            if (pending?.ProtectedSecret == null || pending.CreatedAt.AddMinutes(15) <= Now) return;
            if (!IdentityCrypto.VerifyTotp(protector.Unprotect(pending.ProtectedSecret), body.Code ?? "", Now, null, out var step))
            { await FailedFactorAsync(auth.UserId, ct); return; }
            pending.Confirmed = true; pending.LastTotpStep = step; pending.LastUsedAt = Now;
            pending.Label = string.IsNullOrWhiteSpace(body.Label) ? "Authenticator app" : Bounded(body.Label, 80, "factor label");
            await audit.AppendAsync(auth.UserId, "mfa.add", "user", auth.UserId, ct: ct);
            if (auth.User.Status == "active") await notifications.SendAsync(auth.UserId, "security.recovery", "security", "An authenticator was added", "Review your security settings if this was not you.", email: true, ct: ct);
            id = pending.Id;
        }, ct);
        return id.HasValue ? new { factorId = id.Value } : throw Error(400, "VALIDATION_FAILED", "The authenticator code is invalid or the enrollment expired.");
    }

    private async Task<ChallengeEntity> StoreWebAuthnAsync(AuthSession auth, string kind, string action, string payload, CancellationToken ct)
    {
        var old = await db.Set<ChallengeEntity>().Where(x => x.UserId == auth.UserId && x.SessionId == auth.SessionId && x.Kind == kind && x.Action == action && x.UsedAt == null).ToListAsync(ct);
        foreach (var item in old) item.UsedAt = Now;
        var row = new ChallengeEntity { UserId = auth.UserId, SessionId = auth.SessionId, Kind = kind, Action = action,
            Payload = payload, TokenHash = IdentityCrypto.TokenHash(IdentityCrypto.NewToken()), ExpiresAt = Now.AddMinutes(5), CreatedAt = Now };
        db.Set<ChallengeEntity>().Add(row); return row;
    }

    public Task<object> WebAuthnRegisterOptionsAsync(AuthSession auth, CancellationToken ct) => db.TransactionAsync<object>(async () =>
    {
        await FreshAuthAsync(auth, true, ct);
        RequireKeys(auth);
        var ids = await db.Set<FactorEntity>().Where(f => f.UserId == auth.UserId && f.Type == "webauthn" && f.Confirmed && f.CredentialId != null).Select(f => f.CredentialId!).ToListAsync(ct);
        var creation = CurrentFido().RequestNewCredential(new RequestNewCredentialParams
        {
            User = new Fido2User { Id = Encoding.UTF8.GetBytes(Wire.Id(auth.UserId)), Name = auth.User.Email, DisplayName = auth.User.DisplayName },
            ExcludeCredentials = ids.Select(id => new PublicKeyCredentialDescriptor(IdentityCrypto.FromBase64Url(id))).ToList(),
            AuthenticatorSelection = new AuthenticatorSelection { ResidentKey = ResidentKeyRequirement.Preferred, UserVerification = UserVerificationRequirement.Required },
            AttestationPreference = AttestationConveyancePreference.None,
            PubKeyCredParams = [new PubKeyCredParam(COSE.Algorithm.ES256), new PubKeyCredParam(COSE.Algorithm.RS256)]
        });
        await StoreWebAuthnAsync(auth, "webauthn-register", "register", creation.ToJson(), ct);
        return new { options = JsonSerializer.Deserialize<JsonElement>(creation.ToJson()) };
    }, ct);

    public async Task<object> WebAuthnRegisterAsync(AuthSession auth, WebAuthnRegisterRequest body, CancellationToken ct)
    {
        RequireKeys(auth);
        await ThrottleAsync("webauthn-register", auth.UserId.ToString(), 10, TimeSpan.FromMinutes(15), ct);
        Guid? id = null;
        await db.TransactionAsync(async () =>
        {
            await db.LockAsync("identity:" + auth.UserId, ct);
            await FreshAuthAsync(auth, true, ct);
            var challenge = await WebAuthnChallengeAsync(auth.UserId, auth.SessionId, "webauthn-register", "register", ct);
            if (challenge == null) return;
            challenge.UsedAt = Now;
            try
            {
                if (body.Attestation.ValueKind != JsonValueKind.Object) throw new JsonException();
                var response = body.Attestation.Deserialize<AuthenticatorAttestationRawResponse>(Json) ?? throw new JsonException();
                if (response.RawId is not { Length: > 0 } || response.Response == null) throw new JsonException();
                var credential = await CurrentFido().MakeNewCredentialAsync(new MakeNewCredentialParams
                {
                    AttestationResponse = response,
                    OriginalOptions = CredentialCreateOptions.FromJson(challenge.Payload),
                    IsCredentialIdUniqueToUserCallback = async (args, token) =>
                    {
                        var identifier = IdentityCrypto.Base64Url(args.CredentialId);
                        return !await db.Set<FactorEntity>().AnyAsync(f => f.CredentialId == identifier, token);
                    }
                }, ct);
                var factor = new FactorEntity { UserId = auth.UserId, Type = "webauthn",
                    Label = string.IsNullOrWhiteSpace(body.Name) ? "Security key" : Bounded(body.Name, 80, "factor label"),
                    CredentialId = IdentityCrypto.Base64Url(credential.Id), PublicKey = Convert.ToBase64String(credential.PublicKey),
                    SignCount = credential.SignCount, IsBackupEligible = credential.IsBackupEligible, IsBackedUp = credential.IsBackedUp,
                    Confirmed = true, CreatedAt = Now };
                db.Set<FactorEntity>().Add(factor); id = factor.Id;
                await audit.AppendAsync(auth.UserId, "mfa.add", "user", auth.UserId, ct: ct);
                if (auth.User.Status == "active") await notifications.SendAsync(auth.UserId, "security.recovery", "security", "A security key was added", "Review your security settings if this was not you.", email: true, ct: ct);
            }
            catch (Exception ex) when (IsCredentialFailure(ex)) { await FailedFactorAsync(auth.UserId, ct); }
        }, ct);
        return id.HasValue ? new { factorId = id.Value } : throw Error(401, "MFA_INVALID", "The security-key registration could not be verified.");
    }
    private static bool IsCredentialFailure(Exception ex) => ex is JsonException or FormatException or ArgumentException or CryptographicException || ex.GetType().Namespace?.StartsWith("Fido2NetLib", StringComparison.Ordinal) == true;
    private async Task<ChallengeEntity?> WebAuthnChallengeAsync(Guid userId, Guid? sessionId, string kind, string action, CancellationToken ct) =>
        await db.Set<ChallengeEntity>().Where(x => x.UserId == userId && x.SessionId == sessionId && x.Kind == kind && x.Action == action && x.UsedAt == null && x.ExpiresAt > Now)
            .OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct);

    private async Task<string> AssertionOptionsAsync(Guid userId, CancellationToken ct)
    {
        var ids = await db.Set<FactorEntity>().Where(f => f.UserId == userId && f.Type == "webauthn" && f.Confirmed && f.CredentialId != null).Select(f => f.CredentialId!).ToListAsync(ct);
        Guard.Against(ids.Count == 0, "No security key is registered.", "MFA_INVALID", 401);
        var assertion = CurrentFido().GetAssertionOptions(new GetAssertionOptionsParams
        {
            AllowedCredentials = ids.Select(id => new PublicKeyCredentialDescriptor(IdentityCrypto.FromBase64Url(id))).ToList(),
            UserVerification = UserVerificationRequirement.Required
        });
        return assertion.ToJson();
    }

    public Task<object> WebAuthnLoginOptionsAsync(WebAuthnOptionsRequest body, CancellationToken ct) => db.TransactionAsync<object>(async () =>
    {
        var (user, login) = await LoginChallengeAsync(body.MfaToken, ct);
        var payload = await AssertionOptionsAsync(user.Id, ct);
        var old = await db.Set<ChallengeEntity>().Where(x => x.UserId == user.Id && x.Kind == "webauthn-login" && x.Action == login.Id.ToString() && x.UsedAt == null).ToListAsync(ct);
        foreach (var row in old) row.UsedAt = Now;
        db.Set<ChallengeEntity>().Add(new ChallengeEntity { UserId = user.Id, Kind = "webauthn-login", Action = login.Id.ToString(),
            TokenHash = IdentityCrypto.TokenHash(IdentityCrypto.NewToken()), Payload = payload, ExpiresAt = login.ExpiresAt, CreatedAt = Now });
        return new { options = JsonSerializer.Deserialize<JsonElement>(payload) };
    }, ct);

    private async Task<bool> VerifyAssertionAsync(Guid userId, ChallengeEntity? challenge, JsonElement responseJson, CancellationToken ct)
    {
        if (challenge == null) return false;
        challenge.UsedAt = Now;
        try
        {
            if (responseJson.ValueKind != JsonValueKind.Object) throw new JsonException();
            var response = responseJson.Deserialize<AuthenticatorAssertionRawResponse>(Json) ?? throw new JsonException();
            if (response.RawId is not { Length: > 0 } || response.Response == null) throw new JsonException();
            var id = IdentityCrypto.Base64Url(response.RawId);
            var credential = await db.Set<FactorEntity>().SingleOrDefaultAsync(f => f.UserId == userId && f.CredentialId == id && f.Confirmed && f.Type == "webauthn", ct);
            if (credential?.PublicKey == null) return false;
            var result = await CurrentFido().MakeAssertionAsync(new MakeAssertionParams
            {
                AssertionResponse = response, OriginalOptions = AssertionOptions.FromJson(challenge.Payload),
                StoredPublicKey = Convert.FromBase64String(credential.PublicKey), StoredSignatureCounter = credential.SignCount,
                IsUserHandleOwnerOfCredentialIdCallback = (args, _) => Task.FromResult(
                    CryptographicOperations.FixedTimeEquals(args.UserHandle, Encoding.UTF8.GetBytes(Wire.Id(userId))) &&
                    CryptographicOperations.FixedTimeEquals(args.CredentialId, IdentityCrypto.FromBase64Url(credential.CredentialId!)))
            }, ct);
            credential.SignCount = result.SignCount; credential.LastUsedAt = Now;
            return true;
        }
        catch (Exception ex) when (IsCredentialFailure(ex)) { return false; }
    }

    public async Task<SessionIssue> WebAuthnLoginAsync(WebAuthnLoginRequest body, RequestDevice device, CancellationToken ct)
    {
        await ThrottleAsync("mfa-ip", device.IpAddress, 30, TimeSpan.FromMinutes(15), ct);
        SessionIssue? issue = null;
        await db.TransactionAsync(async () =>
        {
            await db.LockAsync("mfa-login:" + IdentityCrypto.TokenHash(body.MfaToken), ct);
            var (u, login) = await LoginChallengeAsync(body.MfaToken, ct);
            await db.LockAsync("identity:" + u.Id, ct);
            login.Attempts++;
            var challenge = await WebAuthnChallengeAsync(u.Id, null, "webauthn-login", login.Id.ToString(), ct);
            if (!await VerifyAssertionAsync(u.Id, challenge, body.Assertion, ct)) { await FailedFactorAsync(u.Id, ct); return; }
            login.UsedAt = Now;
            await audit.AppendAsync(u.Id, "auth.login", "user", u.Id, ct: ct);
            issue = await IssueSessionAsync(u, device, login.Payload == "true", true, false, ct);
        }, ct);
        return issue ?? throw Error(401, "MFA_INVALID", "The security-key assertion could not be verified.");
    }

    public Task<object> StepUpOptionsAsync(AuthSession auth, ActionRequest body, CancellationToken ct) => db.TransactionAsync<object>(async () =>
    {
        await FreshAuthAsync(auth, true, ct);
        Guard.Against(!Actions.Contains(body.Action), "Unknown step-up action.");
        var payload = await AssertionOptionsAsync(auth.UserId, ct);
        await StoreWebAuthnAsync(auth, "webauthn-stepup", body.Action, payload, ct);
        return new { options = JsonSerializer.Deserialize<JsonElement>(payload) };
    }, ct);

    public async Task<object> StepUpAsync(AuthSession auth, StepUpRequest body, CancellationToken ct)
    {
        Guard.Against(!Actions.Contains(body.Action) || body.Method is not ("totp" or "webauthn"), "Unknown step-up action or method.");
        await ThrottleAsync("stepup", auth.UserId.ToString(), 15, TimeSpan.FromMinutes(15), ct);
        object? result = null;
        await db.TransactionAsync(async () =>
        {
            await db.LockAsync("identity:" + auth.UserId, ct);
            await FreshAuthAsync(auth, false, ct);
            var accepted = body.Method == "totp" ? await SecondFactorAsync(auth.UserId, "totp", body.Code, ct) :
                body.Assertion.HasValue && await VerifyAssertionAsync(auth.UserId,
                    await WebAuthnChallengeAsync(auth.UserId, auth.SessionId, "webauthn-stepup", body.Action, ct), body.Assertion.Value, ct);
            if (!accepted) { await FailedFactorAsync(auth.UserId, ct); return; }
            var token = IdentityCrypto.NewToken(); var expiry = Now.AddMinutes(5);
            db.Set<ChallengeEntity>().Add(new ChallengeEntity { UserId = auth.UserId, SessionId = auth.SessionId, Kind = "step-up",
                TokenHash = IdentityCrypto.TokenHash(token), Action = body.Action, ExpiresAt = expiry, CreatedAt = Now });
            await audit.AppendAsync(auth.UserId, "auth.step_up", "user", auth.UserId, ct: ct);
            result = new { stepUpToken = token, expiresAt = Wire.Date(expiry) };
        }, ct);
        return result ?? throw Error(401, "MFA_INVALID", "That second factor did not work.");
    }

    public async Task<object> RecoveryCodesAsync(HttpContext context, AuthSession auth, CancellationToken ct)
    {
        RequireKeys(auth);
        if (auth.User.Status == "active") await StepUpAsync(context, auth, "mfa.regenerate", ct);
        Guard.Against(!await db.Set<FactorEntity>().AnyAsync(f => f.UserId == auth.UserId && f.Confirmed, ct), "Add a second factor first.", "LAST_FACTOR", 409);
        var codes = IdentityCrypto.NewRecoveryCodes();
        var hashes = new List<string>();
        foreach (var code in codes) hashes.Add(await crypto.HashAsync(IdentityCrypto.NormalizeCode(code)));
        await db.TransactionAsync(async () =>
        {
            await db.LockAsync("identity:" + auth.UserId, ct);
            await FreshAuthAsync(auth, true, ct);
            var old = await db.Set<RecoveryCodeEntity>().Where(c => c.UserId == auth.UserId).ToListAsync(ct);
            db.Set<RecoveryCodeEntity>().RemoveRange(old);
            foreach (var hash in hashes) db.Set<RecoveryCodeEntity>().Add(new RecoveryCodeEntity { UserId = auth.UserId, Hash = hash, CreatedAt = Now });
            if (auth.User.Status == "active") await notifications.SendAsync(auth.UserId, "security.recovery", "security", "New recovery codes were generated", "The previous recovery codes no longer work.", email: true, ct: ct);
            await audit.AppendAsync(auth.UserId, "mfa.recovery_codes", "user", auth.UserId, ct: ct);
        }, ct);
        return new { codes };
    }

    public async Task ConfirmRecoveryCodeAsync(AuthSession auth, CodeRequest body, CancellationToken ct)
    {
        RequireKeys(auth);
        await ThrottleAsync("recovery-confirm", auth.UserId.ToString(), 10, TimeSpan.FromMinutes(15), ct);
        await db.TransactionAsync(async () =>
        {
            await db.LockAsync("identity:" + auth.UserId, ct);
            await FreshAuthAsync(auth, true, ct);
            var codes = await db.Set<RecoveryCodeEntity>().Where(x => x.UserId == auth.UserId && x.UsedAt == null).ToListAsync(ct);
            bool valid = false;
            foreach (var code in codes) if (await crypto.VerifyAsync(IdentityCrypto.NormalizeCode(body.Code ?? ""), code.Hash)) { valid = true; break; }
            Guard.Against(!valid, "That is not one of your recovery codes.");
            Guard.Against(!await db.Set<FactorEntity>().AnyAsync(x => x.UserId == auth.UserId && x.Confirmed, ct), "Add a second factor first.", "LAST_FACTOR", 409);
            if (auth.User.Status == "pendingMfa") { auth.User.Status = "active"; auth.Session.MfaSatisfied = true; }
        }, ct);
    }

    public async Task<object> FactorsAsync(AuthSession auth, CancellationToken ct) =>
        (await db.Set<FactorEntity>().Where(f => f.UserId == auth.UserId && f.Confirmed).ToListAsync(ct)).Select(FactorDto).ToArray();

    public Task RemoveFactorAsync(AuthSession auth, Guid id, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await db.LockAsync("identity:" + auth.UserId, ct);
            await FreshAuthAsync(auth, false, ct);
        var factors = await db.Set<FactorEntity>().Where(f => f.UserId == auth.UserId && f.Confirmed).ToListAsync(ct);
        var factor = factors.SingleOrDefault(f => f.Id == id) ?? throw Error(404, "NOT_FOUND", "No such factor.");
        Guard.Against(factors.Count <= 1, "At least one second factor is required.", "LAST_FACTOR", 409);
        db.Set<FactorEntity>().Remove(factor);
        await audit.AppendAsync(auth.UserId, "mfa.remove", "user", auth.UserId, ct: ct);
        await notifications.SendAsync(auth.UserId, "security.recovery", "security", "A second factor was removed", "Review your security settings if this was not you.", email: true, ct: ct);
    }, ct);
}
