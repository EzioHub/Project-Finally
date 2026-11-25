# VaultShare backend

VaultShare uses ASP.NET Core 10 minimal APIs, EF Core 10, SQL Server 2022, versioned S3-compatible ciphertext storage and SMTP. The existing React application remains the only place that handles plaintext file content and usable decryption keys.

## Run the complete application

Install Docker Desktop with Linux containers (or Docker Engine with Compose), PowerShell 7.4 or newer, and optionally the .NET 10 SDK and Node.js 22 for development outside containers. SQL Server containers require an x64 host and sufficient memory; allocate at least 4 GB to Docker.

From this directory:

```powershell
./scripts/Initialize-Development.ps1 -InitialAdminEmail 'admin@vaultshare.local'
docker compose up --build -d
```

The initializer generates independent authentication/audit signing keys, encryption-certificate material and random database/storage secrets. It refuses to overwrite an existing configuration. This workspace already has an initialized, ignored development configuration; run Compose directly here. No account is seeded: register with the configured administrator email to bootstrap administration after verification and MFA.

The first build also compiles external S3 server/client images from checksum-pinned upstream source because their former image registries no longer permit anonymous pulls. Allow several minutes and network access. See [storage image provenance](docker/storage/README.md); the production storage provider should be actively maintained.

Open **https://localhost:8443**. Development uses a locally generated certificate; trust `secrets/localhost.crt` in your development browser. If using per-site certificate exceptions instead, accept the certificate at both **https://localhost:8443** and **https://localhost:9443** before uploading: the second origin serves ciphertext. Mail is captured at **http://localhost:8025**, the storage console is **http://localhost:9001**, and generated OpenAPI is available at **http://localhost:7001/openapi/v1.json**. SQL, mail and storage-management ports bind only to loopback. The web container builds with mocks disabled and removes the mock service worker.

The migration container applies EF migrations and provisions `vaultshare_app`. The runtime principal cannot update/delete audit entries or anchors. The SQL `sa` account is used for local provisioning, not API traffic. Developer SQL Server licensing is for development/testing only.

Set `DEFAULT_QUOTA_BYTES` in the development `.env` before running migrations to choose the quota for new vault owners. The default is `10737418240` bytes (10 GiB). Existing account quotas are preserved.

Keep the generated `.env`, `secrets/`, signing keys and local settings out of Git. They are already ignored. Stop with `docker compose down`; persistent volumes remain. Do not remove the volumes unless you intend to destroy the development data.

Compose gives the TLS proxy a fixed address so the API trusts forwarded client IPs only from that container. If `172.30.110.0/24` overlaps a local network, set both `COMPOSE_SUBNET` and an address inside it as `PROXY_IPV4` in the development `.env` before starting. Fresh initialization uses separate TLS and data-protection certificates and restricts secret permissions on Unix. Never replace an existing protection certificate while retaining encrypted key-ring files.

## Develop outside containers

Run the API locally instead of the Compose API, so port 7001 is available. Start infrastructure and apply migrations:

```powershell
docker compose stop api web
docker compose up -d sql minio mailpit storage-init
docker compose run --rm migrate
```

`src/VaultShare.Api/appsettings.Local.json` contains generated local settings. Fresh initialization uses `http://localhost:9000` for direct development storage access and `http://localhost:5173` for emailed application links. Existing initialized workspaces should set `Storage:PublicEndpoint`, `Identity:PublicOrigin` and `PublicOrigin` to those values in that ignored local file. Run:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ASPNETCORE_URLS = 'http://localhost:7001'
dotnet run --project src/VaultShare.Api
```

The workspace-local SDK is `../.tools/dotnet/dotnet.exe` if .NET 10 is not on PATH. Configure the frontend `.env.local` with `VITE_USE_MOCKS=false` and `VITE_API_TARGET=http://localhost:7001`, then run `npm ci` and `npm run dev` in `../vaultshare-web-main`. For the complete TLS/cookie/WebAuthn deployment behavior, use the HTTPS Compose origin.

## Architecture and contracts

- `Domain`: entities and persistent state. `Application`: authorization, identity, collaboration, file use cases and infrastructure interfaces. `Infrastructure`: EF, S3, audit signatures, notifications and durable background work. `Api`: endpoints, configuration and HTTP error handling.
- The API preserves the original 100 routes and adds step-up options, vault transfer/delete, upload renewal/abort, avatars and anchors. `docs/openapi.json` and `docs/route-manifest.json` describe the current surface. Regenerate using `./scripts/Update-RouteManifest.ps1 -OpenApiUrl http://localhost:7001/openapi/v1.json`.
- Binary fields use standard Base64, GUIDs are lowercase, timestamps use UTC milliseconds, and audit hashes use lowercase hexadecimal. Errors use ProblemDetails plus the stable `code` and optional step-up `action`.
- `STATE_CONFLICT` means current keys, ciphertext generation, membership or permissions changed; the client must refetch and rebuild the operation. Grant/share/link envelopes and rename/move inputs carry ciphertext snapshot evidence to reject stale cryptographic operations.
- Upload-init returns authorized recipients. URL renewals preserve IDs and AAD. Only an unlocked browser holding its original encryption state can resume a chunk upload; lost encryption state requires a fresh upload.
- Storage is charged once to each vault owner. Every committed version and trashed file counts. Actual ciphertext includes one 16-byte tag per chunk. The displayed 28-byte IV/tag overhead is descriptive, not an additional charge. Capacity reservations, rekey staging and pending physical deletion are tracked separately.

