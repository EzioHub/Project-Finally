namespace VaultShare.Application.Files;

public sealed record PersonDto(Guid Id, string DisplayName);
public sealed record WrappedKeyDto(Guid VersionId, Guid UserId, int KeyVersion, string Wrapped,
    string Algorithm = "RSA-OAEP-4096-SHA256");
public sealed record VersionDto(Guid Id, int VersionNo, long SizeBytes, int ChunkCount, string Digest,
    string? EncNote, string? NoteIv, DateTimeOffset CreatedAt, PersonDto CreatedBy, WrappedKeyDto? WrappedKey);
public sealed record FilePersonDto(Guid UserId, string DisplayName);
public sealed record FileDto(Guid Id, Guid VaultId, string VaultName, string EncName, string NameIv,
    string MimeType, long SizeBytes, Guid OwnerId, string OwnerName, string State, bool IsFavorite,
    DateTimeOffset? DeletedAt, PersonDto? DeletedBy, DateTimeOffset? PurgeAt, DateTimeOffset UpdatedAt,
    PersonDto UpdatedBy, VersionDto CurrentVersion, IReadOnlyList<FilePersonDto> People);
public sealed record FileAccessDto(Guid UserId, string DisplayName, string Email, string Role,
    string Source, bool HasKey);
public sealed record RecipientDto(Guid UserId, string PublicKey, int KeyVersion);
public sealed record UploadInitRequest(Guid? FileId, string MimeType, long SizeBytes, int ChunkCount);
public sealed record UploadUrlDto(int Index, string Url);
public sealed record UploadInitResponse(Guid FileId, Guid VersionId, int VersionNo,
    IReadOnlyList<UploadUrlDto> UploadUrls, DateTimeOffset ExpiresAt, IReadOnlyList<RecipientDto> Recipients);
public sealed record ChunkRequest(int Index, string Iv, string Tag, string Digest);
public sealed record WrappedKeyRequest(Guid UserId, int KeyVersion, string Wrapped);
public sealed record VersionWrappedKeyRequest(Guid VersionId, Guid UserId, int KeyVersion, string Wrapped, string VersionDigest);
public sealed record CommitRequest(string EncName, string NameIv, string Digest,
    IReadOnlyList<ChunkRequest> Chunks, IReadOnlyList<WrappedKeyRequest> WrappedKeys,
    string? EncNote = null, string? NoteIv = null);
public sealed record RekeyCommitRequest(string Digest, IReadOnlyList<ChunkRequest> Chunks,
    IReadOnlyList<WrappedKeyRequest> WrappedKeys, string? EncNote = null, string? NoteIv = null,
    string? EncName = null, string? NameIv = null);
public sealed record DownloadChunkDto(int Index, string Iv, string Tag, string Digest, string Url);
public sealed record DownloadResponse(Guid VersionId, string MimeType, long SizeBytes, int ChunkCount,
    WrappedKeyDto WrappedKey, IReadOnlyList<DownloadChunkDto> Chunks);
public sealed record RenameRequest(string EncName, string NameIv, Guid VersionId, string VersionDigest);
public sealed record MoveRequest(Guid TargetVaultId, IReadOnlyList<VersionWrappedKeyRequest> WrappedKeys);
public sealed record BulkRequest(string Action, IReadOnlyList<Guid> FileIds);
public sealed record BulkFailure(Guid Id, string Code);
public sealed record BulkResponse(IReadOnlyList<Guid> Done, IReadOnlyList<BulkFailure> Failed);
public sealed record RecentDto(FileDto File, DateTimeOffset AccessedAt, string Action);
public sealed record RekeyInitRequest(int ChunkCount);
public sealed record RekeyInitResponse(Guid RekeyId, IReadOnlyList<UploadUrlDto> UploadUrls,
    IReadOnlyList<RecipientDto> Recipients, DateTimeOffset ExpiresAt);
public sealed record RenewUrlsRequest(IReadOnlyList<int>? Indexes);
public sealed record RenewUrlsResponse(IReadOnlyList<UploadUrlDto> UploadUrls, DateTimeOffset ExpiresAt);
