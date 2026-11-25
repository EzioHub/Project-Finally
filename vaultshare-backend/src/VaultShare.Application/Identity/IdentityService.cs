using System.IdentityModel.Tokens.Jwt;
using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fido2NetLib;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using VaultShare.Domain;

namespace VaultShare.Application.Identity;

public sealed class IdentitySigningKey : IDisposable
{
    public RSA Rsa { get; }
    public RsaSecurityKey Key { get; }
    public IdentitySigningKey(IOptions<IdentityOptions> options)
    {
        var path = options.Value.SigningKeyPemPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new InvalidOperationException("Identity:SigningKeyPemPath must reference a provisioned private RSA PEM file.");
        Rsa = RSA.Create();
        Rsa.ImportFromPem(File.ReadAllText(path));
        if (Rsa.KeySize < 3072 || Rsa.ExportParameters(true).D is null)
            throw new InvalidOperationException("The authentication signing key must be a private RSA key of at least 3072 bits.");
        Key = new RsaSecurityKey(Rsa) { KeyId = Convert.ToHexStringLower(SHA256.HashData(Rsa.ExportSubjectPublicKeyInfo()))[..16] };
    }
    public void Dispose() => Rsa.Dispose();
}

public sealed partial class IdentityService : IRequestSecurity
{
    private readonly IVaultDb db;
    private readonly IAuditWriter audit;
    private readonly INotifications notifications;
    private readonly IdentityCrypto crypto;
    private readonly IDataProtector protector;
    private readonly IdentitySigningKey signing;
    private readonly IdentityOptions options;
    private readonly TimeProvider clock;
    private readonly IFido2 fido;
    private readonly IHttpContextAccessor? httpAccessor;
    private DateTimeOffset Now => clock.GetUtcNow();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> Actions = new(StringComparer.Ordinal)
    {
        "share.grant", "share.change", "share.revoke", "member.role", "member.revoke", "member.invite",
        "link.create", "link.revoke", "vault.delete", "vault.transfer", "account.delete", "keys.rotate",
        "keys.recovery", "mfa.remove", "mfa.regenerate", "audit.export", "file.move", "file.purge",
        "admin.user", "storage.retention", "mfa.add"
    };

    public IdentityService(IVaultDb db, IAuditWriter audit, INotifications notifications,
        IdentityCrypto crypto, IDataProtectionProvider protection, IdentitySigningKey signing,
        IOptions<IdentityOptions> options, TimeProvider clock, IHttpContextAccessor? httpAccessor = null)
    {
        this.db = db; this.audit = audit; this.notifications = notifications; this.crypto = crypto;
        this.protector = protection.CreateProtector("VaultShare.Identity.Secrets.v1");
        this.signing = signing; this.options = options.Value; this.clock = clock; this.httpAccessor = httpAccessor;
        if (Encoding.UTF8.GetByteCount(this.options.PreloginSecret) < 32)
            throw new InvalidOperationException("Identity:PreloginSecret must contain at least 32 bytes of independent random secret material.");
        fido = new Fido2(new Fido2Configuration
        {
            RPID = this.options.RpId, RPName = "VaultShare",
            Origins = this.options.AllowedOrigins.ToHashSet(StringComparer.Ordinal),
            TimestampDriftTolerance = 0
        });
    }

