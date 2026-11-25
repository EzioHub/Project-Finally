#!/usr/bin/env bash
# VaultShare - run the whole project locally with one command (macOS / Linux).
#
# Needs: .NET 10 SDK + Node.js 20 or newer. Nothing else (no Docker, no SQL Server).
#
#   ./run.sh            full app (real backend, SQLite + local file storage) -> http://localhost:8080
#   ./run.sh --mock     frontend only with fake demo data, no backend needed  -> http://localhost:5173
#   ./run.sh --rebuild  force a fresh frontend build before starting
#   ./run.sh --reset    delete local data (accounts, files) and start clean
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
WEB="$ROOT/vaultshare-web-main"
API="$ROOT/vaultshare-backend/src/VaultShare.Api"
PORT="${PORT:-8080}"
MOCK=0; REBUILD=0; RESET=0
for a in "$@"; do
  case "$a" in
    --mock) MOCK=1 ;;
    --rebuild) REBUILD=1 ;;
    --reset) RESET=1 ;;
    *) echo "unknown option: $a"; exit 1 ;;
  esac
done

say() { printf '\033[36m==> %s\033[0m\n' "$1"; }
fail() { printf '\033[31mXX  %s\033[0m\n' "$1"; exit 1; }

command -v node >/dev/null || fail "Node.js is not installed. Get the LTS version from https://nodejs.org"
[ "$(node -v | sed 's/v//' | cut -d. -f1)" -ge 20 ] || fail "Node.js 20+ is required (you have $(node -v))."
if [ "$MOCK" -eq 0 ]; then
  command -v dotnet >/dev/null || fail ".NET SDK is not installed. Get .NET 10 from https://dotnet.microsoft.com/download/dotnet/10.0"
  dotnet --list-sdks | grep -q '^10\.' || fail ".NET 10 SDK is required: https://dotnet.microsoft.com/download/dotnet/10.0"
fi

cd "$WEB"
if [ ! -d node_modules ]; then
  say "Installing frontend packages (first run only)..."
  npm ci --no-audit --no-fund
fi

if [ "$MOCK" -eq 1 ]; then
  say "Starting frontend with demo data -> http://localhost:5173"
  echo "    Demo login: jack@northgate.io / northgate-vault-2026  (Ctrl+C to stop)"
  VITE_USE_MOCKS=true exec npx vite --port 5173 --open
fi

WWW="$API/wwwroot"
STAMP="$WWW/.build-stamp"
if [ "$REBUILD" -eq 1 ] || [ ! -f "$STAMP" ] || [ -n "$(find src public index.html package.json -newer "$STAMP" -type f 2>/dev/null | head -n 1)" ]; then
  say "Building the frontend..."
  VITE_USE_MOCKS=false npx vite build
  rm -f dist/mockServiceWorker.js
  rm -rf "$WWW"
  cp -R dist "$WWW"
  date > "$STAMP"
else
  say "Frontend is up to date (use --rebuild to force)."
fi

DATA="$API/App_Data"
if [ "$RESET" -eq 1 ]; then say "Deleting local data..."; rm -rf "$DATA"; fi

export ASPNETCORE_ENVIRONMENT=Production
export ASPNETCORE_URLS="http://localhost:$PORT"
export AllowedHosts='*'
export Bootstrap__AutoProvision=true
export Bootstrap__DataDirectory="$DATA"
export Database__Provider=Auto
export Database__AutoInitialize=true
export Storage__Provider=FileSystem
export Storage__Endpoint=local
export Storage__PublicEndpoint=same-origin
export Smtp__Host=sandbox
export Demo__PublicInbox=true
export Identity__AllowSameOrigin=true
export Identity__DynamicRpId=true
export Identity__PromoteFirstVerifiedUserToAdmin=true
export PublicOrigin="http://localhost:$PORT"
export Identity__PublicOrigin="http://localhost:$PORT"

say "Starting VaultShare -> http://localhost:$PORT"
echo "    First account you create becomes the admin. Verification codes show on screen (no email needed)."
echo "    Press Ctrl+C to stop."
exec dotnet run --project "$API" -c Release
