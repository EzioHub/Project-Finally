<div align="center">

# VaultShare

**End-to-End Encrypted Zero-Knowledge File Collaboration Platform**

[![Live Demo](https://img.shields.io/badge/Live%20Demo-vaultshare.runasp.net-16a34a?style=flat-square)](https://vaultshare.runasp.net)
[![ASP.NET Core 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square&logo=dotnet&logoColor=white)](vaultshare-backend)
[![React 18](https://img.shields.io/badge/React-18.3-111114?style=flat-square&logo=react&logoColor=61DAFB)](vaultshare-web-main)
[![TypeScript](https://img.shields.io/badge/TypeScript-5.6-3178C6?style=flat-square&logo=typescript&logoColor=white)](vaultshare-web-main)
[![Three.js](https://img.shields.io/badge/Three.js-PBR%203D-09090b?style=flat-square&logo=threedotjs&logoColor=white)](vaultshare-web-main/src/components/VaultEmblem3D)
[![Zero-Knowledge](https://img.shields.io/badge/Crypto-AES--256--GCM%20%7C%20RSA--4096%20%7C%20Argon2id-22c55e?style=flat-square)](#cryptographic-trust-boundary)

*Files leave the browser already unreadable. The server stores only ciphertext, per-recipient wrapped keys, and a tamper-evident SHA-256 audit chain.*

</div>

---

## Overview

**VaultShare** is a zero-knowledge encrypted file collaboration and governance platform engineered for organizations that require both **strict client-side confidentiality** and **enterprise administrative visibility**.

Every file chunk, filename, and version note is encrypted inside the user's browser tab via the WebCrypto API before transmission. Administrators retain real-time oversight over accounts, sessions, quotas, MFA compliance, and cryptographic audit logs—without ever possessing the mathematical ability to decrypt user content.

### Highlights

- **Client-Side Zero-Knowledge Crypto** — Chunked **AES-256-GCM** file encryption with AAD binding, per-recipient **RSA-4096-OAEP** key wrapping, **Argon2id** (`64 MiB`) Web Worker key derivation, and **BIP-39 12-word** client recovery kits.
- **Enterprise UI & Interactive 3D** — True Carbon Dark (`#09090b`) and Crisp Alabaster Light (`#f7f8fa`) theme system built with `Plus Jakarta Sans` + `JetBrains Mono`, paired with a lazy-loaded PBR Three.js **Shield-V 3D sculpture** featuring procedural brushed titanium textures and real-time drag/hover physics.
- **Admin Command Center & Governance** — Real-time KPI telemetry, activity charts, storage distribution, active device session revocation, and an append-only **SHA-256 hash-chained audit log** with client-side tamper verification.
- **Strong Identity & Step-Up Auth** — TOTP authenticator apps, WebAuthn/FIDO2 security keys & passkeys, rotating refresh token families, idle memory key wipe, and per-action step-up verification for sensitive operations.
- **Flexible Deployment** — Supports SQL Server 2022 or embedded WAL SQLite, S3-compatible object storage or capability-signed local storage, and live MailKit SMTP delivery.

---

## Cryptographic Trust Boundary

```mermaid
flowchart LR
  subgraph C1["C1 · Browser RAM & Web Worker (Zero-Knowledge Boundary)"]
    U["Passphrase / 12-Word Kit"] --> K["Argon2id + RSA-4096 Private Key"]
    F["Plaintext Files & Names"] --> E["AES-256-GCM (4 MiB Chunks + AAD)"]
    K --> W["RSA-4096-OAEP Key Envelopes"]
  end

  subgraph C2["C2 · Opaque Ciphertext"]
    E --> S3["Versioned Object Storage"]
    W --> DB["Wrapped Key Envelopes"]
  end

  subgraph C34["C3 / C4 · ASP.NET Core 10 Governance Plane"]
    API["Minimal API + RBAC + MFA"] --> DB
    API --> AUD["Append-Only SHA-256 Audit Chain"]
    API --> SMTP["MailKit SMTP Outbox Worker"]
  end
```

| Class | Scope | Stored / Handled |
| :--- | :--- | :--- |
| **`C1`** | Client RAM only (never transmitted) | Passphrase, 12-word recovery phrase, unsealed RSA-4096 private key, unwrapped AES-256 keys, plaintext bytes & names |
| **`C2`** | Sealed ciphertext blobs | Sealed private/recovery keys, per-recipient RSA-OAEP envelopes, AES-256-GCM chunks, encrypted names & version notes |
| **`C3`** | Structural metadata | Account email, display name, RSA-4096 SPKI public key & fingerprint, vault memberships, chunk sizes, IVs & digests |
| **`C4`** | Governance telemetry | Active sessions, refresh token hashes, MFA factors, rate limits, signed append-only SHA-256 audit chain |

---

## Repository Structure

```text
.
├── vaultshare-web-main/        # React 18 + TypeScript + Vite 6 + Three.js SPA
│   ├── public/                 # Favicon SVG & self-hosted Plus Jakarta Sans / JetBrains Mono
│   └── src/
│       ├── api/                # Typed HTTP client & TanStack Query hooks
│       ├── components/         # Design system primitives + PBR VaultEmblem3D
│       ├── crypto/             # Isolated WebCrypto & Argon2id Web Worker engine
│       ├── features/           # Auth, Vaults, Files, Sharing, Settings, Admin Command Center
│       ├── layouts/            # AppShell, AuthSplit, PublicLayout, StepCard
│       └── styles/             # True Dark / Crisp Light tokens, typography & base styles
├── vaultshare-backend/         # ASP.NET Core 10 Clean Architecture API
│   ├── src/
│   │   ├── VaultShare.Domain/          # Persistence-agnostic entities & policy invariants
│   │   ├── VaultShare.Application/     # Identity, file protocol, collaboration & sharing use cases
│   │   ├── VaultShare.Infrastructure/  # EF Core, S3/FileSystem storage, audit signer & MailKit worker
│   │   └── VaultShare.Api/             # Minimal API endpoints, security headers & host bootstrap
│   ├── docs/                   # OpenAPI spec, route manifest, SQL migrations & operations runbook
│   └── scripts/                # Development bootstrap, audit verifier & free-hosting publisher
├── Dockerfile                  # Unified multi-stage container (React SPA + ASP.NET Core 10)
└── .github/workflows/          # On-demand build, lint & audit workflow
```

---

## Run it on your machine (one command)

You only need two free tools. Install them once, then open a **new** terminal:

| Tool | Download |
| :--- | :--- |
| **.NET 10 SDK** | https://dotnet.microsoft.com/download/dotnet/10.0 |
| **Node.js 20+ (LTS)** | https://nodejs.org |

No Docker, SQL Server or email server is needed: the local run uses an embedded SQLite database and a local folder for encrypted file storage.

```bash
git clone https://github.com/EzioHub/Project-Finally.git
cd Project-Finally
```

| Windows | macOS / Linux | What you get |
| :--- | :--- | :--- |
| double-click **`run.cmd`** | `./run.sh` | the full app (real backend) on **http://localhost:8080** |
| `run.cmd -Mock` | `./run.sh --mock` | frontend only with demo data on **http://localhost:5173** (no backend) |
| `run.cmd -Rebuild` | `./run.sh --rebuild` | force a fresh frontend build |
| `run.cmd -Reset` | `./run.sh --reset` | wipe local accounts/files and start clean |

The first start takes a minute or two (it installs packages and builds the frontend). After that it starts in seconds. Stop it with **Ctrl+C**.

**First time in the full app:**

1. Click **Create account**. The **first account becomes the admin**.
2. The email verification code appears on the page in a dashed *test inbox* box. Click **Use code**.
3. Write down the 12 recovery words and continue.
4. Two-factor setup: scan the QR code with any authenticator app on your phone (Google Authenticator, Microsoft Authenticator, Aegis, 1Password…) and type the 6-digit code.

Your local data (database, encrypted files, generated keys) lives in `vaultshare-backend/src/VaultShare.Api/App_Data/` and is never committed.

**Demo mode** (`-Mock` / `--mock`) needs no account setup: sign in with `jack@northgate.io` / `northgate-vault-2026` and use the dashed *mock authenticator* box for the 2FA code. Data resets when you reload.

**Troubleshooting**

- *"running scripts is disabled"*: use `run.cmd` (it bypasses the PowerShell policy for this script only).
- *Port already in use*: `run.cmd -Port 8090` / `PORT=8090 ./run.sh`.
- *`dotnet` or `node` not found*: install them from the links above and open a new terminal.

---

## Manual setup (advanced)

### 1. Frontend (`vaultshare-web-main`)

Requires **Node.js 22+**:

```bash
cd vaultshare-web-main
npm ci
npm run dev
```

Build for production against the real backend:

```bash
VITE_USE_MOCKS=false npm run build
```

### 2. Backend (`vaultshare-backend`)

Requires **.NET 10 SDK**:

```bash
cd vaultshare-backend
dotnet restore VaultShare.slnx
dotnet build VaultShare.slnx -c Release --no-restore
dotnet run --project src/VaultShare.Api
```

For full local Docker stack (SQL Server + S3 Storage + TLS proxy), see [`vaultshare-backend/README.md`](vaultshare-backend/README.md).

### 3. Single-Package Production Publishing

Configure SMTP via environment variables (`VAULTSHARE_SMTP_HOST`, `VAULTSHARE_SMTP_PORT`, `VAULTSHARE_SMTP_SECURITY`, `VAULTSHARE_SMTP_USERNAME`, `VAULTSHARE_SMTP_PASSWORD`, `VAULTSHARE_SMTP_FROM`) and run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "vaultshare-backend/scripts/Publish-FreeHosting.ps1"
```

---

## Team

| Role | Member |
| :--- | :--- |
| **Backend Architecture & Infrastructure (ASP.NET Core 10)** | Amir Wael |
| **Frontend Engineering & Cryptography UI (React + TypeScript)** | Fady Kaiser |
| **Application Security & Penetration Testing** | Ammar Hassan |

*Higher Technological Institute (HTI) — Computer Science Graduation Project, 2026*