The current SQL implementation serializes mutations using a transaction-owned database application lock. This deliberately favors coherent security transitions and audit ordering. Reads do not acquire this lock. Measure write-heavy throughput before changing the locking scheme; the 100-user performance target has not been demonstrated locally.

## Security and deployment

Never send raw passwords, recovery words, unsealed private keys, data keys, filenames, notes, plaintext files or link-fragment secrets to this API. Server-visible profile/vault names, email, sizes, MIME types and access metadata are not covered by content confidentiality.

Object versioning is mandatory. Commit pins and verifies exact S3 generations; GET URLs include those generation IDs. Signed PUTs bind expected content length. Reconciliation removes unreferenced versions only after their write leases expire. Deletions release quota after the object-store operation succeeds. Background work uses persisted leases and bounded retries; mail delivery is at least once and can be duplicated after a worker crash.

Access revocation cannot recall downloaded bytes or already issued five-minute storage URLs. Link `allowDownload` controls the UI, not a recipient's ability to retain plaintext. Recovery-kit replacement cannot erase a previously copied recovery blob. Email-only key reset does not recover old content and does not remove MFA requirements.

For production, replace local certificates/origins with real DNS and TLS, require SMTP TLS, set explicit allowed hosts, configure non-development SQL licensing, and supply independently protected signing keys and a certificate-encrypted shared data-protection key ring. Use least-privilege S3 credentials scoped to the ciphertext bucket. `compose.yaml` is a local deployment template; its SQL and MinIO bootstrap credentials must not be reused as a production operational design.

Publish anchor files to independently administered append-only storage and retain historical verification keys before rotating an audit signer. The local anchor directory is outside SQL and uses atomic create-only publication; host administrators can still alter local files. No automatic destructive signing-key rotation is implemented.

Liveness: `/health/live`. Readiness: `/health/ready` checks SQL and storage. Structured logs omit sensitive request payloads. Monitor dead `WorkItemEntity` jobs, expired leases, quota reservations, failed authentication, request latency and anchor freshness. Correct the external failure before requeuing a dead job; preserve its payload and attempts for diagnosis. The workers run every ten seconds and catch up missed daily anchors in bounded batches.

## Verify

```powershell
dotnet test tests/VaultShare.Tests
dotnet test tests/VaultShare.IntegrationTests
$env:VAULTSHARE_INTEGRATION = '1'
docker build --target minio -t vaultshare-minio:source-9e49d5e7 docker/storage
dotnet test tests/VaultShare.IntegrationTests
```

The first integration invocation runs the HTTP authorization sweep and explicitly skips Docker-dependent tests. With the environment flag and locally built S3 image, Testcontainers starts real SQL Server and MinIO and performs storage/transaction integration tests. Missing Docker or the required image is then a failure, not a substituted in-memory pass.

From the frontend directory run `npm run lint`, `npm test -- --coverage`, `npm run build`, and `npm run test:e2e` against the HTTPS Compose stack. The browser suite consumes the development mail-capture service. Never target it at production accounts. CI runs release builds, vulnerability checks, unit tests, real infrastructure tests and browser tests.

Audit exports include the exact signed UTF-8 payload and its version. Verify against a separately trusted public key:

```powershell
./scripts/Verify-Audit.ps1 -ExportPath ./audit-export.json -TrustedPublicKeyPath ./secrets/audit-public.pem
```

The verifier treats `signedPayload` as authoritative, verifies its signature and the complete chain. Filtered extracts cannot prove continuity over omitted entries. The embedded public key alone is not an independent trust source.

## Backup and recovery

Use the [operations runbook](docs/operations.md) for coordinated backups, SQL restore templates, generation-preserving object-store recovery, worker retries and multi-instance operation.

Back up SQL, all retained S3 object generations, the shared data-protection key ring and certificate, server signing keys, and external anchors using separate access controls. Take coordinated backups and test restoration into an isolated deployment. Restoring SQL without matching object versions breaks downloads; restoring encrypted server secrets without the protection key ring breaks MFA/token-secret access. No server backup contains a user file-decryption key.

Apply migrations through the migration job, never opportunistically on every API replica. For rollback, restore the previous application image only when the schema is compatible; otherwise use the rehearsed database/object-store recovery procedure. Configure redundant API instances behind a trusted proxy and shared persistence before claiming the 99.5% availability target.

See `docs/traceability.md` and `docs/validation.md` for requirement coverage and the distinction between tests actually executed and outstanding deployment measurements.
