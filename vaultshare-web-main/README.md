# VaultShare — Web Client

React 18 + TypeScript single-page client for **VaultShare**, a zero-knowledge encrypted file collaboration platform.

All encryption, key derivation, and signature verification execute strictly inside the browser tab via WebCrypto (`AES-256-GCM`, `RSA-4096-OAEP`, `HKDF-SHA256`) and a dedicated `Argon2id` Web Worker. Plaintext files, unsealed private keys, and passphrases never leave browser memory.

## Stack

- **Core:** React 18 · TypeScript 5.6 · Vite 6 · React Router 7 · TanStack Query 5 · Zustand 5
- **Visual System:** CSS Modules · True Carbon Dark (`#09090b`) & Crisp Alabaster Light (`#f7f8fa`) · Self-hosted `Plus Jakarta Sans` & `JetBrains Mono` · Lazy-loaded PBR Three.js 3D Shield-V (`VaultEmblem3D`)
- **Cryptography:** Web Crypto API (`crypto.subtle`) · `hash-wasm` (Argon2id worker) · `@scure/bip39` · `@simplewebauthn/browser`

## Commands

Requires **Node.js 22+**:

```bash
npm ci
npm run dev
```

| Command | Description |
| :--- | :--- |
| `npm run dev` | Start Vite development server (`http://localhost:5173`) |
| `npm run build` | Type-check (`tsc -b`) and build production bundle into `dist/` |
| `npm run preview` | Preview the compiled production bundle locally |
| `npm run lint` | Run ESLint across the codebase |
| `npm run format` | Format TypeScript and CSS files with Prettier |

## Connecting to the Backend

By default `.env` targets the real ASP.NET Core backend (`VITE_USE_MOCKS=false`, `VITE_API_TARGET=http://localhost:7001`). Put local overrides in `.env.local` (git-ignored):

```env
VITE_USE_MOCKS=false
VITE_API_TARGET=http://localhost:7001
```

To run the UI standalone offline with MSW mock handlers, set `VITE_USE_MOCKS=true` in `.env.local`. Production builds (`VITE_USE_MOCKS=false`) automatically strip `mockServiceWorker.js`.

## Project Layout

```text
src/
├── api/          # Typed fetch client, DTO contracts, TanStack Query hooks
├── components/   # Reusable UI primitives + lazy PBR VaultEmblem3D
├── crypto/       # Isolated encryption & key-management boundary (Argon2id, AES-GCM, RSA-OAEP)
├── features/     # auth, vault, files, sharing, settings, admin, errors
├── hooks/        # Idle key lock, crumbs, selection, connectivity
├── layouts/      # AppShell (sidebar, topbar, mobile nav), AuthSplit, StepCard, PublicLayout
├── mocks/        # Optional offline MSW handlers (disabled in production builds)
├── store/        # Zustand stores (private keys stay in memory only)
└── styles/       # tokens.css, base.css, fonts.css
```
