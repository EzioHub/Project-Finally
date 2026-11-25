namespace VaultShare.Application.Collaboration;

public sealed record VaultMemberInput(string Email, string Role);
public sealed record CreateVaultInput(string Name, string Description, VaultMemberInput[]? Members);
public sealed record UpdateVaultInput(string? Name, string? Description);
public sealed record TransferVaultInput(Guid NewOwnerId);
public sealed record ChangeRoleInput(string Role);
public sealed record InviteInput(string Email, string Role, string? Message);
public sealed record GrantEnvelopeInput(Guid VersionId, Guid UserId, int KeyVersion, string Wrapped, string VersionDigest);
public sealed record CompleteGrantInput(GrantEnvelopeInput[] WrappedKeys);
public sealed record ShareEnvelopeInput(Guid VersionId, int KeyVersion, string Wrapped, string VersionDigest);
public sealed record CreateShareInput(Guid UserId, string Role, DateTimeOffset? ExpiresAt, ShareEnvelopeInput[] WrappedKeys);
public sealed record CreateLinkInput(Guid VersionId, string ReWrapped, string? PassphraseSalt,
    string EncName, string NameIv, DateTimeOffset ExpiresAt, int MaxDownloads,
    bool RequireSignIn, bool AllowDownload, string VersionDigest);

public sealed record PersonView(Guid Id, string DisplayName);
public sealed record VaultView(Guid Id, string Name, string Description, Guid OwnerId, string Role,
    string MyStatus, int FileCount, int MemberCount, long SizeBytes, DateTimeOffset CreatedAt);
public sealed record MemberView(Guid UserId, string Email, string DisplayName, string Role,
    string Status, DateTimeOffset JoinedAt, string PublicKey, int KeyVersion, string Fingerprint);
public sealed record InvitationView(Guid Id, string Email, string Role, Guid VaultId,
    string VaultName, string Status, PersonView InvitedBy, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);
public sealed record InvitationPreviewView(string Email, string Role, string VaultName,
    string InviterName, string InviterEmail, DateTimeOffset ExpiresAt, int FileCount, int MemberCount);
public sealed record RecipientView(Guid UserId, string Email, string DisplayName, string PublicKey,
    int KeyVersion, string Fingerprint);
public sealed record EnvelopeView(Guid VersionId, Guid UserId, int KeyVersion, string Wrapped,
    string Algorithm = "RSA-OAEP-4096-SHA256");
public sealed record GrantVersionView(Guid FileId, Guid VersionId, EnvelopeView WrappedKey, string Digest);
public sealed record PendingGrantView(Guid InvitationId, Guid VaultId, string VaultName,
    string Role, RecipientView Recipient, IReadOnlyList<GrantVersionView> Versions);
public sealed record AffectedVersionView(Guid FileId, Guid VersionId);
public sealed record AffectedVersionsView(IReadOnlyList<AffectedVersionView> AffectedVersions);
public sealed record ShareView(Guid UserId, string Role, DateTimeOffset SharedAt, DateTimeOffset? ExpiresAt);
public sealed record FileShareView(Guid UserId, string Role, DateTimeOffset SharedAt,
    DateTimeOffset? ExpiresAt, string Email, string DisplayName, PersonView SharedBy,
    string PublicKey, int KeyVersion, string Fingerprint);
public sealed record LinkView(Guid Id, string Token, Guid FileId, Guid VersionId, DateTimeOffset ExpiresAt,
    int MaxDownloads, int Downloads, bool HasPassphrase, bool RequireSignIn, bool AllowDownload,
    bool Revoked, DateTimeOffset CreatedAt);
public sealed record PublicLinkView(Guid FileId, Guid VersionId, string MimeType, long SizeBytes,
    int ChunkCount, string EncName, string NameIv, string ReWrapped, string? PassphraseSalt,
    DateTimeOffset ExpiresAt, int? DownloadsLeft, bool AllowDownload);
public sealed record PublicChunkView(int Index, string Iv, string Tag, string Digest, string Url);
public sealed record PublicDownloadView(IReadOnlyList<PublicChunkView> Chunks);
