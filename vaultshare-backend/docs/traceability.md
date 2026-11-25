# Requirements traceability

| Requirement | Implementation and acceptance evidence |
|---|---|
| FR-01 registration | Browser-derived verifier, independently salted Argon2id server hash; identity security tests. |
| FR-02 email verification | Six-digit, ten-minute, single-use codes and resend throttling; newer roadmap supersedes email-link design. |
| FR-03 key ceremony | Public SPKI validation, sealed key blobs, onboarding gates; browser crypto and identity tests. |
| FR-04 recovery kit | Browser-only twelve-word phrase; sealed recovery blob, RSA possession challenge, password resealing tests. |
| FR-05 factors | TOTP, real FIDO2 verification, encrypted factor secret, ten hashed single-use codes; real signature/replay tests. |
| FR-06 sign-in and lock | MFA-bound sessions; client memory-only keys and idle lock. |
| FR-07 tokens | Ten-minute RS256 tokens; rotating fourteen-day refresh family and immediate replay revocation tests. |
| FR-08 devices | Device/session list, logout, other-session revocation, current-session protection. |
| FR-09 vaults | Create/rename/delete/transfer, one owner, pending membership and owner quota. |
| FR-10 encrypted upload | Existing AES-GCM/AAD protocol, pinned S3 versions, chunk/hash/envelope validation and quota reservation. |
| FR-11 download integrity | Caller-only envelope, pinned GET URLs, browser tag/digest/AAD verification. |
| FR-12 versions | Unique increasing version numbers, atomic idempotent commits, independent ciphertext keys. |
| FR-13 restore version | Existing browser decrypt/re-encrypt and ordinary new-version upload. |
| FR-14 organization | Rename/move, per-item bulk outcomes, trash/restore/purge and durable object cleanup. |
| FR-15 library | Favorites and recent access metadata. |
| FR-16 sharing | Viewer/editor direct shares, complete version envelopes and stale-digest rejection. |
| FR-17 step-up | Five-minute user/session/action proof, TOTP or WebAuthn; includes all access-changing operations. |
| FR-18 links | Version-bound encrypted envelope, atomic access counter, expiry/sign-in policies; fragment secret never reaches server. |
| FR-19 revoke/rekey | Effective access paths, client rekey, generation switch, link revocation, delayed exact-object deletion. |
| FR-20 search | Superseded v1 contract: client search over encrypted names and notes from `/files/index`; no server query terms. Standard-name/tags/shared sealed index are excluded. |
| FR-21 audit chain | Exact SHA-256 canonical bytes, persisted historical scope, serialized append; runtime SQL denies update/delete. |
| FR-22 anchors/exports | Daily RSA-PSS anchors outside SQL, crash-safe catch-up, signed export and independent pinned-key verifier. |
| FR-23 teams/invites | Email-bound seven-day invites, GUID pending grants, current key/version checks, scoped team directory. |
| FR-24 administration | Account lifecycle, role guard, owner storage, retention, actual health and activity statistics. |

| Nonfunctional requirement | Status and verification method |
|---|---|
| NFR-01 100-MB upload within 60 s | Synthetic 100 MB browser encryption/hash measured at 222.1 ms; upload and server validation remain unmeasured without infrastructure. |
| NFR-02 Argon2 <=1.5 s | Parameters preserved at 64 MiB, t=3, p=4; real browser-worker median 185.4 ms on this Ryzen 5 5600G host. Other reference hardware still needs measurement. |
| NFR-03 unlock/1,000 files <=2 s | Library query count stays at six SELECTs for 1,000 files. Combined unlock/listing latency remains unmeasured. |
| NFR-04 metadata p95<200 ms at 100 users | Requires load test with real SQL/S3; global write serialization documented. No fabricated pass. |
| NFR-05 99.5% availability | Redundant API/shared persistence design and runbook; operational SLO requires production observation. |
| NFR-06 10,000 users/1 TB | Owner quota uses 64-bit sizes, ciphertext bypasses API and job state is shared; capacity target unbenchmarked. |
| NFR-07 confidentiality/TLS/CSP | Existing browser boundary retained; Caddy TLS 1.3/CSP; real crypto/security tests; browser request inspection in E2E. |
| NFR-08 audit within 1 s | Audit and mutation share SQL transaction; latency measurement pending. |
| NFR-09 onboarding median 6 min | Functional onboarding tests provided; representative human usability study pending. |
| NFR-10 WCAG 2.1 AA | Existing design preserved; added controls labeled. Full independent accessibility audit not performed. |
| NFR-11 architecture/crypto 80% | Four inward-dependent .NET layers; browser crypto statement threshold enforced by Vitest coverage. |
| NFR-12 browsers/S3 portability | Native WebCrypto contract and S3 interface; Chromium E2E provided. Firefox/Safari/Edge deployment regression remains required. |

The API contract manifest is generated from current frontend mock route definitions and actual runtime OpenAPI. It verifies route coverage, not exhaustive behavioral coverage. SQLite tests exercise relational use cases; SQL Server transaction/lease guarantees require the separate Testcontainers suite.
