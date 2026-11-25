# Validation record

This record separates local evidence from infrastructure-dependent acceptance criteria.

## Executed locally

- .NET 10 SDK installed in the workspace and backend compiled successfully.
- SQL Server EF migration generated; model tests verify 29 independent tables, rowversion concurrency and foreign-key mappings.
- All 70 backend unit/service/security/storage tests pass, including actual WebAuthn signatures, refresh replay, TOTP replay, pending grants, stale encryption snapshots, safe account reactivation, file commit/quota, audit anchor crash recovery, signed filesystem object generations, and sandbox inbox isolation.
- Independent PowerShell verification accepts backend-generated signed audit exports and rejects both payload tampering and a re-signed broken chain. Browser-generated fixtures include Unicode, emoji, line separators and escaped characters.
- API starts, liveness and readiness respond, and both the HTTP authentication sweep across all protected routes and the standalone Free-Host (`SQLite` + `FileSystemObjectStore` + auto-provisioned RSA-4096/X.509 DataProtection + dynamic same-origin security) integration tests pass. Two Docker-specific SQL Server/MinIO Testcontainers cases explicitly skip unless `VAULTSHARE_INTEGRATION=1`.
- Runtime OpenAPI contains 111 operations. The route manifest checks all 107 current frontend contract routes with none missing; route coverage does not prove every behavioral acceptance case.
- Frontend production build with `VITE_USE_MOCKS=false` and ESLint pass. Pointer hit-testing in `Checkbox` and `OptionCard` was verified and hardened. All 36 browser crypto/diff/audit unit tests pass, and all 3 real Chromium Playwright end-to-end suites (`identity.spec.ts` and `storage-sharing.spec.ts`, covering Argon2id, RSA-4096 key ceremony, TOTP, CTAP2 WebAuthn passkey login/step-up, 4 MiB+1 multi-chunk ciphertext generations, direct sharing, avatars, and refresh-token replay revocation) pass against the standalone `.NET 10` backend. The crypto statement coverage gate of 80% passes (81.88% in the current instrumented report); signed-export verification is tested.
- The 1,000-file library query uses the same six SELECTs as a one-file listing. This verifies bounded query count, not the deployment latency target.
- A real headless Chromium run on this host measured browser-worker Argon2id at 185.4 ms median across five samples (64 MiB, three iterations, parallelism four). The unchanged parameters are below the 1,500 ms reference target on this Ryzen 5 5600G host. Synthetic 100 MB chunk encryption plus SHA-256 took 222.1 ms; this excludes network upload, server validation and key wrapping. Raw measurements and methodology are in `crypto-benchmark.json`; rerun with `npm run benchmark:crypto` in the frontend.
- Dependency versions were updated after advisory scanning, including React Router/Vitest and server packages. npm and NuGet advisory scans currently report no vulnerable packages.
- Release publish succeeds and excludes local development settings. The frontend production output excludes the mock worker, demo credentials and mock development-route references.
- Caddy configuration validation and Compose configuration parsing pass. The initializer was exercised in an isolated directory and safely refused repeated or partial initialization. The pinned MinIO server and client sources compile for Linux amd64 with the Dockerfile's build flags; this is not a container-startup test or an infrastructure vulnerability scan.

## Not executed locally

The supplied Windows host has no running SQL Server, Docker engine or usable WSL runtime. Real SQL Server/S3 Testcontainers cases therefore explicitly skip unless `VAULTSHARE_INTEGRATION=1`. The complete Compose stack, real SMTP delivery, Playwright browser workflows, multiple API instances and deployment performance targets have not been demonstrated on this host.

CI is configured to run those cases on a Docker-enabled Linux runner. Supplying a workflow is not evidence that it has passed. Before deployment, run the complete pipeline, inspect migration/application permissions, exercise restore drills and measure the documented NFR targets on the specified reference hardware.

The application is an implementation ready for that validation stage, not a claim of a completed independent penetration test, production availability record or all-browser certification.
