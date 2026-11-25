# Operations and recovery runbook

This runbook describes the current implementation. Replace every `<PLACEHOLDER>` before using a command. Database backup and restore examples require a separately authorized operator connection; the API runtime login is not the backup administrator. Paths in SQL statements are paths on the SQL Server host. Store operator scripts, evidence and credentials in restricted locations. The commands below have not been executed against a production deployment.

## Inventory and recovery boundaries

Record the application image digest, EF migration version, SQL instance/database, S3 endpoint/bucket, public origins, WebAuthn RP ID, backup time in UTC, and the independently verified audit head for each recovery set. Define the deployment's RPO, RTO and retention policy before scheduling backups; none is measured or guaranteed by this repository.

| Component | Preserve | Recovery consequence if absent |
| --- | --- | --- |
| SQL | Full database, applicable transaction-log chain, runtime login mapping and permissions | Metadata, access decisions, sessions, quota, audit and durable work cannot be reconstructed from ciphertext. |
| Object storage | All retained object versions, version IDs, delete markers, metadata, bucket versioning and access/CORS configuration | A latest-object-only copy cannot satisfy committed downloads or pending exact-generation cleanup. |
| Data protection | Entire `DataProtection:Directory`, its certificate with private key, and `DataProtection:CertificatePassword` | Existing protected TOTP secrets, challenges and protected link tokens may become unreadable. |
| Authentication | `Identity:SigningKeyPemPath`, `Identity:PreloginSecret`, issuer/audience/origin/RP configuration | Restored authentication behavior can change or old credentials/tokens may fail. |
| Audit | `Audit:SigningKeyPath`, all files in `Audit:AnchorDirectory`, independently trusted current and historical public keys | New signatures or independent verification may be unavailable. |
| Other secrets | SQL/storage/SMTP credentials; TLS keys; any provider-side encryption/KMS recovery material | Services or encrypted provider backups may remain inaccessible. |

Back up the data-protection certificate/password and signing private keys through a separately controlled secret-backup process. Do not place those secrets beside an otherwise unprotected SQL/object-store backup. Retain the whole data-protection key ring, including old keys. The application name is `VaultShare`; preserve it across replicas and restores. Replacing the protection certificate does not automatically migrate the existing ring.

Server backups contain browser-sealed private-key blobs and wrapped file keys, not usable user private keys. Server restoration cannot reconstruct a lost browser passphrase/recovery kit or decrypt historical content on behalf of an owner.

## Coordinated backup

The application does not provide a coordinated snapshot endpoint. For a straightforward maintenance-window backup:

1. Drain application traffic and stop every API/worker replica. Prevent other tools from mutating the database or storage. Block new storage PUTs and let existing transfers finish; already-issued PUT URLs have fifteen-minute leases. If relying on expiry instead of blocking PUTs, wait beyond the last issued lease and confirm in-flight requests have drained.
2. Confirm no worker process remains active. An expired SQL lease alone does not establish that its previous external storage/SMTP call has stopped.
3. Back up SQL and the object-store state while deletion workers remain stopped. Take the storage provider's documented, generation-preserving backup or consistent native volume snapshot. Copy the matching protected key material and anchor evidence through their separate backup processes.
4. Record checksums of backup artifacts and the SQL/audit/object inventory identifiers. Restart service only after the backup set is complete and protected.

An online alternative requires a separately designed retention/snapshot procedure that preserves every object generation referenced by every retained SQL restore point. A SQL backup and an independently timed latest-object mirror do not provide that property. Keep automatic provider lifecycle deletion disabled for application-managed generations unless its retention has been proven compatible with database backup retention and cleanup semantics.

Use a unique backup filename; the example does not overwrite an existing backup. `COPY_ONLY` is suitable for an ad hoc full backup without changing the normal differential base. The routine full/log schedule remains an operator responsibility. See Microsoft's [BACKUP syntax](https://learn.microsoft.com/en-us/sql/t-sql/statements/backup-transact-sql?view=sql-server-ver16) and [copy-only behavior](https://learn.microsoft.com/en-us/sql/relational-databases/backup-restore/copy-only-backups-sql-server?view=sql-server-ver16).

