using Microsoft.EntityFrameworkCore;
using VaultShare.Domain;

namespace VaultShare.Application.Identity;

public sealed partial class IdentityService
{
    public Task KeySetupAsync(AuthSession auth, KeySetupRequest body, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await db.LockAsync("identity:" + auth.UserId, ct);
        await FreshAuthAsync(auth, true, ct);
        Guard.Against(auth.User.Status != "pendingKeys" || auth.User.KeyVersion != 0, "This account already has keys.", "STATE_CONFLICT", 409);
        Guard.Against(body.KeyVersion != 1, "The initial key version must be one.");
        var fingerprint = ValidateKeyMaterial(body.PublicKey, body.SealedPrivateKey, body.SealedRecoveryKey);
        SetKeys(auth.User, body.PublicKey, body.SealedPrivateKey, body.SealedRecoveryKey, fingerprint, 1);
        auth.User.Status = "pendingMfa";
        AddKeyHistory(auth.User);
        await audit.AppendAsync(auth.UserId, "keys.setup", "user", auth.UserId, ct: ct);
    }, ct);

    private void SetKeys(UserEntity user, string publicKey, string privateKey, string recoveryKey, string fingerprint, int version)
    {
        user.PublicKey = publicKey; user.SealedPrivateKey = privateKey; user.SealedRecoveryKey = recoveryKey;
        user.Fingerprint = fingerprint; user.KeyVersion = version; user.KeysCreatedAt = Now;
    }
    private void AddKeyHistory(UserEntity user) => db.Set<KeyHistoryEntity>().Add(new KeyHistoryEntity
    { UserId = user.Id, KeyVersion = user.KeyVersion, Fingerprint = user.Fingerprint, State = "active", CreatedAt = Now });

    public object MyKeys(AuthSession auth)
    {
        var u = auth.User;
        Guard.Against(u.KeyVersion == 0 || u.PublicKey.Length == 0, "Finish the key ceremony.", "NOT_FOUND", 404);
        return new { u.PublicKey, u.SealedPrivateKey, u.KeyVersion, u.Fingerprint, createdAt = Wire.Date(u.KeysCreatedAt ?? u.CreatedAt) };
    }

    public Task<object> UpdateProfileAsync(AuthSession auth, ProfileRequest body, CancellationToken ct) => db.TransactionAsync<object>(async () =>
    {
        await FreshAuthAsync(auth, false, ct);
        if (body.DisplayName != null) auth.User.DisplayName = Bounded(body.DisplayName, 80, "display name");
        if (body.Locale != null)
        {
            Guard.Against(body.Locale is not ("en" or "ar"), "Locale must be en or ar.");
            auth.User.Locale = body.Locale;
        }
        await audit.AppendAsync(auth.UserId, "account.profile", "user", auth.UserId, ct: ct);
        return await UserDtoAsync(auth.User, ct);
    }, ct);

    public async Task ChangePasswordAsync(AuthSession auth, ChangePasswordRequest body, CancellationToken ct)
    {
        PasswordMaterial(body.Verifier, body.SaltAuth, body.SaltWrap, body.SealedPrivateKey);
        Guard.Base64(body.CurrentVerifier, 32, "currentVerifier");
        await ThrottleAsync("password", auth.UserId.ToString(), 10, TimeSpan.FromMinutes(15), ct);
        if (!await crypto.VerifyAsync(body.CurrentVerifier, auth.User.VerifierHash)) throw Error(401, "INVALID_CREDENTIALS", "The current password is incorrect.");
        var oldVerifier = auth.User.VerifierHash;
        var hash = await crypto.HashAsync(body.Verifier);
        await db.TransactionAsync(async () =>
        {
            await db.LockAsync("identity:" + auth.UserId, ct);
            await FreshAuthAsync(auth, false, ct);
            Guard.Against(oldVerifier != auth.User.VerifierHash, "The password changed. Retry with the current password.", "STATE_CONFLICT", 409);
            auth.User.SaltAuth = body.SaltAuth; auth.User.SaltWrap = body.SaltWrap;
            auth.User.VerifierHash = hash; auth.User.SealedPrivateKey = body.SealedPrivateKey;
            if (body.SignOutOthers) await RevokeSessionsAsync(auth.UserId, auth.SessionId, ct);
            await audit.AppendAsync(auth.UserId, "auth.password", "user", auth.UserId, ct: ct);
            await notifications.SendAsync(auth.UserId, "security.recovery", "security", "Your password was changed",
                body.SignOutOthers ? "Other sessions were signed out." : "Other sessions remain active.", link: "/settings/sessions", email: true, ct: ct);
        }, ct);
    }

    public Task IdleLockAsync(AuthSession auth, IdleLockRequest body, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, false, ct);
        Guard.Against(body.Minutes is not (5 or 15 or 30 or 60), "Choose 5, 15, 30 or 60 minutes.");
        auth.User.IdleLockMinutes = body.Minutes;
        await audit.AppendAsync(auth.UserId, "account.idle_lock", "user", auth.UserId, ct: ct);
    }, ct);

    public async Task<object> SecurityOverviewAsync(AuthSession auth, CancellationToken ct)
    {
        var recent = await db.Set<AuditEntryEntity>().Where(e => e.ActorId == auth.UserId &&
                (e.Action.StartsWith("auth.") || e.Action.StartsWith("mfa.") || e.Action.StartsWith("keys.") || e.Action.StartsWith("session.")))
            .OrderByDescending(e => e.Seq).Take(6).ToListAsync(ct);
        return new
        {
            factors = await FactorsAsync(auth, ct),
            activeSessions = await db.Set<SessionEntity>().CountAsync(s => s.UserId == auth.UserId && s.RevokedAt == null && s.ExpiresAt > Now, ct),
            auth.User.IdleLockMinutes,
            recoveryCodesLeft = await db.Set<RecoveryCodeEntity>().CountAsync(c => c.UserId == auth.UserId && c.UsedAt == null, ct),
            auth.User.KeyVersion,
            recentEvents = recent.Select(e => new { e.Seq, timestamp = Wire.Date(e.Timestamp), e.ActorId, actorName = auth.User.DisplayName, e.Action, e.ResourceType, e.ResourceId, e.PrevHash, e.Hash })
        };
    }

    public async Task<object> SessionsAsync(AuthSession auth, CancellationToken ct)
    {
        var sessions = await db.Set<SessionEntity>().Where(s => s.UserId == auth.UserId && s.RevokedAt == null && s.ExpiresAt > Now).ToListAsync(ct);
        var firstSeen = await db.Set<SessionEntity>().Where(s => s.UserId == auth.UserId).GroupBy(s => s.UserAgent)
            .Select(g => new { Agent = g.Key, First = g.Min(s => s.CreatedAt) }).ToDictionaryAsync(x => x.Agent, x => x.First, ct);
        return sessions.OrderByDescending(s => s.Id == auth.SessionId).ThenByDescending(s => s.LastActiveAt).Select(s =>
        {
            var (browser, os) = DescribeAgent(s.UserAgent);
            return new { s.Id, device = $"{os} · {browser}", browser, os, s.IpMasked, location = "Unknown",
                createdAt = Wire.Date(s.CreatedAt), firstSeenAt = Wire.Date(firstSeen[s.UserAgent]), lastActiveAt = Wire.Date(s.LastActiveAt),
                refreshExpiresAt = Wire.Date(s.ExpiresAt), trusted = s.Remember, current = s.Id == auth.SessionId };
        }).ToArray();
    }
    private static (string Browser, string Os) DescribeAgent(string agent)
    {
        var browser = agent.Contains("Edg/") ? "Edge" : agent.Contains("Firefox/") ? "Firefox" : agent.Contains("Chrome/") ? "Chrome" : agent.Contains("Safari/") ? "Safari" : "Browser";
        var os = agent.Contains("Windows") ? "Windows" : agent.Contains("Android") ? "Android" : agent.Contains("iPhone") || agent.Contains("iPad") ? "iOS" : agent.Contains("Macintosh") ? "macOS" : agent.Contains("Linux") ? "Linux" : "Unknown device";
        return (browser, os);
    }
    public Task RevokeSessionAsync(AuthSession auth, Guid id, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, false, ct);
        Guard.Against(id == auth.SessionId, "Use sign out for this session.", "CURRENT_SESSION", 409);
        var session = await db.Set<SessionEntity>().SingleOrDefaultAsync(s => s.Id == id && s.UserId == auth.UserId, ct)
            ?? throw Error(404, "NOT_FOUND", "No such session.");
        session.RevokedAt = Now;
        await audit.AppendAsync(auth.UserId, "session.revoke", "session", id, ct: ct);
    }, ct);

    public Task RevokeOthersAsync(AuthSession auth, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, false, ct);
        var sessions = await db.Set<SessionEntity>().Where(s => s.UserId == auth.UserId && s.Id != auth.SessionId && s.RevokedAt == null).ToListAsync(ct);
        foreach (var session in sessions)
        {
            session.RevokedAt = Now;
            await audit.AppendAsync(auth.UserId, "session.revoke", "session", session.Id, ct: ct);
        }
    }, ct);

    public async Task<object> KeyHistoryAsync(AuthSession auth, CancellationToken ct)
    {
        var history = await db.Set<KeyHistoryEntity>().Where(k => k.UserId == auth.UserId).OrderByDescending(k => k.KeyVersion).ToListAsync(ct);
        var counts = await db.Set<WrappedKeyEntity>().Where(w => w.UserId == auth.UserId).GroupBy(w => w.KeyVersion)
            .Select(g => new { Version = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Version, x => x.Count, ct);
        return history.Select(k => new { k.KeyVersion, k.Fingerprint, k.Algorithm, createdAt = Wire.Date(k.CreatedAt),
            retiredAt = k.RetiredAt.HasValue ? Wire.Date(k.RetiredAt.Value) : null, wrappedCount = counts.GetValueOrDefault(k.KeyVersion), k.State }).ToArray();
    }
    public async Task<object> WrappedKeysAsync(AuthSession auth, CancellationToken ct) =>
        await db.Set<WrappedKeyEntity>().Where(k => k.UserId == auth.UserId)
            .Select(k => new { k.VersionId, k.KeyVersion, k.Wrapped }).ToArrayAsync(ct);

    public Task RotateKeysAsync(AuthSession auth, RotateKeysRequest body, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await db.LockAsync("identity:" + auth.UserId, ct);
        await FreshAuthAsync(auth, false, ct);
        var fingerprint = ValidateKeyMaterial(body.PublicKey, body.SealedPrivateKey, body.SealedRecoveryKey);
        Guard.Against(body.KeyVersion != auth.User.KeyVersion + 1, "The key version changed. Reload and retry.", "STATE_CONFLICT", 409);
        var mine = await db.Set<WrappedKeyEntity>().Where(w => w.UserId == auth.UserId).ToListAsync(ct);
        var given = body.Rewrapped ?? [];
        Guard.Against(given.Length != mine.Count || given.Select(x => x.VersionId).Distinct().Count() != given.Length ||
            mine.Any(w => !given.Any(x => x.VersionId == w.VersionId)), "Every held version must be rewrapped exactly once.", "MISSING_WRAPPED_KEYS", 422);
        foreach (var envelope in given) Guard.Base64(envelope.Wrapped, 512, "wrapped key");
        var replacements = given.ToDictionary(x => x.VersionId, x => x.Wrapped);
        foreach (var key in mine) { key.Wrapped = replacements[key.VersionId]; key.KeyVersion = body.KeyVersion; }
        var old = await db.Set<KeyHistoryEntity>().Where(h => h.UserId == auth.UserId && h.State == "active").ToListAsync(ct);
        foreach (var history in old) { history.State = "retired"; history.RetiredAt = Now; }
        SetKeys(auth.User, body.PublicKey, body.SealedPrivateKey, body.SealedRecoveryKey, fingerprint, body.KeyVersion);
        AddKeyHistory(auth.User);
        await audit.AppendAsync(auth.UserId, "keys.rotate", "user", auth.UserId, ct: ct);
        await notifications.SendAsync(auth.UserId, "security.key_rotated", "security", "Your key pair was rotated", "Every held data key was rewrapped to your new public key.", link: "/settings/keys", ct: ct);
    }, ct);

    public Task RecoveryKitAsync(AuthSession auth, RecoveryKitRequest body, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await FreshAuthAsync(auth, false, ct);
        Sealed(body.SealedRecoveryKey, true);
        auth.User.SealedRecoveryKey = body.SealedRecoveryKey;
        await audit.AppendAsync(auth.UserId, "keys.recovery", "user", auth.UserId, ct: ct);
        await notifications.SendAsync(auth.UserId, "security.recovery", "security", "A new recovery kit was saved", "Only the newly sealed recovery copy is served by VaultShare. Previously saved copies cannot be recalled.", email: true, ct: ct);
    }, ct);

    public Task ResetKeysAsync(AuthSession auth, RotateKeysRequest body, CancellationToken ct) => db.TransactionAsync(async () =>
    {
        await db.LockAsync("identity:" + auth.UserId, ct);
        await FreshAuthAsync(auth, false, ct);
        Guard.Against(body.KeyVersion != auth.User.KeyVersion + 1, "The key version changed. Reload and retry.", "STATE_CONFLICT", 409);
        await ResetKeyCoreAsync(auth.User, body.PublicKey, body.SealedPrivateKey, body.SealedRecoveryKey, ct);
    }, ct);

    private async Task ResetKeyCoreAsync(UserEntity user, string publicKey, string privateKey, string recoveryKey, CancellationToken ct)
    {
        var fingerprint = ValidateKeyMaterial(publicKey, privateKey, recoveryKey);
        db.Set<WrappedKeyEntity>().RemoveRange(await db.Set<WrappedKeyEntity>().Where(w => w.UserId == user.Id).ToListAsync(ct));
        db.Set<ShareEntity>().RemoveRange(await db.Set<ShareEntity>().Where(s => s.UserId == user.Id).ToListAsync(ct));
        var members = await db.Set<MemberEntity>().Where(m => m.UserId == user.Id).ToListAsync(ct);
        var grants = await db.Set<PendingGrantEntity>().Where(g => g.UserId == user.Id).ToListAsync(ct);
        foreach (var member in members)
        {
            member.Status = "pending";
            if (!grants.Any(g => g.VaultId == member.VaultId)) db.Set<PendingGrantEntity>().Add(new PendingGrantEntity { UserId = user.Id, VaultId = member.VaultId, CreatedAt = Now });
        }
        foreach (var history in await db.Set<KeyHistoryEntity>().Where(k => k.UserId == user.Id && k.State == "active").ToListAsync(ct))
        { history.State = "revoked"; history.RetiredAt = Now; }
        SetKeys(user, publicKey, privateKey, recoveryKey, fingerprint, user.KeyVersion + 1);
        AddKeyHistory(user);
        await RevokeSessionsAsync(user.Id, null, ct);
        var challenges = await db.Set<ChallengeEntity>().Where(x => x.UserId == user.Id && x.UsedAt == null && x.Kind != "recovery").ToListAsync(ct);
        foreach (var challenge in challenges) challenge.UsedAt = Now;
        await audit.AppendAsync(user.Id, "keys.rotate", "user", user.Id, ct: ct);
        await notifications.SendAsync(user.Id, "security.recovery", "security", "Your private key was reset", "Historical access requires another authorized key holder to share it again. All sessions were ended; existing MFA is still required.", email: true, ct: ct);
    }
}
