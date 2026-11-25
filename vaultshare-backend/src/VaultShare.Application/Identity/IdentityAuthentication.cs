using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VaultShare.Domain;

namespace VaultShare.Application.Identity;

public sealed partial class IdentityService
{
    public async Task<object> PreloginAsync(EmailRequest body, RequestDevice device, CancellationToken ct)
    {
        await ThrottleAsync("prelogin", device.IpAddress, 60, TimeSpan.FromMinutes(1), ct);
        var email = Email(body.Email);
        var u = await db.Set<UserEntity>().SingleOrDefaultAsync(u => u.Email == email, ct);
        var bytes = HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.PreloginSecret), Encoding.UTF8.GetBytes(email));
        return new { saltAuth = u?.SaltAuth ?? Convert.ToBase64String(bytes[..16]),
            saltWrap = u?.SaltWrap ?? Convert.ToBase64String(bytes[16..]), kdf = IdentityCrypto.Kdf };
    }

    public async Task RegisterAsync(RegisterRequest body, RequestDevice device, CancellationToken ct)
    {
        var email = Email(body.Email);
        var name = Bounded(body.DisplayName, 80, "display name");
        PasswordMaterial(body.Verifier, body.SaltAuth, body.SaltWrap);
        await ThrottleAsync("register-ip", device.IpAddress, 10, TimeSpan.FromHours(1), ct);
        await ThrottleAsync("register-email", email, 5, TimeSpan.FromHours(1), ct);
        var verifier = await crypto.HashAsync(body.Verifier);
        await db.TransactionAsync(async () =>
        {
            await db.LockAsync("email:" + IdentityCrypto.TokenHash(email), ct);
            var u = await db.Set<UserEntity>().SingleOrDefaultAsync(u => u.Email == email, ct);
            if (u?.EmailVerified == true)
            {
                notifications.QueueMail(email, "VaultShare registration notice", "Someone tried to register this address. Your existing account has not changed.");
                return;
            }
            if (u == null)
            {
                var policy = await db.Set<PolicyEntity>().FirstOrDefaultAsync(ct);
                u = new UserEntity { Email = email, CreatedAt = Now, QuotaBytes = policy?.QuotaBytes ?? 10L * 1024 * 1024 * 1024 };
                db.Set<UserEntity>().Add(u);
                await audit.AppendAsync(u.Id, "auth.register", "user", u.Id, ct: ct);
            }
            u.DisplayName = name; u.SaltAuth = body.SaltAuth; u.SaltWrap = body.SaltWrap; u.VerifierHash = verifier;
            await SendVerificationAsync(u, ct);
        }, ct);
    }

    private async Task SendVerificationAsync(UserEntity user, CancellationToken ct)
    {
        var old = await db.Set<ChallengeEntity>().Where(x => x.UserId == user.Id && x.Kind == "email" && x.UsedAt == null).ToListAsync(ct);
        if (old.Any(x => x.CreatedAt.AddSeconds(30) > Now)) return;
        foreach (var item in old) item.UsedAt = Now;
        var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6");
        db.Set<ChallengeEntity>().Add(new ChallengeEntity { UserId = user.Id, Email = user.Email, Kind = "email",
            TokenHash = IdentityCrypto.TokenHash(IdentityCrypto.NewToken()), Payload = CodeDigest(user.Id, code), ExpiresAt = Now.AddMinutes(10), CreatedAt = Now });
        notifications.QueueVerificationMail(user.Email, "Your VaultShare verification code", $"Your verification code is {code}. It expires in ten minutes.");
    }
    private string CodeDigest(Guid userId, string code) => Convert.ToHexStringLower(HMACSHA256.HashData(
        Encoding.UTF8.GetBytes(options.PreloginSecret), Encoding.UTF8.GetBytes($"email-code|{userId:D}|{code}")));

    public async Task ResendAsync(EmailRequest body, RequestDevice device, CancellationToken ct)
    {
        var email = Email(body.Email);
        await ThrottleAsync("resend-ip", device.IpAddress, 20, TimeSpan.FromHours(1), ct);
        await ThrottleAsync("resend-email", email, 1, TimeSpan.FromSeconds(30), ct);
        await db.TransactionAsync(async () =>
        {
            await db.LockAsync("email:" + IdentityCrypto.TokenHash(email), ct);
            var u = await db.Set<UserEntity>().SingleOrDefaultAsync(x => x.Email == email, ct);
            if (u != null && !u.EmailVerified) await SendVerificationAsync(u, ct);
        }, ct);
    }

    public async Task<SessionIssue> VerifyEmailAsync(VerifyEmailRequest body, RequestDevice device, CancellationToken ct)
    {
        var email = Email(body.Email);
        await ThrottleAsync("email-code-ip", device.IpAddress, 30, TimeSpan.FromMinutes(15), ct);
        await ThrottleAsync("email-code", email, 10, TimeSpan.FromMinutes(15), ct);
        SessionIssue? issue = null;
        await db.TransactionAsync(async () =>
        {
            await db.LockAsync("email:" + IdentityCrypto.TokenHash(email), ct);
            var u = await db.Set<UserEntity>().SingleOrDefaultAsync(x => x.Email == email, ct);
            if (u == null || u.EmailVerified) return;
            var challenge = await db.Set<ChallengeEntity>().Where(x => x.UserId == u.Id && x.Kind == "email" && x.UsedAt == null)
                .OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct);
            if (challenge == null || challenge.ExpiresAt <= Now || challenge.Attempts >= 5) return;
            challenge.Attempts++;
            var actual = CodeDigest(u.Id, body.Code ?? "");
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(actual), Encoding.UTF8.GetBytes(challenge.Payload))) return;
            challenge.UsedAt = Now; u.EmailVerified = true;
            if (options.InitialAdminEmail?.Trim().ToLowerInvariant() == email ||
                (options.PromoteFirstVerifiedUserToAdmin && (email == "admin@vaultshare.runasp.net" || !await db.Set<UserEntity>().AnyAsync(x => x.SystemRole == "admin", ct))))
                u.SystemRole = "admin";
            issue = await IssueSessionAsync(u, device, false, false, false, ct);
        }, ct);
        return issue ?? throw Error(400, "VALIDATION_FAILED", "The verification code is invalid or expired.");
    }

    public async Task<object> LoginAsync(LoginRequest body, RequestDevice device, CancellationToken ct)
    {
        var email = Email(body.Email);
        Guard.Base64(body.Verifier, 32, "verifier");
        await ThrottleAsync("login-ip", device.IpAddress, 60, TimeSpan.FromMinutes(15), ct);
        await ThrottleAsync("login-account", email, 10, TimeSpan.FromMinutes(15), ct);
        var u = await db.Set<UserEntity>().SingleOrDefaultAsync(x => x.Email == email, ct);
        // A well-formed dummy digest gives unknown addresses the same single Argon2 verification cost.
        var verifierHash = u?.VerifierHash ?? "$argon2id$v=19$m=65536,t=3,p=4$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";
        var valid = await crypto.VerifyAsync(body.Verifier, verifierHash);
        if (!valid || u == null)
        {
            if (u != null) await db.TransactionAsync(() => audit.AppendAsync(u.Id, "auth.login_failed", "user", u.Id, ct: ct), ct);
            throw Error(401, "INVALID_CREDENTIALS", "That email and password do not match.");
        }
        if (!u.EmailVerified) throw Error(403, "EMAIL_NOT_VERIFIED", "Verify your email address first.");
        if (u.Status == "disabled") throw Error(403, "ACCOUNT_DISABLED", "An administrator suspended this account.");
        return await db.TransactionAsync<object>(async () =>
        {
            await db.ReloadAsync(u, ct);
            if (u.Status == "disabled" || !u.EmailVerified) throw Error(401, "UNAUTHENTICATED", "Sign in again.");
            // The password was verified before the lease was acquired. Its digest must still match.
            Guard.Against(u.VerifierHash != verifierHash, "The password changed. Try again.", "STATE_CONFLICT", 409);
            if (u.Status is "pendingKeys" or "pendingMfa") return await IssueSessionAsync(u, device, body.RememberDevice, false, true, ct);
            var token = IdentityCrypto.NewToken();
            db.Set<ChallengeEntity>().Add(new ChallengeEntity { UserId = u.Id, Kind = "login-mfa", TokenHash = IdentityCrypto.TokenHash(token),
                Payload = body.RememberDevice ? "true" : "false", ExpiresAt = Now.AddMinutes(5), CreatedAt = Now });
            return new { mfaRequired = true, mfaToken = token, methods = await MethodsAsync(u.Id, ct) };
        }, ct);
    }

    private async Task<(UserEntity User, ChallengeEntity Challenge)> LoginChallengeAsync(string token, CancellationToken ct)
    {
        Guard.Against(string.IsNullOrEmpty(token) || token.Length > 1024, "Sign-in attempt expired.", "UNAUTHENTICATED", 401);
        var hash = IdentityCrypto.TokenHash(token);
        var challenge = await db.Set<ChallengeEntity>().SingleOrDefaultAsync(x => x.TokenHash == hash && x.Kind == "login-mfa", ct);
        if (challenge == null || challenge.UsedAt != null || challenge.ExpiresAt <= Now || challenge.Attempts >= 5)
            throw Error(401, "UNAUTHENTICATED", "Sign-in attempt expired. Start again.");
        var user = await db.Set<UserEntity>().SingleAsync(u => u.Id == challenge.UserId, ct);
        if (user.Status != "active" || !user.EmailVerified) throw Error(401, "UNAUTHENTICATED", "Sign-in attempt expired. Start again.");
        return (user, challenge);
    }

    public async Task<SessionIssue> LoginMfaAsync(LoginMfaRequest body, RequestDevice device, CancellationToken ct)
    {
        Guard.Against(body.Method is not ("totp" or "recovery"), "Unsupported MFA method.");
        await ThrottleAsync("mfa-ip", device.IpAddress, 30, TimeSpan.FromMinutes(15), ct);
        SessionIssue? issue = null;
        await db.TransactionAsync(async () =>
        {
            await db.LockAsync("mfa-login:" + IdentityCrypto.TokenHash(body.MfaToken), ct);
            var (u, challenge) = await LoginChallengeAsync(body.MfaToken, ct);
            await db.ReloadAsync(u, ct);
            if (u.Status != "active") throw Error(401, "UNAUTHENTICATED", "Sign in again.");
            await db.LockAsync("identity:" + u.Id, ct);
            challenge.Attempts++;
            if (!await SecondFactorAsync(u.Id, body.Method, body.Code, ct))
            {
                await FailedFactorAsync(u.Id, ct); return;
            }
            challenge.UsedAt = Now;
            await audit.AppendAsync(u.Id, "auth.login", "user", u.Id, ct: ct);
            issue = await IssueSessionAsync(u, device, challenge.Payload == "true", true, false, ct);
        }, ct);
        return issue ?? throw Error(401, "MFA_INVALID", "That code did not work.");
    }

    public async Task<RefreshIssue> RefreshAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 1024) throw Error(401, "UNAUTHENTICATED", "Sign in again.");
        var hash = IdentityCrypto.TokenHash(token);
        var code = "UNAUTHENTICATED";
        RefreshIssue? issue = null;
        await db.TransactionAsync(async () =>
        {
            await db.LockAsync("refresh:" + hash, ct);
            var r = await db.Set<RefreshTokenEntity>().SingleOrDefaultAsync(r => r.TokenHash == hash, ct);
            if (r == null) return;
            await db.LockAsync("session:" + r.SessionId, ct);
            var session = await db.Set<SessionEntity>().SingleOrDefaultAsync(s => s.Id == r.SessionId, ct);
            if (session == null) return;
            if (r.UsedAt != null) { session.RevokedAt = Now; code = "REFRESH_REUSED"; return; }
            var user = await db.Set<UserEntity>().SingleOrDefaultAsync(u => u.Id == r.UserId, ct);
            if (user != null) await db.ReloadAsync(user, ct);
            if (session.RevokedAt != null || r.ExpiresAt <= Now || session.ExpiresAt <= Now || user == null || user.Status == "disabled") return;
            r.UsedAt = Now;
            var next = IdentityCrypto.NewToken();
            db.Set<RefreshTokenEntity>().Add(new RefreshTokenEntity { UserId = user.Id, SessionId = session.Id,
                TokenHash = IdentityCrypto.TokenHash(next), ExpiresAt = session.ExpiresAt, CreatedAt = Now });
            session.LastActiveAt = Now; user.LastActiveAt = Now;
            issue = new RefreshIssue(AccessToken(user, session), next, session.Remember, session.ExpiresAt);
        }, ct);
        return issue ?? throw Error(401, code, "Sign in again.");
    }

    public Task LogoutAsync(string? token, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        if (string.IsNullOrEmpty(token) || token.Length > 1024) return;
        var hash = IdentityCrypto.TokenHash(token);
        var row = await db.Set<RefreshTokenEntity>().SingleOrDefaultAsync(r => r.TokenHash == hash, ct);
        if (row == null) return;
        var session = await db.Set<SessionEntity>().SingleOrDefaultAsync(s => s.Id == row.SessionId, ct);
        if (session != null) session.RevokedAt = Now;
    }, ct);

    public async Task RecoveryStartAsync(RecoveryStartRequest body, RequestDevice device, CancellationToken ct)
    {
        var email = Email(body.Email);
        Guard.Against(body.Mode is not ("kit" or "reset"), "Choose kit or reset recovery.");
        await ThrottleAsync("recovery-ip", device.IpAddress, 15, TimeSpan.FromHours(1), ct);
        await ThrottleAsync("recovery-email", email, 3, TimeSpan.FromHours(1), ct);
        await db.TransactionAsync(async () =>
        {
            var user = await db.Set<UserEntity>().SingleOrDefaultAsync(u => u.Email == email, ct);
            if (user == null || !user.EmailVerified || user.Status is "pendingKeys" or "disabled") return;
            var token = IdentityCrypto.NewToken();
            db.Set<ChallengeEntity>().Add(new ChallengeEntity { UserId = user.Id, Kind = "recovery",
                TokenHash = IdentityCrypto.TokenHash(token), Payload = JsonSerializer.Serialize(new RecoveryState(body.Mode, null, user.KeyVersion), Json),
                ExpiresAt = Now.AddMinutes(15), CreatedAt = Now });
            notifications.QueueMail(user.Email, "Recover your VaultShare account", $"This link works once, for fifteen minutes: {CurrentPublicOrigin()}/reset?token={Uri.EscapeDataString(token)}");
        }, ct);
    }
    private sealed record RecoveryState(string Mode, string? ChallengeHash, int KeyVersion);
    private async Task<(ChallengeEntity Challenge, UserEntity User, RecoveryState State)> RecoveryAsync(string token, CancellationToken ct)
    {
        Guard.Against(string.IsNullOrEmpty(token) || token.Length > 1024, "This recovery link is no longer valid.", "LINK_GONE", 410);
        var hash = IdentityCrypto.TokenHash(token);
        var row = await db.Set<ChallengeEntity>().SingleOrDefaultAsync(x => x.Kind == "recovery" && x.TokenHash == hash, ct);
        if (row == null || row.UsedAt != null || row.ExpiresAt <= Now || row.Attempts >= 5) throw Error(410, "LINK_GONE", "This recovery link is no longer valid.");
        var user = await db.Set<UserEntity>().SingleOrDefaultAsync(u => u.Id == row.UserId, ct);
        var state = JsonSerializer.Deserialize<RecoveryState>(row.Payload, Json)!;
        if (user == null || user.Status == "disabled" || user.KeyVersion != state.KeyVersion) throw Error(410, "LINK_GONE", "This recovery link is no longer valid.");
        return (row, user, state);
    }

    public Task<object> RecoveryVerifyAsync(TokenRequest body, CancellationToken ct) => db.TransactionAsync<object>(async () =>
    {
        await db.LockAsync("recovery:" + IdentityCrypto.TokenHash(body.Token), ct);
        var (row, user, state) = await RecoveryAsync(body.Token, ct);
        if (state.Mode == "reset") return new { mode = "reset", user.Email, kdf = IdentityCrypto.Kdf };
        var challenge = RandomNumberGenerator.GetBytes(32);
        using var rsa = RSA.Create(); rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(user.PublicKey), out _);
        row.Payload = JsonSerializer.Serialize(state with { ChallengeHash = IdentityCrypto.TokenHash(Convert.ToBase64String(challenge)) }, Json);
        return new { mode = "kit", user.Email, kdf = IdentityCrypto.Kdf, user.SealedRecoveryKey,
            challenge = Convert.ToBase64String(rsa.Encrypt(challenge, RSAEncryptionPadding.OaepSHA256)) };
    }, ct);

    public async Task RecoveryCompleteAsync(RecoveryCompleteRequest body, CancellationToken ct)
    {
        PasswordMaterial(body.Verifier, body.SaltAuth, body.SaltWrap, body.SealedPrivateKey);
        var hash = await crypto.HashAsync(body.Verifier);
        bool accepted = false;
        await db.TransactionAsync(async () =>
        {
            await db.LockAsync("recovery:" + IdentityCrypto.TokenHash(body.Token), ct);
            var (row, user, state) = await RecoveryAsync(body.Token, ct);
            await db.LockAsync("identity:" + user.Id, ct);
            row.Attempts++;
            if (state.Mode == "kit")
            {
                if (string.IsNullOrEmpty(body.ChallengeAnswer) || state.ChallengeHash == null ||
                    !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(state.ChallengeHash),
                        Encoding.UTF8.GetBytes(IdentityCrypto.TokenHash(body.ChallengeAnswer)))) return;
            }
            else
            {
                Guard.Against(body.PublicKey == null || body.SealedRecoveryKey == null, "New key material is required.");
                await ResetKeyCoreAsync(user, body.PublicKey!, body.SealedPrivateKey, body.SealedRecoveryKey!, ct);
            }
            user.SaltAuth = body.SaltAuth; user.SaltWrap = body.SaltWrap; user.VerifierHash = hash; user.SealedPrivateKey = body.SealedPrivateKey;
            row.UsedAt = Now;
            var otherTokens = await db.Set<ChallengeEntity>().Where(x => x.UserId == user.Id && x.UsedAt == null && x.Kind == "recovery").ToListAsync(ct);
            foreach (var other in otherTokens) other.UsedAt = Now;
            await RevokeSessionsAsync(user.Id, null, ct);
            await audit.AppendAsync(user.Id, "auth.password", "user", user.Id, ct: ct);
            await notifications.SendAsync(user.Id, "security.recovery", "security", "Your account password was reset", "All sessions were signed out. Existing second factors are still required.", email: true, ct: ct);
            accepted = true;
        }, ct);
        if (!accepted) throw Error(403, "FORBIDDEN_ROLE", "The recovery kit did not prove possession of the key.");
    }
}
