using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VaultShare.Domain;

namespace VaultShare.Application.Files;

public sealed partial class FileService(IVaultDb db, FileReadService reads, IObjectStore objects,
    IAuditWriter audit, INotifications notifications)
{
    private static ApiException Missing(string detail = "File not found.") => new(404, "NOT_FOUND", detail);
    private static ApiException Conflict(string detail) => new(409, "STATE_CONFLICT", detail);
    private static void Demand(bool allowed) { if (!allowed) throw new ApiException(403, "FORBIDDEN_ROLE", "Your role does not allow this operation."); }
    private static void Invalid(bool condition, string detail) => Guard.Against(condition, detail);

    public Task<UploadInitResponse> StartUploadAsync(Guid vaultId, Guid userId, UploadInitRequest request, CancellationToken ct = default) =>
        db.TransactionAsync(async () =>
        {
            Invalid(request.SizeBytes < 0 || request.SizeBytes > FileProtocol.MaximumFileSize ||
                request.ChunkCount != FileProtocol.ChunkCount(request.SizeBytes), "File size and chunk count must match the 5 GiB / 4 MiB protocol.");
            Invalid(string.IsNullOrWhiteSpace(request.MimeType) || request.MimeType.Length > 255 || request.MimeType.Any(char.IsControl), "Invalid MIME type.");
            await db.LockAsync($"vault:{vaultId}", ct);
            var vault = await db.Set<VaultEntity>().SingleOrDefaultAsync(v => v.Id == vaultId, ct) ?? throw Missing("Vault not found.");
            var role = await reads.GetVaultRoleAsync(vaultId, userId, ct);
            FileEntity file;
            if (request.FileId is Guid fileId)
            {
                await db.LockAsync($"file:{fileId}", ct);
                file = await reads.RequireFileAsync(fileId, userId, ct);
                Invalid(file.VaultId != vaultId || file.State != "active", "The file is not active in this vault.");
                Demand(FileReadService.CanWrite(await reads.GetFileRoleAsync(file, userId, ct)));
            }
            else
            {
                if (role is null) throw Missing("Vault not found.");
                Demand(FileReadService.CanWrite(role));
                file = new FileEntity { VaultId = vaultId, OwnerId = userId, UpdatedBy = userId, MimeType = request.MimeType };
                db.Set<FileEntity>().Add(file);
            }
            var recipients = await reads.GetRecipientsAsync(file.Id, vaultId, ct);
            Invalid(recipients.Count == 0, "No active recipient keys are available.");
            var bytes = FileProtocol.CiphertextSize(request.SizeBytes);
            var owner = await QuotaOwnerAsync(vault.OwnerId, ct);
            EnsureCapacity(owner, bytes);
            owner.ReservedBytes += bytes;
            var version = new VersionEntity
            {
                FileId = file.Id, VersionNo = file.NextVersionNo++, SizeBytes = request.SizeBytes,
                CiphertextBytes = bytes, ChunkCount = request.ChunkCount, CreatedBy = userId
            };
            version.StoragePfx = $"files/{file.Id:D}/{version.Id:D}/{Guid.NewGuid():N}";
            db.Set<VersionEntity>().Add(version);
            db.Set<UploadSessionEntity>().Add(new UploadSessionEntity
            {
                Id = version.Id, VersionId = version.Id, FileId = file.Id, CreatedBy = userId,
                ChargedOwnerId = vault.OwnerId, StoragePfx = version.StoragePfx, ReservedBytes = bytes,
                RecipientSnapshot = FileProtocol.RecipientSnapshot(recipients), ExpiresAt = DateTimeOffset.UtcNow.AddHours(24)
            });
            var expiry = DateTimeOffset.UtcNow.AddMinutes(15);
            var urls = await PutUrlsAsync(version.StoragePfx, version.SizeBytes, Enumerable.Range(0, version.ChunkCount), expiry, ct);
            return new UploadInitResponse(file.Id, version.Id, version.VersionNo, urls, expiry, recipients);
        }, ct);

    public async Task<FileDto> CommitUploadAsync(Guid versionId, Guid userId, CommitRequest request, CancellationToken ct = default, Guid? sessionId = null)
    {
        ValidateCommitMetadata(request.EncName, request.NameIv, request.EncNote, request.NoteIv, request.Digest, request.Chunks, request.WrappedKeys);
        var fingerprint = FileProtocol.CommitFingerprint(request);
        var session = await db.Set<UploadSessionEntity>().AsNoTracking().SingleOrDefaultAsync(s => s.Id == versionId && s.Kind == "upload" && s.CreatedBy == userId, ct)
            ?? throw Missing("Upload not found.");
        var version = await db.Set<VersionEntity>().AsNoTracking().SingleOrDefaultAsync(v => v.Id == versionId, ct) ?? throw Missing();
        if (session.State == "committed") return await CommittedResultAsync(session, userId, fingerprint, ct);
        DemandOpen(session);
        var pinned = await InspectChunksAsync(session.StoragePfx, version.SizeBytes, version.ChunkCount, request.Chunks, request.Digest, ct);

        return await db.TransactionAsync(async () =>
        {
            await RequireLiveSessionAsync(userId, sessionId, ct);
            var file = await LockFileAsync(session.FileId, ct);
            session = await db.Set<UploadSessionEntity>().SingleAsync(s => s.Id == versionId, ct);
            await db.ReloadAsync(session, ct);
            if (session.State == "committed") return await CommittedResultAsync(session, userId, fingerprint, ct);
            DemandOpen(session);
            version = await db.Set<VersionEntity>().SingleAsync(v => v.Id == versionId, ct);
            await db.ReloadAsync(version, ct);
            if (file.State is not ("active" or "uploading")) throw Conflict("File state changed during upload.");
            var currentRole = await reads.GetFileRoleAsync(file, userId, ct) ?? throw Missing();
            Demand(FileReadService.CanWrite(currentRole));
            var vault = await db.Set<VaultEntity>().SingleAsync(v => v.Id == file.VaultId, ct);
            if (vault.OwnerId != session.ChargedOwnerId) throw Conflict("Vault ownership changed. Start a new upload.");
            var recipients = await reads.GetRecipientsAsync(file.Id, file.VaultId, ct);
            ValidateRecipients(session, recipients, request.WrappedKeys);
            var owner = await QuotaOwnerAsync(vault.OwnerId, ct);
            if (owner.ReservedBytes < session.ReservedBytes) throw Conflict("Storage reservation no longer exists.");
            owner.ReservedBytes -= session.ReservedBytes;
            owner.UsedBytes += session.ReservedBytes;
            AddChunks(version.Id, pinned, request.Chunks);
            AddKeys(version.Id, request.WrappedKeys);
            QueuePrune(session.StoragePfx, pinned);
            var currentNumber = await db.Set<VersionEntity>().Where(v => v.FileId == file.Id && v.Committed).Select(v => (int?)v.VersionNo).MaxAsync(ct) ?? 0;
            version.Committed = true;
            version.Digest = request.Digest;
            version.EncNote = request.EncNote;
            version.NoteIv = request.NoteIv;
            version.CommitHash = fingerprint;
            version.CreatedAt = DateTimeOffset.UtcNow;
            session.State = "committed";
            session.CommitHash = fingerprint;
            if (version.VersionNo > currentNumber)
            {
                file.EncName = request.EncName;
                file.NameIv = request.NameIv;
            }
            file.State = "active";
            file.UpdatedAt = version.CreatedAt;
            file.UpdatedBy = userId;
            db.Set<FileAccessEntity>().Add(new() { UserId = userId, FileId = file.Id, Action = "upload" });
            await audit.AppendAsync(userId, currentNumber == 0 ? "file.upload" : "file.version", "file", file.Id, file.VaultId, ct);
            if (currentNumber != 0)
                foreach (var r in recipients.Where(r => r.UserId != userId))
                    await notifications.SendAsync(r.UserId, "vault.version", "vault", "A new version of {file} was committed", "", file.Id, $"/files/{file.Id:D}/versions", ct: ct);
            await db.SaveChangesAsync(ct);
            return (await reads.ToFileAsync(file, userId, ct))!;
        }, ct);
    }

    private async Task<FileDto> CommittedResultAsync(UploadSessionEntity session, Guid userId, string fingerprint, CancellationToken ct)
    {
        if (session.CommitHash != fingerprint) throw Conflict("This upload was committed with different metadata.");
        var file = await reads.RequireFileAsync(session.FileId, userId, ct);
        return (await reads.ToFileAsync(file, userId, ct)) ?? throw Missing();
    }

    public Task<RenewUrlsResponse> RenewUploadAsync(Guid sessionId, Guid userId, RenewUrlsRequest request, bool rekey, Guid? versionId = null, CancellationToken ct = default) =>
        db.TransactionAsync(async () =>
        {
            var s = await db.Set<UploadSessionEntity>().SingleOrDefaultAsync(s => s.Id == sessionId && s.CreatedBy == userId && s.Kind == (rekey ? "rekey" : "upload"), ct)
                ?? throw Missing("Upload not found.");
            if (versionId.HasValue && s.VersionId != versionId) throw Missing();
            var file = await LockFileAsync(s.FileId, ct);
            await db.ReloadAsync(s, ct);
            DemandOpen(s);
            var visibleRole = await reads.GetFileRoleAsync(file, userId, ct) ?? throw Missing();
            var role = rekey ? await reads.GetVaultRoleAsync(file.VaultId, userId, ct) : visibleRole;
            Demand(rekey ? FileReadService.CanManage(role) : FileReadService.CanWrite(role));
            var version = await db.Set<VersionEntity>().SingleAsync(v => v.Id == s.VersionId, ct);
            var current = await reads.GetRecipientsAsync(file.Id, file.VaultId, ct);
            if (FileProtocol.RecipientSnapshot(current) != s.RecipientSnapshot || (rekey && version.Generation != s.ExpectedGeneration))
                throw Conflict("Recipients or encryption generation changed. Restart the operation.");
            var indexes = request.Indexes?.ToArray() ?? Enumerable.Range(0, version.ChunkCount).ToArray();
            Invalid(indexes.Length == 0 || indexes.Length > version.ChunkCount || indexes.Distinct().Count() != indexes.Length || indexes.Any(i => i < 0 || i >= version.ChunkCount), "Invalid chunk indexes.");
            var expiry = DateTimeOffset.UtcNow.AddMinutes(15);
            if (expiry > s.ExpiresAt) expiry = s.ExpiresAt;
            return new RenewUrlsResponse(await PutUrlsAsync(s.StoragePfx, version.SizeBytes, indexes, expiry, ct), expiry);
        }, ct);

    public Task AbortAsync(Guid sessionId, Guid userId, bool rekey = false, Guid? versionId = null, CancellationToken ct = default) =>
        db.TransactionAsync(async () =>
        {
            var s = await db.Set<UploadSessionEntity>().SingleOrDefaultAsync(s => s.Id == sessionId && s.CreatedBy == userId && s.Kind == (rekey ? "rekey" : "upload"), ct);
            if (s is null || (versionId.HasValue && s.VersionId != versionId)) return;
            await db.LockAsync($"file:{s.FileId}", ct);
            await db.ReloadAsync(s, ct);
            if (s.State is "aborted" or "committed") return;
            s.State = "aborted";
            QueueAbortedCleanup(s);
            // IDs remain as tombstones until the delayed cleanup; this makes cancellation retry-safe.
        }, ct);

    public Task<RekeyInitResponse> StartRekeyAsync(Guid versionId, Guid userId, RekeyInitRequest request, CancellationToken ct = default) =>
        db.TransactionAsync(async () =>
        {
            var version = await db.Set<VersionEntity>().SingleOrDefaultAsync(v => v.Id == versionId && v.Committed, ct) ?? throw Missing("Version not found.");
            var file = await LockFileAsync(version.FileId, ct);
            await db.ReloadAsync(version, ct);
            if (await reads.GetFileRoleAsync(file, userId, ct) is null) throw Missing();
            var role = await reads.GetVaultRoleAsync(file.VaultId, userId, ct);
            Demand(FileReadService.CanManage(role));
            if (await reads.WrappedKeyAsync(version.Id, userId, ct) is null) throw new ApiException(403, "FORBIDDEN_ROLE", "You hold no key for this version.");
            Invalid(request.ChunkCount != version.ChunkCount, "The chunk count must remain unchanged.");
            var vault = await db.Set<VaultEntity>().SingleAsync(v => v.Id == file.VaultId, ct);
            var owner = await QuotaOwnerAsync(vault.OwnerId, ct);
            var stageLimit = Math.Min(owner.QuotaBytes, 2 * FileProtocol.MaximumFileSize + 2L * FileProtocol.MaximumChunkCount * FileProtocol.TagSize);
            Guard.Against(version.CiphertextBytes > stageLimit - owner.RekeyStagingBytes, "Temporary rekey storage is full.", "QUOTA_EXCEEDED", 413);
            owner.RekeyStagingBytes += version.CiphertextBytes;
            var recipients = await reads.GetRecipientsAsync(file.Id, file.VaultId, ct);
            var s = new UploadSessionEntity
            {
                VersionId = version.Id, FileId = file.Id, CreatedBy = userId, Kind = "rekey", ChargedOwnerId = vault.OwnerId,
                ReservedBytes = version.CiphertextBytes, ExpectedGeneration = version.Generation,
                RecipientSnapshot = FileProtocol.RecipientSnapshot(recipients), ExpiresAt = DateTimeOffset.UtcNow.AddHours(24)
            };
            s.StoragePfx = $"files/{file.Id:D}/{version.Id:D}/{s.Id:N}";
            db.Set<UploadSessionEntity>().Add(s);
            var expiry = DateTimeOffset.UtcNow.AddMinutes(15);
            return new RekeyInitResponse(s.Id, await PutUrlsAsync(s.StoragePfx, version.SizeBytes, Enumerable.Range(0, version.ChunkCount), expiry, ct), recipients, expiry);
        }, ct);

    public async Task CommitRekeyAsync(Guid versionId, Guid rekeyId, Guid userId, RekeyCommitRequest request, CancellationToken ct = default, Guid? sessionId = null)
    {
        ValidateCommitMetadata(request.EncName, request.NameIv, request.EncNote, request.NoteIv, request.Digest, request.Chunks, request.WrappedKeys, false);
        var fingerprint = FileProtocol.RekeyFingerprint(request);
        var s = await db.Set<UploadSessionEntity>().AsNoTracking().SingleOrDefaultAsync(s => s.Id == rekeyId && s.VersionId == versionId && s.CreatedBy == userId && s.Kind == "rekey", ct) ?? throw Missing();
        if (s.State == "committed") { if (s.CommitHash != fingerprint) throw Conflict("Rotation was already committed differently."); return; }
        DemandOpen(s);
        var v = await db.Set<VersionEntity>().AsNoTracking().SingleOrDefaultAsync(v => v.Id == versionId && v.Committed, ct) ?? throw Missing();
        var pinned = await InspectChunksAsync(s.StoragePfx, v.SizeBytes, v.ChunkCount, request.Chunks, request.Digest, ct);
        await db.TransactionAsync(async () =>
        {
            await RequireLiveSessionAsync(userId, sessionId, ct);
            var file = await LockFileAsync(s.FileId, ct);
            s = await db.Set<UploadSessionEntity>().SingleAsync(x => x.Id == rekeyId, ct);
            await db.ReloadAsync(s, ct);
            if (s.State == "committed") { if (s.CommitHash != fingerprint) throw Conflict("Rotation was already committed differently."); return; }
            DemandOpen(s);
            if (file.State is not ("active" or "trashed")) throw Missing();
            if (await reads.GetFileRoleAsync(file, userId, ct) is null) throw Missing();
            Demand(FileReadService.CanManage(await reads.GetVaultRoleAsync(file.VaultId, userId, ct)));
            v = await db.Set<VersionEntity>().SingleAsync(x => x.Id == versionId, ct);
            await db.ReloadAsync(v, ct);
            if (v.Generation != s.ExpectedGeneration) throw Conflict("This version has already been re-encrypted. Restart rotation.");
            var vault = await db.Set<VaultEntity>().SingleAsync(x => x.Id == file.VaultId, ct);
            if (vault.OwnerId != s.ChargedOwnerId) throw Conflict("Ownership changed during rotation.");
            var recipients = await reads.GetRecipientsAsync(file.Id, file.VaultId, ct);
            ValidateRecipients(s, recipients, request.WrappedKeys);
            var currentId = await db.Set<VersionEntity>().Where(x => x.FileId == file.Id && x.Committed).OrderByDescending(x => x.VersionNo).Select(x => x.Id).FirstAsync(ct);
            Invalid(v.EncNote is not null && request.EncNote is null, "The encrypted note must be resealed too.");
            Invalid(currentId == versionId && request.EncName is null, "The current encrypted filename must be resealed too.");
            var oldChunks = await db.Set<ChunkEntity>().Where(x => x.VersionId == versionId).ToListAsync(ct);
            foreach (var c in oldChunks) QueueObjectDelete(c, stagingOwnerId: s.ChargedOwnerId);
            db.Set<ChunkEntity>().RemoveRange(oldChunks);
            db.Set<WrappedKeyEntity>().RemoveRange(await db.Set<WrappedKeyEntity>().Where(x => x.VersionId == versionId).ToListAsync(ct));
            // Flush deletes before inserting replacement rows with the same unique version/index keys.
            await db.SaveChangesAsync(ct);
            AddChunks(versionId, pinned, request.Chunks);
            AddKeys(versionId, request.WrappedKeys);
            QueuePrune(s.StoragePfx, pinned);
            v.Generation++;
            v.StoragePfx = s.StoragePfx;
            v.Digest = request.Digest;
            v.EncNote = request.EncNote;
            v.NoteIv = request.NoteIv;
            if (currentId == versionId) { file.EncName = request.EncName!; file.NameIv = request.NameIv!; }
            file.UpdatedAt = DateTimeOffset.UtcNow;
            file.UpdatedBy = userId;
            foreach (var link in await db.Set<LinkEntity>().Where(x => x.VersionId == versionId && !x.Revoked).ToListAsync(ct))
            { link.Revoked = true; link.ReWrapped = null; }
            s.State = "committed";
            s.CommitHash = fingerprint;
            await audit.AppendAsync(userId, "rekey.version", "version", versionId, file.VaultId, ct);
        }, ct);
    }

    private async Task<FileEntity> LockFileAsync(Guid fileId, CancellationToken ct)
    {
        var vaultId = await db.Set<FileEntity>().AsNoTracking().Where(f => f.Id == fileId).Select(f => (Guid?)f.VaultId).SingleOrDefaultAsync(ct) ?? throw Missing();
        await db.LockAsync($"vault:{vaultId}", ct);
        await db.LockAsync($"file:{fileId}", ct);
        var file = await db.Set<FileEntity>().SingleOrDefaultAsync(f => f.Id == fileId, ct) ?? throw Missing();
        await db.ReloadAsync(file, ct);
        if (file.VaultId != vaultId) throw Conflict("File moved during the operation. Reload and retry.");
        return file;
    }

    private async Task<UserEntity> QuotaOwnerAsync(Guid ownerId, CancellationToken ct)
    {
        await db.LockAsync($"quota:{ownerId}", ct);
        var owner = await db.Set<UserEntity>().SingleOrDefaultAsync(x => x.Id == ownerId, ct) ?? throw Missing("Storage owner no longer exists.");
        await db.ReloadAsync(owner, ct);
        return owner;
    }

    private async Task RequireLiveSessionAsync(Guid userId, Guid? sessionId, CancellationToken ct)
    {
        if (!sessionId.HasValue) return; // Internal jobs/tests do not issue HTTP authorization capabilities.
        var now = DateTimeOffset.UtcNow;
        if (!await db.Set<SessionEntity>().AnyAsync(s => s.Id == sessionId && s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now, ct) ||
            !await db.Set<UserEntity>().AnyAsync(u => u.Id == userId && u.Status == "active", ct))
            throw new ApiException(401, "UNAUTHENTICATED", "Your session ended while storage was being verified.");
    }

    private static void EnsureCapacity(UserEntity owner, long additional) => Guard.Against(additional < 0 ||
        additional > owner.QuotaBytes - owner.UsedBytes - owner.ReservedBytes,
        "The vault owner's storage quota is full.", "QUOTA_EXCEEDED", 413);

    private static void DemandOpen(UploadSessionEntity s)
    {
        if (s.State != "pending" || s.ExpiresAt <= DateTimeOffset.UtcNow)
            throw Conflict("This upload expired or was cancelled. Start a new upload.");
    }

    private async Task<IReadOnlyList<UploadUrlDto>> PutUrlsAsync(string prefix, long plaintextSize, IEnumerable<int> indexes, DateTimeOffset expiry, CancellationToken ct)
    {
        var urls = new List<UploadUrlDto>();
        foreach (var i in indexes) urls.Add(new(i, await objects.PutSizedUrlAsync($"{prefix}/{i}", expiry, FileProtocol.ChunkCiphertextSize(plaintextSize, i), ct)));
        return urls;
    }

    private static void ValidateCommitMetadata(string? name, string? nameIv, string? note, string? noteIv,
        string digest, IReadOnlyList<ChunkRequest>? chunks, IReadOnlyList<WrappedKeyRequest>? keys, bool requireName = true)
    {
        Invalid(requireName && name is null, "The encrypted filename is required.");
        Invalid((name is null) != (nameIv is null) || (name != null && (!FileProtocol.IsCiphertext(name, 16384) || !FileProtocol.IsBase64(nameIv, 12))), "Invalid encrypted filename.");
        Invalid((note is null) != (noteIv is null) || (note != null && (!FileProtocol.IsCiphertext(note, 262144) || !FileProtocol.IsBase64(noteIv, 12))), "Invalid encrypted note.");
        Invalid(!FileProtocol.IsBase64(digest, 32), "Invalid version digest.");
        Invalid(chunks is null || chunks.Count is < 1 or > FileProtocol.MaximumChunkCount, "Invalid chunk metadata.");
        Invalid(keys is null || keys.Count is < 1 or > 10000, "Invalid wrapped keys.");
        foreach (var c in chunks!) Invalid(c is null || !FileProtocol.IsBase64(c.Iv, 12) || !FileProtocol.IsBase64(c.Tag, 16) || !FileProtocol.IsBase64(c.Digest, 32), "Invalid chunk cryptographic metadata.");
        Invalid(keys!.Any(k => k is null || k.UserId == Guid.Empty || k.KeyVersion < 1 || !FileProtocol.IsBase64(k.Wrapped, 512)), "Invalid RSA key envelope.");
        Invalid(keys!.Select(k => k.UserId).Distinct().Count() != keys!.Count, "Duplicate recipient keys.");
    }

    private static void ValidateRecipients(UploadSessionEntity s, IReadOnlyList<RecipientDto> recipients, IReadOnlyList<WrappedKeyRequest> keys)
    {
        if (FileProtocol.RecipientSnapshot(recipients) != s.RecipientSnapshot) throw Conflict("Membership or a recipient public key changed. Restart this upload.");
        if (keys.Count != recipients.Count || recipients.Any(r => !keys.Any(k => k.UserId == r.UserId && k.KeyVersion == r.KeyVersion)))
            throw new ApiException(422, "MISSING_WRAPPED_KEYS", "Supply exactly one current-key envelope for every authorized recipient.");
    }

    private async Task<IReadOnlyList<ObjectInspection>> InspectChunksAsync(string prefix, long size, int count,
        IReadOnlyList<ChunkRequest> chunks, string digest, CancellationToken ct)
    {
        if (chunks.Count != count || !chunks.Select(c => c.Index).Order().SequenceEqual(Enumerable.Range(0, count)))
            throw new ApiException(422, "UPLOAD_INCOMPLETE", "Every chunk index must appear exactly once.");
        if (FileProtocol.VersionDigest(chunks.OrderBy(c => c.Index).Select(c => c.Digest)) != digest)
            throw new ApiException(422, "UPLOAD_INCOMPLETE", "Version digest does not match ordered chunk digests.");
        var sorted = chunks.OrderBy(c => c.Index).ToArray();
        var pinned = new ObjectInspection[count];
        await Parallel.ForEachAsync(Enumerable.Range(0, count), new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (i, token) =>
        {
            var p = await objects.InspectAsync($"{prefix}/{i}", token);
            if (string.IsNullOrWhiteSpace(p.VersionId) || p.VersionId == "null" ||
                p.SizeBytes != FileProtocol.ChunkCiphertextSize(size, i) ||
                !CryptographicOperations.FixedTimeEquals(p.Digest, Convert.FromBase64String(sorted[i].Digest)) ||
                !CryptographicOperations.FixedTimeEquals(p.Tag, Convert.FromBase64String(sorted[i].Tag)))
                throw new ApiException(422, "UPLOAD_INCOMPLETE", $"Chunk {i} does not match its immutable ciphertext metadata.");
            pinned[i] = p;
        });
        return pinned;
    }

    private void AddChunks(Guid versionId, IReadOnlyList<ObjectInspection> pinned, IReadOnlyList<ChunkRequest> chunks)
    {
        foreach (var c in chunks)
        {
            var p = pinned[c.Index];
            db.Set<ChunkEntity>().Add(new() { VersionId = versionId, Index = c.Index, Iv = c.Iv, Tag = c.Tag,
                Digest = c.Digest, ObjectKey = p.Key, ObjectVersionId = p.VersionId, SizeBytes = p.SizeBytes });
        }
    }

    private void AddKeys(Guid versionId, IReadOnlyList<WrappedKeyRequest> keys)
    {
        foreach (var k in keys) db.Set<WrappedKeyEntity>().Add(new() { VersionId = versionId, UserId = k.UserId, KeyVersion = k.KeyVersion, Wrapped = k.Wrapped });
    }

    private void QueueObjectDelete(ChunkEntity chunk, Guid? ownerId = null, Guid? stagingOwnerId = null) =>
        db.Set<WorkItemEntity>().Add(new() { Kind = "delete-object", Payload = JsonSerializer.Serialize(new
        { key = chunk.ObjectKey, versionId = chunk.ObjectVersionId, ownerId, bytes = ownerId.HasValue ? chunk.SizeBytes : 0,
            stagingOwnerId, stagingBytes = stagingOwnerId.HasValue ? chunk.SizeBytes : 0 }) });

    private void QueueAbortedCleanup(UploadSessionEntity s) => db.Set<WorkItemEntity>().Add(new()
    {
        Kind = "delete-prefix", AvailableAt = DateTimeOffset.UtcNow.AddMinutes(16),
        Payload = JsonSerializer.Serialize(new { prefix = s.StoragePfx + "/", sessionId = s.Id,
            reservationOwnerId = s.Kind == "upload" ? (Guid?)s.ChargedOwnerId : null,
            reservationBytes = s.Kind == "upload" ? s.ReservedBytes : 0,
            stagingOwnerId = s.Kind == "rekey" ? (Guid?)s.ChargedOwnerId : null,
            stagingBytes = s.Kind == "rekey" ? s.ReservedBytes : 0 })
    });

    private void QueuePrune(string prefix, IReadOnlyList<ObjectInspection> pinned) => db.Set<WorkItemEntity>().Add(new()
    {
        Kind = "prune-prefix", AvailableAt = DateTimeOffset.UtcNow.AddMinutes(16),
        Payload = JsonSerializer.Serialize(new { prefix = prefix + "/", keep = pinned.Select(p => new StoredObject(p.Key, p.VersionId, p.SizeBytes)).ToArray() })
    });
}