```sql
USE [master];
SELECT name, recovery_model_desc
FROM sys.databases WHERE name = N'<DATABASE_NAME>';

BACKUP DATABASE [<DATABASE_NAME>]
TO DISK = N'<NEW_ABSOLUTE_FULL_BACKUP_PATH>'
WITH COPY_ONLY, COMPRESSION, CHECKSUM, STATS = 10;

RESTORE VERIFYONLY
FROM DISK = N'<NEW_ABSOLUTE_FULL_BACKUP_PATH>'
WITH CHECKSUM;
```

For a database already configured for FULL recovery with an established backup chain, a routine log backup template is:

```sql
BACKUP LOG [<DATABASE_NAME>]
TO DISK = N'<NEW_ABSOLUTE_LOG_BACKUP_PATH>'
WITH COMPRESSION, CHECKSUM, STATS = 10;
```

Do not change recovery models merely to run that command. Keep every required log backup and its ordering metadata. Use encrypted, access-controlled backup storage; these templates do not configure SQL backup encryption. If SQL backup encryption or TDE is enabled separately, preserve its certificates/keys independently as well. `RESTORE VERIFYONLY` checks backup readability and consistency of the backup set; it does not replace an actual restore plus database/application checks. [Microsoft verification guidance](https://learn.microsoft.com/en-us/sql/t-sql/statements/restore-statements-verifyonly-transact-sql?view=sql-server-ver16).

## Restore into an isolated deployment

Start with the application release and configuration matching the backup. Keep `Workers__Enabled=false`, disable outbound SMTP delivery to real users, block public traffic and object mutations, and isolate restored storage from production. Do not attach a restored SQL database to the live production bucket: replayed cleanup could delete live generations.

Inspect the backup before choosing new database/file paths:

```sql
RESTORE HEADERONLY FROM DISK = N'<FULL_BACKUP_PATH>';
RESTORE FILELISTONLY FROM DISK = N'<FULL_BACKUP_PATH>';

RESTORE DATABASE [<NEW_ISOLATED_DATABASE_NAME>]
FROM DISK = N'<FULL_BACKUP_PATH>'
WITH FILE = <BACKUP_SET_NUMBER>,
     MOVE N'<LOGICAL_DATA_FILE_NAME>' TO N'<NEW_DATA_FILE_PATH>',
     MOVE N'<LOGICAL_LOG_FILE_NAME>' TO N'<NEW_LOG_FILE_PATH>',
     NORECOVERY, CHECKSUM, STATS = 10;

-- Repeat in chain order only when applicable to the chosen recovery set.
RESTORE LOG [<NEW_ISOLATED_DATABASE_NAME>]
FROM DISK = N'<NEXT_REQUIRED_LOG_BACKUP_PATH>'
WITH FILE = <BACKUP_SET_NUMBER>, NORECOVERY, CHECKSUM, STATS = 10;

-- Run after the full restore and all required log restores.
RESTORE DATABASE [<NEW_ISOLATED_DATABASE_NAME>] WITH RECOVERY;
DBCC CHECKDB ([<NEW_ISOLATED_DATABASE_NAME>])
WITH NO_INFOMSGS, ALL_ERRORMSGS;
```

Omit the log statement when restoring only the full backup. Add a `MOVE` for every logical file reported by `FILELISTONLY`; the example assumes one data file and one log file. Use fresh destinations and no `REPLACE`. Point-in-time recovery requires an appropriate log chain and a deliberately selected `STOPAT`; do not improvise it during an incident. [Microsoft restore options](https://learn.microsoft.com/en-us/sql/t-sql/statements/restore-statements-arguments-transact-sql?view=sql-server-ver16).

Restore or reprovision the runtime login securely on the isolated SQL instance. If the restored database user has a different login SID, remap it after the intended login exists:

```sql
USE [<NEW_ISOLATED_DATABASE_NAME>];
ALTER USER [vaultshare_app] WITH LOGIN = [vaultshare_app];
```

Check that `vaultshare_app` retains SELECT/INSERT but is denied UPDATE/DELETE on `dbo.AuditEntryEntity` and `dbo.AuditAnchorEntity`. The migration command can provision permissions, but it is not a general login/password-rotation or SID-repair tool. Apply a newer migration only after validating the matching-release restore and rehearsing the upgrade.

### Preserve exact object generations

Committed content addresses are stored in `dbo.ChunkEntity.ObjectKey` plus `ObjectVersionId`; avatars use `dbo.AvatarEntity.ObjectKey` plus `ObjectVersionId`. `VersionEntity.Id` and `Generation` are application identifiers and cannot substitute for a storage version ID. Pending `WorkItemEntity.Payload` values also contain exact generation IDs and pruning keep-lists.

A normal copy to a versioned bucket creates a new storage version ID on Amazon S3; compatibility-provider behavior must be verified independently. [AWS CopyObject versioning behavior](https://docs.aws.amazon.com/AmazonS3/latest/API/API_CopyObject.html). Consequently:

- Prefer a tested provider restore that retains the original version namespace and IDs, including every retained historical generation. Verify this property with actual restored GETs, not just a matching object count.
- Do not use a latest-version mirror, copy all objects to a new bucket, then start the API against it. Even byte-identical ciphertext is inaccessible when SQL still requests the old version IDs.
- If IDs necessarily change, leave workers and traffic stopped. A dedicated, reviewed migration must map every old `(bucket, key, versionId)` to the restored exact generation, verify ciphertext length/SHA-256/tag, update chunk/avatar references and every relevant work-item generation/keep-list consistently, and preserve evidence of the mapping. No such migration tool is included here. Do not substitute the latest version or guess the mapping.
- Confirm versioning remains enabled, the bucket is private, CORS matches the restored browser origin, and `Storage:PublicEndpoint` is reachable by browsers. A successful internal API-to-storage connection does not prove the public endpoint works.

Inventory queries for restricted restore verification:

```sql
SELECT VersionId, [Index], ObjectKey, ObjectVersionId, SizeBytes, Digest, Tag
FROM dbo.ChunkEntity ORDER BY VersionId, [Index];
SELECT Id, ObjectKey, ObjectVersionId FROM dbo.AvatarEntity;
SELECT Id, Kind, State, AvailableAt, LeaseUntil, Attempts
FROM dbo.WorkItemEntity WHERE State <> N'done';
```

Fetch pinned generations and compare their actual ciphertext bytes against `ChunkEntity.SizeBytes`, standard-Base64 SHA-256 `Digest`, and the sixteen-byte suffix represented by `Tag`. Validate each version digest over ordered raw chunk digests. Do not treat a provider ETag as the application's SHA-256. Include historical and trashed versions; successful current-version downloads alone are insufficient.

### Restore anchor trust and security state

Restore the matching data-protection material, authentication signer and audit signer before starting the isolated API. Use separately trusted public keys when verifying audit exports and external anchors; an embedded key supplied by the same backup is not independent evidence. Keep external anchor originals in a separately administered append-only archive. The configured anchor directory itself is an ordinary filesystem directory, not a hardware or storage immutability guarantee.

Compare restored audit entries with the retained external anchor heads. Do not delete or rewrite an anchor to hide a database rollback. If a trusted anchor proves entries newer than the restored SQL history existed, recover the missing history or keep the restore isolated while documenting the data-loss incident; restarting silently would create conflicting history. The worker verifies an existing anchor before restoring a missing SQL anchor row and requires its public key to match the configured signer. Restore the matching signer for that recovery set; automated historical-signer migration is not implemented.

Restoring an older SQL snapshot can also resurrect revoked sessions, refresh families, consumed challenges and previous membership/share state. Before public cutover, reconcile post-backup security changes using independently retained incident evidence and the application workflows. For a deliberate restore-wide login invalidation, the operator can revoke restored sessions and consume restored challenges while workers/API traffic are stopped:

```sql
USE [<RESTORED_DATABASE_NAME>];
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lock_result int;
EXEC @lock_result = sys.sp_getapplock
    @Resource = N'vaultshare:write', @LockMode = N'Exclusive',
    @LockOwner = N'Transaction', @LockTimeout = 10000;
IF @lock_result < 0 THROW 51000, 'Application write lock unavailable', 1;
DECLARE @now datetimeoffset(7) = SYSUTCDATETIME();
UPDATE dbo.SessionEntity SET RevokedAt = @now WHERE RevokedAt IS NULL;
UPDATE dbo.ChallengeEntity SET UsedAt = @now WHERE UsedAt IS NULL;
COMMIT;
```

This intentional administrative action invalidates logins/onboarding and recovery challenges from the snapshot. It does not reconcile resurrected shares, links, factors or consumed MFA recovery codes. Record the change in the external incident log; direct SQL does not append an application audit event. Resume public access only after those remaining security-state decisions are resolved.

### Restore acceptance checklist

- Record backup checksums, selected recovery point, software/schema version and elapsed restore time. Complete `CHECKDB` and verify runtime permissions.
- Validate pinned ciphertext generations, avatars, quota/reservation state, and the full audit chain against independent anchors/keys. Used quota may exceed currently listed version bytes while durable deletions are unfinished; never correct it by simply replacing it with a sum of visible files.
- With dedicated test accounts, verify password login, TOTP, WebAuthn on the intended RP/origin, mandatory MFA, session revocation and a fresh step-up. Verify an inaccessible resource remains concealed.
- In a test browser that holds its own keys, open a current, historical and trashed file; upload an empty file and a new version; complete a pending grant; exercise a secure link and exact-generation overwrite protection.
- Test queued cleanup on the isolated bucket, including a simulated failure/retry and quota release. Route restored mail to a capture service during testing; old notifications and verification messages may otherwise be replayed.
- Restart the isolated API and storage and repeat a download. Confirm durable data, protection keys and grants survive.
- Enable workers in a controlled rollout, inspect the queue and anchor progress, then perform the approved production cutover. Keep the original backup/evidence until the restore is accepted.

## Durable work and safe retries

`dbo.WorkItemEntity` stores `Id`, `CreatedAt`, `RowVersion`, `Kind`, `Payload`, `State`, `Attempts`, `AvailableAt`, `LeaseUntil`, `LeaseOwner` and `LastError`. Current kinds are `mail`, `delete-object`, `delete-prefix` and `prune-prefix`.

Workers scan every ten seconds, claim at most fifty work items per iteration, and set `State=running`, a ten-minute lease and an incremented attempt count. Failed work returns to `pending` with exponential backoff capped at one hour; at ten failed attempts it becomes `dead`. Leases are not periodically renewed. A long external operation can outlive a lease, so monitor duration and do not interpret lease expiry as proof of termination.

After external work succeeds, the worker rechecks lease ownership and transactionally marks the item `done`, releases any recorded quota/reservation/staging charge, and clears its payload to `{}`. Storage cleanup is designed to tolerate repeating deletion of the same exact generation. SMTP is at least once: a crash after sending but before recording completion can duplicate mail. No operator action can infer delivery from the SQL row alone.

Read queue health without dumping payloads into logs:

```sql
SELECT Kind, State, COUNT_BIG(*) AS Items,
       MIN(AvailableAt) AS EarliestAvailableAt, MAX(Attempts) AS MaximumAttempts
FROM dbo.WorkItemEntity GROUP BY Kind, State;

SELECT Id, Kind, State, Attempts, AvailableAt, LeaseUntil, LeaseOwner,
       LastError, CONVERT(varchar(18), RowVersion, 1) AS RowVersionHex
FROM dbo.WorkItemEntity
WHERE State = N'dead'
   OR (State = N'running' AND LeaseUntil < SYSUTCDATETIME())
ORDER BY AvailableAt;
```

For a dead item:

1. Repair the underlying SQL, storage, credentials, network or SMTP failure. Inspect its payload only in a restricted operator session; mail payloads can contain recovery tokens. Preserve the original row, payload, attempt count and failure evidence in the incident record.
2. Stop every worker process before manual retry. `Workers__Enabled=false` takes effect on restart. Confirm no old process or external operation remains in flight; do not steal an active lease.
3. Verify the operation still targets the intended isolated/production bucket and exact generations. For `delete-prefix`/`prune-prefix`, preserve the original delayed `AvailableAt` and complete `keep` list. Their initial sixteen-minute delay lets issued PUT leases expire. Recheck these conditions after a restore or version-ID migration.
4. Retry the same item ID, preserving its payload/accounting fields and attempts. Use the recorded rowversion to reject a stale operator snapshot. The following grants one controlled retry opportunity; if an item already exceeded ten attempts fails again, the worker marks it dead again.

```sql
USE [<DATABASE_NAME>];
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @lock_result int;
    EXEC @lock_result = sys.sp_getapplock
        @Resource = N'vaultshare:write', @LockMode = N'Exclusive',
        @LockOwner = N'Transaction', @LockTimeout = 10000;
    IF @lock_result < 0 THROW 51000, 'Application write lock unavailable', 1;

    DECLARE @id uniqueidentifier = CONVERT(uniqueidentifier, '<WORK_ITEM_GUID>');
    DECLARE @expected binary(8) = CONVERT(binary(8), '<0xROWVERSION_HEX>', 1);
    DECLARE @now datetimeoffset(7) = SYSUTCDATETIME();
    UPDATE dbo.WorkItemEntity
    SET State = N'pending', LeaseOwner = NULL, LeaseUntil = NULL,
        AvailableAt = CASE WHEN AvailableAt > @now THEN AvailableAt ELSE @now END
    WHERE Id = @id AND State = N'dead' AND RowVersion = @expected
      AND (LeaseUntil IS NULL OR LeaseUntil < @now);
    IF @@ROWCOUNT <> 1 THROW 51001, 'Work changed or is not safely retryable', 1;
    COMMIT;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK;
    THROW;
END CATCH;
```

Restart workers and observe that specific ID until completion. An expired `running` item can be reclaimed normally after its previous process has stopped; it does not need to be cloned or marked done. Never reset a `done` row, duplicate a cleanup row, manually clear its accounting payload, or subtract user quota yourself: those actions can release a charge twice or discard the only durable deletion record. Keep dead mail as dead when duplicate delivery is unacceptable; resolve that disposition explicitly rather than silently marking it sent.

## Multiple instances

All API replicas must use the same SQL database, versioned bucket, data-protection key ring/certificate, authentication signing key, `Identity:PreloginSecret`, audit signing key, and shared anchor directory. Mount the anchor directory on storage that supports the code's atomic create/rename behavior; independently archive its published files. Keep clocks synchronized in UTC. Configure the same issuer/audience, RP ID, browser origins, `PublicOrigin`, storage public endpoint and policy settings.

Set deployment environment keys with double underscores, for example `DataProtection__Directory`, `DataProtection__CertificatePath`, `Identity__SigningKeyPemPath`, `Audit__SigningKeyPath` and `Audit__AnchorDirectory`. Restrict filesystem and secret permissions to the intended service identities. A per-replica ephemeral key ring or anchor directory does not provide the required shared state.

Apply migrations once through `--migrate`, then start the matching replicas with the runtime login. Workers may run on multiple replicas because claims/lease completion are SQL coordinated, or on selected replicas with `Workers__Enabled=false` elsewhere. There is no separate worker executable. Ensure at least one worker-enabled replica is operating and monitor its durable progress.

Use `/health/ready` for admission after initialization. Trust forwarded headers only from explicitly configured `TrustedProxies`; configure `AllowedHosts` and terminate HTTPS at the intended trusted proxy. The provided Compose file is a single-host development topology, not a highly available SQL/object-store design. Database mutations currently share the transaction-owned `vaultshare:write` application lock; extra API replicas do not remove this serialization point. Benchmark actual contention and storage/SMTP latency before choosing replica counts or changing lease/lock behavior.

## Metrics and incident signals

`/health/live` confirms the process responds. `/health/ready` checks SQL connectivity, presence of a policy row, and that storage reports bucket versioning enabled. Readiness does not verify SMTP, signing-key usability, anchor permissions, public storage reachability, backup freshness or end-to-end decryption.

The API publishes a .NET meter named `VaultShare.Api` with:

| Instrument | Meaning | Tags |
| --- | --- | --- |
| `vaultshare.http.requests` | Completed HTTP request counter | `http.route`, `http.method`, `http.status_code` |
| `vaultshare.http.duration` | Request duration histogram in milliseconds | Same tags; routes are templates, not token-bearing URLs |

For an authorized same-host diagnostic session, install an approved version of `dotnet-counters`, identify the API PID, and run:

```text
dotnet-counters monitor --process-id <API_PID> --counters VaultShare.Api,System.Runtime --refresh-interval 5
dotnet-counters collect --process-id <API_PID> --counters VaultShare.Api,System.Runtime --refresh-interval 5 --format json --output <RESTRICTED_OUTPUT_PATH>
```

The tool must be able to access the target runtime diagnostics endpoint; containers may require a shared process/diagnostic namespace and matching permissions. The deployment does not currently expose a Prometheus `/metrics` endpoint or configure an OTLP exporter. Configure collection explicitly if persistent fleet monitoring is required. [Microsoft dotnet-counters documentation](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/dotnet-counters).

Capture per-replica counts/latency distributions, 5xx rates, CPU/memory/thread-pool pressure, SQL lock waits, storage request failures, worker queue age/dead jobs and anchor freshness. Aggregate histogram observations appropriately; averaging replica p95 values is not a fleet p95. Request metrics exclude browser cryptography and direct browser-to-storage transfer time.

Useful read-only operational queries:

```sql
SELECT SUM(UsedBytes) AS ChargedBytes,
       SUM(ReservedBytes) AS UploadReservationBytes,
       SUM(RekeyStagingBytes) AS RekeyStagingBytes
FROM dbo.UserEntity;

SELECT State, Kind, COUNT_BIG(*) AS Sessions, MIN(ExpiresAt) AS EarliestExpiry
FROM dbo.UploadSessionEntity GROUP BY State, Kind;

SELECT TOP (1) Seq, Timestamp, Hash FROM dbo.AuditEntryEntity ORDER BY Seq DESC;
SELECT TOP (1) [Date], HeadSeq, HeadHash FROM dbo.AuditAnchorEntity ORDER BY [Date] DESC;

SELECT COUNT_BIG(*) AS FailedSignInsLastHour
FROM dbo.AuditEntryEntity
WHERE Action = N'auth.login_failed' AND Timestamp >= DATEADD(hour, -1, SYSUTCDATETIME());
```

Alert on unavailable readiness, new dead work, persistently overdue work, unmatched anchor evidence, failed backups, and growing reservations without upload activity. Choose numeric latency/backlog thresholds from measured deployment behavior. Correlate errors using `X-Correlation-ID` and worker IDs; do not enable request-body, token, presigned-URL, key-blob or SQL-parameter logging for diagnosis.

The 99.5% availability, 10,000-user/1-TB capacity and latency targets are design/acceptance targets. This runbook does not establish that they have been met. Record rehearsals and measurements separately in [validation.md](validation.md).