    public static bool IsSafeHost(HostString host)
    {
        if (!host.HasValue) return false;
        var raw = host.Value;
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 255) return false;
        if (raw.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '/' or '\\' or '@' or '?' or '#'))
            return false;
        return Uri.CheckHostName(host.Host) != UriHostNameType.Unknown;
    }

    public static bool IsOriginAllowed(HttpContext http, IdentityOptions options)
    {
        var origin = http.Request.Headers.Origin.ToString();
        if (options.AllowedOrigins.Contains(origin, StringComparer.Ordinal)) return true;
        if (!options.AllowSameOrigin || origin.Length == 0 || !IsSafeHost(http.Request.Host)) return false;
        var scheme = http.Request.Scheme;
        if (scheme is not ("http" or "https")) return false;
        return string.Equals(origin, $"{scheme}://{http.Request.Host}", StringComparison.OrdinalIgnoreCase);
    }

    public string CreateRegistrationProof(string email)
    {
        var normalized = Email(email);
        var exp = Now.AddMinutes(10).ToUnixTimeMilliseconds();
        var expStr = exp.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var sig = Convert.ToHexStringLower(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(options.PreloginSecret),
            Encoding.UTF8.GetBytes($"reg-inbox|{normalized}|{expStr}")));
        return $"{expStr}.{sig}";
    }

    public bool VerifyRegistrationProof(string email, string? proof)
    {
        if (string.IsNullOrWhiteSpace(proof)) return false;
        string normalized;
        try { normalized = Email(email); }
        catch { return false; }
        var parts = proof.Split('.', 2);
        if (parts.Length != 2 || parts[1].Length != 64) return false;
        if (!long.TryParse(parts[0], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var exp))
            return false;
        if (exp <= Now.ToUnixTimeMilliseconds()) return false;
        byte[] actual;
        try { actual = Convert.FromHexString(parts[1]); }
        catch { return false; }
        var expected = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(options.PreloginSecret),
            Encoding.UTF8.GetBytes($"reg-inbox|{normalized}|{parts[0]}"));
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private IFido2 CurrentFido()
    {
        var http = httpAccessor?.HttpContext;
        if (!options.DynamicRpId || http == null || !IsSafeHost(http.Request.Host)) return fido;
        var origins = options.AllowedOrigins.ToHashSet(StringComparer.Ordinal);
        origins.Add($"{http.Request.Scheme}://{http.Request.Host}");
        return new Fido2(new Fido2Configuration
        {
            RPID = http.Request.Host.Host, RPName = "VaultShare",
            Origins = origins, TimestampDriftTolerance = 0
        });
    }

    private string CurrentPublicOrigin()
    {
        var http = httpAccessor?.HttpContext;
        if (options.AllowSameOrigin && http != null && IsSafeHost(http.Request.Host))
        {
            var candidate = $"{http.Request.Scheme}://{http.Request.Host}";
            var originHeader = http.Request.Headers.Origin.ToString();
            if (originHeader.Length == 0 || string.Equals(originHeader, candidate, StringComparison.OrdinalIgnoreCase))
                return candidate;
        }
        return options.PublicOrigin.TrimEnd('/');
    }

    public async Task<AuthSession> RequireAsync(HttpContext context, bool allowOnboarding = false, CancellationToken ct = default)
    {
        var header = context.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.Ordinal) || header.Length > 8192)
            throw Error(401, "UNAUTHENTICATED", "Sign in to continue.");
        ClaimsPrincipal principal;
        try
        {
            var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
            principal = handler.ValidateToken(header[7..], new TokenValidationParameters
            {
                ValidateIssuer = true, ValidIssuer = options.Issuer, ValidateAudience = true, ValidAudience = options.Audience,
                ValidateIssuerSigningKey = true, IssuerSigningKey = signing.Key, RequireSignedTokens = true,
                ValidateLifetime = true, RequireExpirationTime = true, ClockSkew = TimeSpan.Zero,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                LifetimeValidator = (notBefore, expires, _, _) => expires.HasValue && expires.Value > Now.UtcDateTime &&
                    (!notBefore.HasValue || notBefore.Value <= Now.UtcDateTime)
            }, out _);
        }
        catch (SecurityTokenExpiredException) { throw Error(401, "TOKEN_EXPIRED", "The access token expired."); }
        catch (SecurityTokenInvalidLifetimeException)
        {
            // LifetimeValidator also uses the injected clock, allowing deterministic security tests.
            var handler = new JwtSecurityTokenHandler();
            var token = handler.ReadJwtToken(header[7..]);
            if (token.ValidTo <= Now.UtcDateTime) throw Error(401, "TOKEN_EXPIRED", "The access token expired.");
            throw Error(401, "UNAUTHENTICATED", "Sign in to continue.");
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException)
        { throw Error(401, "UNAUTHENTICATED", "Sign in to continue."); }
        if (!Guid.TryParse(principal.FindFirstValue("sub"), out var userId) || !Guid.TryParse(principal.FindFirstValue("sid"), out var sessionId))
            throw Error(401, "UNAUTHENTICATED", "Sign in to continue.");
        var session = await db.Set<SessionEntity>().SingleOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct);
        var user = await db.Set<UserEntity>().SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (session is null || session.RevokedAt != null || session.ExpiresAt <= Now || user is null || user.Status is not ("active" or "pendingKeys" or "pendingMfa"))
            throw Error(401, "UNAUTHENTICATED", "This session has ended.");
        if (!user.EmailVerified) throw Error(403, "EMAIL_NOT_VERIFIED", "Verify your email address first.");
        if ((user.Status == "active" && !session.MfaSatisfied) || (!allowOnboarding && user.Status != "active"))
            throw Error(403, "FORBIDDEN_ROLE", "Complete account setup and MFA before continuing.");
        return new AuthSession(user, session);
    }

    public async Task StepUpAsync(HttpContext context, AuthSession auth, string action, CancellationToken ct = default)
    {
        var value = context.Request.Headers["X-Step-Up-Token"].ToString();
        var hash = IdentityCrypto.TokenHash(value);
        if (value.Length > 1024 || value.Length < 32 || !await db.Set<ChallengeEntity>().AnyAsync(x => x.Kind == "step-up" &&
                x.TokenHash == hash && x.UserId == auth.UserId && x.SessionId == auth.SessionId &&
                x.Action == action && x.ExpiresAt > Now && x.UsedAt == null, ct))
            throw new ApiException(403, "STEP_UP_REQUIRED", "Confirm this action with your second factor.", action);
    }

    public static string Email(string value)
    {
        Guard.Against(string.IsNullOrWhiteSpace(value) || value.Length > 254, "Enter a valid email address.");
        var email = value.Trim().ToLowerInvariant();
        Guard.Against(!MailAddress.TryCreate(email, out var parsed) || parsed.Address != email || !email.Contains('.'), "Enter a valid email address.");
        return email;
    }
    private static ApiException Error(int status, string code, string detail) => new(status, code, detail);
    private static string Bounded(string? value, int maximum, string field)
    {
        var text = value?.Trim() ?? "";
        Guard.Against(text.Length == 0 || text.Length > maximum, $"Invalid {field}.");
        return text;
    }
    private static void PasswordMaterial(string verifier, string saltAuth, string saltWrap, string? sealedPrivateKey = null)
    {
        Guard.Base64(verifier, 32, "verifier"); Guard.Base64(saltAuth, 16, "saltAuth"); Guard.Base64(saltWrap, 16, "saltWrap");
        Guard.Against(saltAuth == saltWrap, "Independent authentication and wrapping salts are required.");
        if (sealedPrivateKey != null) Sealed(sealedPrivateKey, false);
    }
    private static void Sealed(string value, bool recovery)
    {
        Guard.Against(string.IsNullOrEmpty(value) || value.Length > 32768, "Invalid encrypted key envelope.");
        var bytes = Guard.Base64(value, field: "sealed key");
        Guard.Against(bytes.Length < (recovery ? 46 : 30) || bytes[0] != 1, "Invalid encrypted key envelope.");
    }
    private static string ValidateKeyMaterial(string publicKey, string privateKey, string recoveryKey)
    {
        Sealed(privateKey, false); Sealed(recoveryKey, true);
        Guard.Against(string.IsNullOrEmpty(publicKey) || publicKey.Length > 4096, "Invalid public key.");
        try { return IdentityCrypto.Fingerprint(publicKey); }
        catch (Exception e) when (e is ArgumentException or FormatException or CryptographicException)
        { throw Error(400, "VALIDATION_FAILED", "A valid RSA-4096 SPKI public key is required."); }
    }

    public async Task ThrottleAsync(string kind, string identity, int limit, TimeSpan window, CancellationToken ct)
    {
        var key = IdentityCrypto.TokenHash(kind + "|" + identity);
        var denied = await db.TransactionAsync(async () =>
        {
            await db.LockAsync("rate:" + key, ct);
            var row = await db.Set<RateLimitEntity>().SingleOrDefaultAsync(x => x.Key == key, ct);
            if (row == null)
            {
                row = new RateLimitEntity { Key = key, WindowStart = Now };
                db.Set<RateLimitEntity>().Add(row);
            }
            if (row.BlockedUntil > Now) return true;
            if (row.WindowStart + window <= Now) { row.WindowStart = Now; row.Count = 0; row.BlockedUntil = null; }
            row.Count++;
            if (row.Count > limit) { row.BlockedUntil = row.WindowStart + window; return true; }
            return false;
        }, ct);
        if (denied) throw Error(429, "RATE_LIMITED", "Too many attempts. Try again later.");
    }

    public async Task<object> UserDtoAsync(UserEntity u, CancellationToken ct = default) => new
    {
        u.Id, u.Email, u.DisplayName, u.AvatarUrl, u.Locale, u.Status, u.SystemRole, u.KeyVersion,
        mfaEnabled = await db.Set<FactorEntity>().AnyAsync(f => f.UserId == u.Id && f.Confirmed, ct),
        u.IdleLockMinutes, createdAt = Wire.Date(u.CreatedAt)
    };
    private static object FactorDto(FactorEntity f) => new { f.Id, f.Type, f.Label, createdAt = Wire.Date(f.CreatedAt), lastUsedAt = f.LastUsedAt.HasValue ? Wire.Date(f.LastUsedAt.Value) : null };
    private async Task<string[]> MethodsAsync(Guid userId, CancellationToken ct)
    {
        var methods = await db.Set<FactorEntity>().Where(f => f.UserId == userId && f.Confirmed).Select(f => f.Type).Distinct().ToListAsync(ct);
        if (await db.Set<RecoveryCodeEntity>().AnyAsync(c => c.UserId == userId && c.UsedAt == null, ct)) methods.Add("recovery");
        return methods.ToArray();
    }
    private async Task RevokeSessionsAsync(Guid userId, Guid? except, CancellationToken ct)
    {
        var sessions = await db.Set<SessionEntity>().Where(s => s.UserId == userId && s.RevokedAt == null && s.Id != except).ToListAsync(ct);
        foreach (var session in sessions) session.RevokedAt = Now;
    }
    private async Task FreshAuthAsync(AuthSession auth, bool onboarding, CancellationToken ct)
    {
        await db.ReloadAsync(auth.User, ct);
        await db.ReloadAsync(auth.Session, ct);
        if (auth.User.Status is not ("active" or "pendingKeys" or "pendingMfa") || !auth.User.EmailVerified || auth.Session.RevokedAt != null || auth.Session.ExpiresAt <= Now)
            throw Error(401, "UNAUTHENTICATED", "This session has ended.");
        if ((auth.User.Status == "active" && !auth.Session.MfaSatisfied) || (!onboarding && auth.User.Status != "active"))
            throw Error(403, "FORBIDDEN_ROLE", "Complete account setup and MFA before continuing.");
    }
    private string AccessToken(UserEntity user, SessionEntity session)
    {
        var token = new JwtSecurityToken(options.Issuer, options.Audience,
            [new Claim("sub", Wire.Id(user.Id)), new Claim("sid", Wire.Id(session.Id)), new Claim("jti", IdentityCrypto.NewToken())],
            Now.UtcDateTime, Now.AddMinutes(10).UtcDateTime, new SigningCredentials(signing.Key, SecurityAlgorithms.RsaSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
    private static string MaskIp(string ip)
    {
        if (ip.Contains(':')) return ip.Split(':').FirstOrDefault() + ":…";
        var parts = ip.Split('.'); return parts.Length == 4 ? string.Join('.', parts.Take(3)) + ".x" : "unknown";
    }
    private async Task<SessionIssue> IssueSessionAsync(UserEntity u, RequestDevice device, bool remember, bool mfa, bool loginShape, CancellationToken ct)
    {
        var session = new SessionEntity { UserId = u.Id, UserAgent = device.UserAgent[..Math.Min(device.UserAgent.Length, 512)],
            IpMasked = MaskIp(device.IpAddress), Remember = remember, ExpiresAt = Now.AddDays(14), MfaSatisfied = mfa,
            CreatedAt = Now, LastActiveAt = Now };
        db.Set<SessionEntity>().Add(session);
        var token = IdentityCrypto.NewToken();
        db.Set<RefreshTokenEntity>().Add(new RefreshTokenEntity { UserId = u.Id, SessionId = session.Id,
            TokenHash = IdentityCrypto.TokenHash(token), ExpiresAt = session.ExpiresAt, CreatedAt = Now });
        u.LastActiveAt = Now;
        if (mfa) await notifications.SendAsync(u.Id, "security.new_sign_in", "security", "New sign-in", "A device signed in to your account.", link: "/settings/sessions", email: true, ct: ct);
        var user = await UserDtoAsync(u, ct);
        object body = loginShape ? new { mfaRequired = false, accessToken = AccessToken(u, session), expiresIn = 600, user } : new { accessToken = AccessToken(u, session), expiresIn = 600, user };
        return new SessionIssue(body, token, remember, session.ExpiresAt);
    }
}
