namespace VaultShare.Domain;

/// <summary>Role rules are independent from HTTP, persistence and cryptographic implementation.</summary>
public static class CollaborationPolicy
{
    public static bool CanManage(string? role) => role is "owner" or "manager";
    public static bool CanWrite(string? role) => role is "owner" or "manager" or "editor";
    public static bool IsAssignableRole(string? role) => role is "manager" or "editor" or "viewer";
    public static bool IsShareRole(string? role) => role is "editor" or "viewer";

    public static bool CanChangeRole(string actorRole, string currentRole, string newRole) =>
        CanManage(actorRole) && IsAssignableRole(newRole) && currentRole != "owner" &&
        (actorRole == "owner" || currentRole != "manager" && newRole != "manager");

    public static bool CanRemoveMember(string actorRole, string targetRole) =>
        CanManage(actorRole) && targetRole != "owner" && (actorRole == "owner" || targetRole != "manager");

    public static bool IsLiveShare(DateTimeOffset? expiresAt, DateTimeOffset now) =>
        expiresAt is null || expiresAt > now;

    public static bool IsOpenLink(bool revoked, string? sealedKey, DateTimeOffset expiresAt,
        int maximum, int used, DateTimeOffset now) =>
        !revoked && !string.IsNullOrEmpty(sealedKey) && expiresAt > now &&
        maximum >= 0 && used >= 0 && (maximum == 0 || used < maximum);

    public static bool IsRsaEnvelope(string? encoded)
    {
        if (encoded is null) return false;
        Span<byte> bytes = stackalloc byte[512];
        return Convert.TryFromBase64String(encoded, bytes, out var written) && written == 512;
    }
}
