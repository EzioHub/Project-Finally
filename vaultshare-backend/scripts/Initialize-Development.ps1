#requires -Version 7.4
param([string]$InitialAdminEmail = 'admin@vaultshare.local')
$ErrorActionPreference = 'Stop'
$backendRoot = Split-Path $PSScriptRoot -Parent
$secretsPath = Join-Path $backendRoot 'secrets'
$configurationPaths = @(
    (Join-Path $backendRoot '.env'),
    (Join-Path $backendRoot 'src/VaultShare.Api/appsettings.Local.json'),
    (Join-Path $secretsPath 'auth.pem'), (Join-Path $secretsPath 'auth-public.pem'),
    (Join-Path $secretsPath 'audit.pem'), (Join-Path $secretsPath 'audit-public.pem'),
    (Join-Path $secretsPath 'localhost.crt'), (Join-Path $secretsPath 'localhost.key'),
    (Join-Path $secretsPath 'protection.pfx')
)
if ($configurationPaths | Where-Object { Test-Path -LiteralPath $_ }) {
    throw 'Configuration or key material already exists. Existing keys will not be overwritten; use the existing deployment configuration.'
}
$parsedAddress = $null
if ($InitialAdminEmail -match '[\r\n]' -or ![Net.Mail.MailAddress]::TryCreate($InitialAdminEmail, [ref]$parsedAddress) -or $parsedAddress.Address -ne $InitialAdminEmail.Trim()) {
    throw 'InitialAdminEmail must be one valid email address.'
}
$InitialAdminEmail = $InitialAdminEmail.Trim().ToLowerInvariant()
New-Item -ItemType Directory -Path $secretsPath,(Join-Path $secretsPath 'data-protection'),(Join-Path $backendRoot 'anchors') -Force | Out-Null
if (!$IsWindows) {
    & chmod 700 $secretsPath (Join-Path $secretsPath 'data-protection') (Join-Path $backendRoot 'anchors')
    if ($LASTEXITCODE -ne 0) { throw 'Could not restrict development secret directories.' }
}
function New-Secret { [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(36)) }
$sqlPassword = 'Vs1!' + (New-Secret)
$appDbPassword = 'Vs1!' + (New-Secret)
$localUid = if ($IsWindows) { '1000' } else { & id -u }
$localGid = if ($IsWindows) { '1000' } else { & id -g }
$storageAccess = 'vs' + [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(12)).ToLowerInvariant()
$storageSecret = New-Secret
$preloginSecret = New-Secret
$certPassword = New-Secret
foreach ($purpose in @('auth','audit')) {
    $rsa = [Security.Cryptography.RSA]::Create(4096)
    [IO.File]::WriteAllText((Join-Path $secretsPath "$purpose.pem"), $rsa.ExportPkcs8PrivateKeyPem())
    [IO.File]::WriteAllText((Join-Path $secretsPath "$purpose-public.pem"), $rsa.ExportSubjectPublicKeyInfoPem())
    $rsa.Dispose()
}
$tlsKey = [Security.Cryptography.RSA]::Create(3072)
$request = [Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=localhost', $tlsKey, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
$san = [Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
$san.AddDnsName('localhost'); $san.AddIpAddress([Net.IPAddress]::Loopback)
$request.CertificateExtensions.Add($san.Build())
$cert = $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddDays(-1), [DateTimeOffset]::UtcNow.AddYears(1))
[IO.File]::WriteAllText((Join-Path $secretsPath 'localhost.crt'), $cert.ExportCertificatePem())
[IO.File]::WriteAllText((Join-Path $secretsPath 'localhost.key'), $tlsKey.ExportPkcs8PrivateKeyPem())
$cert.Dispose(); $tlsKey.Dispose()
$protectionKey = [Security.Cryptography.RSA]::Create(3072)
$protectionRequest = [Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=VaultShare data protection', $protectionKey, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
$protectionCert = $protectionRequest.CreateSelfSigned([DateTimeOffset]::UtcNow.AddDays(-1), [DateTimeOffset]::UtcNow.AddYears(5))
[IO.File]::WriteAllBytes((Join-Path $secretsPath 'protection.pfx'), $protectionCert.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $certPassword))
$protectionCert.Dispose(); $protectionKey.Dispose()
$envText = @"
SQL_PASSWORD=$sqlPassword
APP_DB_PASSWORD=$appDbPassword
LOCAL_UID=$localUid
LOCAL_GID=$localGid
STORAGE_ACCESS_KEY=$storageAccess
STORAGE_SECRET_KEY=$storageSecret
PRELOGIN_SECRET=$preloginSecret
CERT_PASSWORD=$certPassword
INITIAL_ADMIN_EMAIL=$InitialAdminEmail
"@
[IO.File]::WriteAllText((Join-Path $backendRoot '.env'), $envText)
$settings = @{
    ConnectionStrings = @{VaultShare="Server=localhost,1433;Database=VaultShare;User Id=vaultshare_app;Password=$appDbPassword;Encrypt=true;TrustServerCertificate=true"}
    Identity = @{SigningKeyPemPath=(Join-Path $secretsPath 'auth.pem');PreloginSecret=$preloginSecret;InitialAdminEmail=$InitialAdminEmail;PublicOrigin='http://localhost:5173'}
    PublicOrigin = 'http://localhost:5173'
    Storage = @{AccessKey=$storageAccess;SecretKey=$storageSecret;PublicEndpoint='http://localhost:9000'}
    Audit = @{SigningKeyPath=(Join-Path $secretsPath 'audit.pem');AnchorDirectory=(Join-Path $backendRoot 'anchors')}
    DataProtection = @{Directory=(Join-Path $secretsPath 'data-protection');CertificatePath=(Join-Path $secretsPath 'protection.pfx');CertificatePassword=$certPassword}
}
[IO.File]::WriteAllText((Join-Path $backendRoot 'src/VaultShare.Api/appsettings.Local.json'), ($settings | ConvertTo-Json -Depth 6))
if (!$IsWindows) {
    & chmod 700 $secretsPath (Join-Path $secretsPath 'data-protection') (Join-Path $backendRoot 'anchors')
    if ($LASTEXITCODE -ne 0) { throw 'Could not restrict development secret directories.' }
    & chmod 600 @configurationPaths
    if ($LASTEXITCODE -ne 0) { throw 'Could not restrict development configuration and key files.' }
}
Write-Output 'Development keys and configuration created. Start with docker compose up --build. Sign up using the configured administrator email and read verification mail at http://localhost:8025.'
