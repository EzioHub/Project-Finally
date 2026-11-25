<#
  VaultShare - run the whole project locally with one command (Windows).

  Needs: .NET 10 SDK  +  Node.js 20 or newer.  Nothing else (no Docker, no SQL Server).

    .\run.ps1            full app (real backend, SQLite + local file storage) -> http://localhost:8080
    .\run.ps1 -Mock      frontend only with fake demo data, no backend needed  -> http://localhost:5173
    .\run.ps1 -Rebuild   force a fresh frontend build before starting
    .\run.ps1 -Reset     delete local data (accounts, files) and start clean

  Local data lives in vaultshare-backend/src/VaultShare.Api/App_Data (ignored by git).
#>
param(
    [switch]$Mock,
    [switch]$Rebuild,
    [switch]$Reset,
    [switch]$NoBrowser,
    [int]$Port = 8080
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$web = Join-Path $root 'vaultshare-web-main'
$api = Join-Path $root 'vaultshare-backend/src/VaultShare.Api'

function Say($text, $color = 'Cyan') { Write-Host "==> $text" -ForegroundColor $color }
function Fail($text) { Write-Host "XX  $text" -ForegroundColor Red; exit 1 }

# ---- prerequisites ---------------------------------------------------------
if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
    Fail 'Node.js is not installed. Get the LTS version from https://nodejs.org then open a new terminal.'
}
$nodeMajor = [int]((node -v).TrimStart('v').Split('.')[0])
if ($nodeMajor -lt 20) { Fail "Node.js 20+ is required (you have $(node -v)). Update from https://nodejs.org" }

if (-not $Mock) {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        Fail '.NET SDK is not installed. Get .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0 then open a new terminal.'
    }
    if (-not ((dotnet --list-sdks) -match '^10\.')) {
        Fail '.NET 10 SDK is required. Get it from https://dotnet.microsoft.com/download/dotnet/10.0'
    }
}

# ---- frontend dependencies -------------------------------------------------
Push-Location $web
try {
    if (-not (Test-Path 'node_modules')) {
        Say 'Installing frontend packages (first run only)...'
        npm ci --no-audit --no-fund
        if ($LASTEXITCODE -ne 0) { Fail 'npm ci failed.' }
    }

    if ($Mock) {
        Say "Starting frontend with demo data -> http://localhost:5173" 'Green'
        Write-Host '    Demo login: jack@northgate.io / northgate-vault-2026  (Ctrl+C to stop)'
        $env:VITE_USE_MOCKS = 'true'
        if ($NoBrowser) { npx vite --port 5173 } else { npx vite --port 5173 --open }
        exit $LASTEXITCODE
    }

    # ---- build the frontend into the API's wwwroot -------------------------
    $wwwroot = Join-Path $api 'wwwroot'
    $stamp = Join-Path $wwwroot '.build-stamp'
    $latestSource = (Get-ChildItem 'src', 'public', 'index.html', 'package.json' -Recurse -File |
        Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).LastWriteTimeUtc
    $needBuild = $Rebuild -or -not (Test-Path $stamp) -or ((Get-Item $stamp).LastWriteTimeUtc -lt $latestSource)

    if ($needBuild) {
        Say 'Building the frontend...'
        $env:VITE_USE_MOCKS = 'false'
        npx vite build
        if ($LASTEXITCODE -ne 0) { Fail 'Frontend build failed.' }
        Remove-Item 'dist/mockServiceWorker.js' -ErrorAction SilentlyContinue
        if (Test-Path $wwwroot) { Remove-Item $wwwroot -Recurse -Force }
        Copy-Item 'dist' $wwwroot -Recurse
        Set-Content $stamp (Get-Date -Format o)
    } else {
        Say 'Frontend is up to date (use -Rebuild to force).'
    }
} finally {
    Pop-Location
}

# ---- backend -----------------------------------------------------------------
$dataDir = Join-Path $api 'App_Data'
if ($Reset -and (Test-Path $dataDir)) {
    Say 'Deleting local data...' 'Yellow'
    Remove-Item $dataDir -Recurse -Force
}

# same settings as the single-container deployment, bound to localhost
$env:ASPNETCORE_ENVIRONMENT = 'Production'
$env:ASPNETCORE_URLS = "http://localhost:$Port"
$env:AllowedHosts = '*'
$env:Bootstrap__AutoProvision = 'true'
$env:Bootstrap__DataDirectory = $dataDir
$env:Database__Provider = 'Auto'
$env:Database__AutoInitialize = 'true'
$env:Storage__Provider = 'FileSystem'
$env:Storage__Endpoint = 'local'
$env:Storage__PublicEndpoint = 'same-origin'
$env:Smtp__Host = 'sandbox'
$env:Demo__PublicInbox = 'true'
$env:Identity__AllowSameOrigin = 'true'
$env:Identity__DynamicRpId = 'true'
$env:Identity__PromoteFirstVerifiedUserToAdmin = 'true'
$env:PublicOrigin = "http://localhost:$Port"
$env:Identity__PublicOrigin = "http://localhost:$Port"

Say "Starting VaultShare -> http://localhost:$Port" 'Green'
Write-Host '    First account you create becomes the admin. Verification codes show on screen (no email needed).'
Write-Host '    Press Ctrl+C to stop.'
if (-not $NoBrowser) { Start-Job -ScriptBlock { param($u) Start-Sleep 8; Start-Process $u } -ArgumentList "http://localhost:$Port" | Out-Null }
dotnet run --project $api -c Release
