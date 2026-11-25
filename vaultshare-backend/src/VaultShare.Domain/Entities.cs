namespace VaultShare.Domain;

public abstract class Entity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public byte[] RowVersion { get; set; } = [];
}

public partial class UserEntity : Entity
{
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? AvatarUrl { get; set; }
    public string Locale { get; set; } = "en";
    public string Status { get; set; } = "pendingKeys";
    public bool EmailVerified { get; set; }
    public string SystemRole { get; set; } = "user";
    public DateTimeOffset? LastActiveAt { get; set; }
    public string SaltAuth { get; set; } = "";
    public string SaltWrap { get; set; } = "";
    public string VerifierHash { get; set; } = "";
    public string PublicKey { get; set; } = "";
    public string SealedPrivateKey { get; set; } = "";
    public string SealedRecoveryKey { get; set; } = "";
    public int KeyVersion { get; set; }
    public string Fingerprint { get; set; } = "";
    public DateTimeOffset? KeysCreatedAt { get; set; }
    public int IdleLockMinutes { get; set; } = 15;
    public long QuotaBytes { get; set; } = 10L * 1024 * 1024 * 1024;
    public long UsedBytes { get; set; }
    public long ReservedBytes { get; set; }
}

public partial class VaultEntity : Entity
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public Guid OwnerId { get; set; }
}
public partial class MemberEntity : Entity
{
    public Guid VaultId { get; set; }
    public Guid UserId { get; set; }
    public string Role { get; set; } = "viewer";
    public string Status { get; set; } = "pending";
    public DateTimeOffset JoinedAt { get; set; } = DateTimeOffset.UtcNow;
}
public partial class FileEntity : Entity
{
    public Guid VaultId { get; set; }
    public string EncName { get; set; } = "";
    public string NameIv { get; set; } = "";
    public string MimeType { get; set; } = "application/octet-stream";
    public Guid OwnerId { get; set; }
    public string State { get; set; } = "uploading";
    public DateTimeOffset? DeletedAt { get; set; }
    public Guid? DeletedBy { get; set; }
    public DateTimeOffset? PurgeAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid UpdatedBy { get; set; }
    public int NextVersionNo { get; set; } = 1;
}
public partial class VersionEntity : Entity
{
    public Guid FileId { get; set; }
    public int VersionNo { get; set; }
    public long SizeBytes { get; set; }
    public long CiphertextBytes { get; set; }
    public int ChunkCount { get; set; }
    public string Digest { get; set; } = "";
    public string? EncNote { get; set; }
    public string? NoteIv { get; set; }
    public string StoragePfx { get; set; } = "";
    public bool Committed { get; set; }
    public Guid CreatedBy { get; set; }
    public string? CommitHash { get; set; }
    public int Generation { get; set; }
}
public partial class ChunkEntity : Entity
{
    public Guid VersionId { get; set; }
    public int Index { get; set; }
    public string Iv { get; set; } = "";
    public string Tag { get; set; } = "";
    public string Digest { get; set; } = "";
    public string ObjectKey { get; set; } = "";
    public string ObjectVersionId { get; set; } = "";
    public long SizeBytes { get; set; }
}
public partial class WrappedKeyEntity : Entity
{
    public Guid VersionId { get; set; }
    public Guid UserId { get; set; }
    public int KeyVersion { get; set; }
    public string Wrapped { get; set; } = "";
}
public partial class ShareEntity : Entity
{
    public Guid FileId { get; set; }
    public Guid UserId { get; set; }
    public string Role { get; set; } = "viewer";
    public Guid SharedBy { get; set; }
    public DateTimeOffset SharedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
}
public partial class LinkEntity : Entity
{
    public string TokenHash { get; set; } = "";
    public string ProtectedToken { get; set; } = "";
    public Guid FileId { get; set; }
    public Guid VersionId { get; set; }
    public Guid CreatedBy { get; set; }
    public string? ReWrapped { get; set; }
    public string? PassphraseSalt { get; set; }
    public string EncName { get; set; } = "";
    public string NameIv { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public int MaxDownloads { get; set; }
    public int Downloads { get; set; }
    public bool RequireSignIn { get; set; }
    public bool AllowDownload { get; set; } = true;
    public bool Revoked { get; set; }
}
public partial class InvitationEntity : Entity
{
    public string TokenHash { get; set; } = "";
    public string Email { get; set; } = "";
    public Guid VaultId { get; set; }
    public string Role { get; set; } = "viewer";
    public Guid InvitedBy { get; set; }
    public string Status { get; set; } = "pending";
    public DateTimeOffset ExpiresAt { get; set; }
}
public partial class PendingGrantEntity : Entity
{
    public Guid VaultId { get; set; }
    public Guid UserId { get; set; }
    public Guid? InvitationId { get; set; }
}
public partial class UploadSessionEntity : Entity
{
    public Guid VersionId { get; set; }
    public Guid FileId { get; set; }
    public Guid CreatedBy { get; set; }
    public Guid ChargedOwnerId { get; set; }
    public string Kind { get; set; } = "upload";
    public string State { get; set; } = "pending";
    public string StoragePfx { get; set; } = "";
    public long ReservedBytes { get; set; }
    public int ExpectedGeneration { get; set; }
    public string RecipientSnapshot { get; set; } = "";
    public string? CommitHash { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}
public partial class FavoriteEntity : Entity { public Guid UserId { get; set; } public Guid FileId { get; set; } }
public partial class FileAccessEntity : Entity { public Guid UserId { get; set; } public Guid FileId { get; set; } public string Action { get; set; } = "download"; public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow; }
public partial class NotificationEntity : Entity
{
    public Guid UserId { get; set; }
    public string Key { get; set; } = "";
    public string Category { get; set; } = "security";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string? Link { get; set; }
    public Guid? FileId { get; set; }
    public bool Read { get; set; }
}
public partial class NotificationPrefEntity : Entity { public Guid UserId { get; set; } public string Key { get; set; } = ""; public bool Enabled { get; set; } }
public partial class KeyHistoryEntity : Entity
{
    public Guid UserId { get; set; }
    public int KeyVersion { get; set; }
    public string Fingerprint { get; set; } = "";
    public string Algorithm { get; set; } = "RSA-OAEP-4096-SHA256";
    public DateTimeOffset? RetiredAt { get; set; }
    public string State { get; set; } = "active";
}
public partial class SessionEntity : Entity
{
    public Guid UserId { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public DateTimeOffset LastActiveAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }
    public string UserAgent { get; set; } = "";
    public string IpMasked { get; set; } = "";
    public bool Remember { get; set; }
}
public partial class RefreshTokenEntity : Entity
{
    public Guid UserId { get; set; }
    public Guid SessionId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTimeOffset? UsedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}
public partial class FactorEntity : Entity
{
    public Guid UserId { get; set; }
    public string Type { get; set; } = "totp";
    public string Label { get; set; } = "";
    public string? ProtectedSecret { get; set; }
    public string? CredentialId { get; set; }
    public string? PublicKey { get; set; }
    public uint SignCount { get; set; }
    public bool Confirmed { get; set; }
    public long? LastTotpStep { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
}
public partial class RecoveryCodeEntity : Entity { public Guid UserId { get; set; } public string Hash { get; set; } = ""; public DateTimeOffset? UsedAt { get; set; } }
public partial class ChallengeEntity : Entity
{
    public Guid? UserId { get; set; }
    public Guid? SessionId { get; set; }
    public string Kind { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public string Payload { get; set; } = "";
    public string? Action { get; set; }
    public string? Email { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}
public partial class RateLimitEntity : Entity { public string Key { get; set; } = ""; public int Count { get; set; } public DateTimeOffset WindowStart { get; set; } public DateTimeOffset? BlockedUntil { get; set; } }
public partial class PolicyEntity : Entity { public int RetentionDays { get; set; } = 30; public long QuotaBytes { get; set; } = 10L * 1024 * 1024 * 1024; public int LinkMaxDays { get; set; } = 90; public bool MfaRequired { get; set; } = true; }
public partial class AuditEntryEntity : Entity
{
    public long Seq { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public Guid? ActorId { get; set; }
    public string Action { get; set; } = "";
    public string ResourceType { get; set; } = "";
    public Guid ResourceId { get; set; }
    public Guid? VaultId { get; set; }
    public string PrevHash { get; set; } = "";
    public string Hash { get; set; } = "";
}
public partial class AuditAnchorEntity : Entity { public string Date { get; set; } = ""; public long HeadSeq { get; set; } public string HeadHash { get; set; } = ""; public string Signature { get; set; } = ""; public string PublicKey { get; set; } = ""; }
public partial class WorkItemEntity : Entity
{
    public string Kind { get; set; } = "";
    public string Payload { get; set; } = "";
    public string State { get; set; } = "pending";
    public int Attempts { get; set; }
    public DateTimeOffset AvailableAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LeaseUntil { get; set; }
    public string? LeaseOwner { get; set; }
    public string? LastError { get; set; }
}
