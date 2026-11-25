# VaultShare — Zero-Knowledge File Collaboration Platform

VaultShare is an end-to-end encrypted, zero-knowledge file collaboration platform. Files are encrypted inside the browser tab using WebCrypto (**AES-256-GCM**) before leaving the client, per-recipient file keys are wrapped with **RSA-4096-OAEP**, private keys are sealed locally with **Argon2id**, and server-side activity is recorded in an append-only **SHA-256** hash-chained audit log.

## Architecture

- **`vaultshare-web-main/`** — React 18, TypeScript, Vite 6, TanStack Query, Zustand, CSS Modules (True Neutral Carbon Dark & Crisp Alabaster Light themes), interactive PBR Three.js 3D Shield-V emblem, and WebCrypto client encryption engine.
- **`vaultshare-backend/`** — ASP.NET Core 10 Clean Architecture API (`Domain`, `Application`, `Infrastructure`, `Api`), Entity Framework Core (SQLite / SQL Server), MailKit SMTP outbox worker, TOTP & WebAuthn/FIDO2 MFA, and cryptographic audit chain verification.
- **`Dockerfile`** — Unified single-container build combining the production React SPA and ASP.NET Core 10 backend.

## Local Development

### Frontend
```bash
cd vaultshare-web-main
npm ci
npm run dev
```

### Backend
```bash
cd vaultshare-backend
dotnet restore VaultShare.slnx
dotnet build VaultShare.slnx -c Release
dotnet run --project src/VaultShare.Api
```

## Production Publishing

Configure SMTP via environment variables (`VAULTSHARE_SMTP_HOST`, `VAULTSHARE_SMTP_PORT`, `VAULTSHARE_SMTP_SECURITY`, `VAULTSHARE_SMTP_USERNAME`, `VAULTSHARE_SMTP_PASSWORD`, `VAULTSHARE_SMTP_FROM`) and run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "vaultshare-backend/scripts/Publish-FreeHosting.ps1"
```
