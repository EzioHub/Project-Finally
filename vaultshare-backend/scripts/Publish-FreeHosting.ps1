param(
    [string]$OutputDir = "",
    [string]$SmtpHost = $env:VAULTSHARE_SMTP_HOST,
    [int]$SmtpPort = $(if ($env:VAULTSHARE_SMTP_PORT) { [int]$env:VAULTSHARE_SMTP_PORT } else { 587 }),
    [string]$SmtpSecurity = $(if ($env:VAULTSHARE_SMTP_SECURITY) { $env:VAULTSHARE_SMTP_SECURITY } else { "StartTls" }),
    [string]$SmtpUsername = $env:VAULTSHARE_SMTP_USERNAME,
    [string]$SmtpPassword = $env:VAULTSHARE_SMTP_PASSWORD,
    [string]$SmtpFrom = $env:VAULTSHARE_SMTP_FROM
)
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot 'deploy'
}
$dotnetExe = Join-Path $repoRoot '.tools\dotnet\dotnet.exe'
if (!(Test-Path -LiteralPath $dotnetExe)) { $dotnetExe = 'dotnet' }

$webRoot = Join-Path $repoRoot 'vaultshare-web-main'
$apiProj = Join-Path $repoRoot 'vaultshare-backend\src\VaultShare.Api\VaultShare.Api.csproj'

Write-Host "1/4 Building React SPA production bundle (VITE_USE_MOCKS=false)..."
Push-Location $webRoot
try {
    $env:VITE_USE_MOCKS = 'false'
    & npm.cmd run build
    if ($LASTEXITCODE -ne 0) { throw "Frontend production build failed." }
    $mockWorker = Join-Path $webRoot 'dist\mockServiceWorker.js'
    if (Test-Path -LiteralPath $mockWorker) { Remove-Item -LiteralPath $mockWorker -Force }
}
finally {
    Pop-Location
}

$useRealSmtp = -not [string]::IsNullOrWhiteSpace($SmtpHost)
$smtpBlock = if ($useRealSmtp) {
    @{
        Host = $SmtpHost
        Port = $SmtpPort
        Security = $SmtpSecurity
        Username = $SmtpUsername
        Password = $SmtpPassword
        From = $(if ($SmtpFrom) { $SmtpFrom } else { "VaultShare <$SmtpUsername>" })
    }
} else {
    @{ Host = "sandbox" }
}

$prodSettingsObj = [ordered]@{
    AllowedHosts = "*"
    Bootstrap = [ordered]@{
        AutoProvision = $true
        DataDirectory = "App_Data"
        TrustProxyHeaders = $true
    }
    Database = [ordered]@{
        Provider = "Auto"
        AutoInitialize = $true
    }
    Storage = [ordered]@{
        Provider = "FileSystem"
        Endpoint = "local"
        PublicEndpoint = "same-origin"
        LocalDirectory = "App_Data/storage"
    }
    Smtp = $smtpBlock
    Demo = [ordered]@{
        PublicInbox = (-not $useRealSmtp)
    }
    Identity = [ordered]@{
        AllowSameOrigin = $true
        DynamicRpId = $true
        PromoteFirstVerifiedUserToAdmin = $true
    }
    Workers = [ordered]@{
        Enabled = $true
    }
}
$prodSettingsJson = $prodSettingsObj | ConvertTo-Json -Depth 6

function Write-IisWebConfig([string]$PublishFolder, [string]$ProcessPath, [string]$Arguments) {
    $xml = @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <location path="." inheritInChildApplications="false">
    <system.webServer>
      <security>
        <requestFiltering>
          <requestLimits maxAllowedContentLength="33554432" />
        </requestFiltering>
      </security>
      <handlers>
        <add name="aspNetCore" path="*" verb="*" modules="AspNetCoreModuleV2" resourceType="Unspecified" />
      </handlers>
      <aspNetCore processPath="$ProcessPath" arguments="$Arguments" stdoutLogEnabled="false" stdoutLogFile=".\App_Data\logs\stdout" hostingModel="OutOfProcess">
        <environmentVariables>
          <environmentVariable name="ASPNETCORE_ENVIRONMENT" value="Production" />
        </environmentVariables>
      </aspNetCore>
    </system.webServer>
  </location>
</configuration>
"@
    [IO.File]::WriteAllText((Join-Path $PublishFolder 'web.config'), $xml, [Text.UTF8Encoding]::new($false))
}

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
$portableDir = Join-Path $OutputDir 'portable-net10'
$selfContainedDir = Join-Path $OutputDir 'selfcontained-win-x86'
if (Test-Path -LiteralPath $portableDir) { Remove-Item -LiteralPath $portableDir -Recurse -Force }
if (Test-Path -LiteralPath $selfContainedDir) { Remove-Item -LiteralPath $selfContainedDir -Recurse -Force }

Write-Host "2/4 Publishing Framework-Dependent .NET 10 bundle (MonsterASP.NET / Azure / Linux)..."
& $dotnetExe publish $apiProj -c Release -o $portableDir /p:DebugType=None /p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw "Portable dotnet publish failed." }
New-Item -ItemType Directory -Path (Join-Path $portableDir 'wwwroot'), (Join-Path $portableDir 'App_Data\logs') -Force | Out-Null
Copy-Item -Path (Join-Path $webRoot 'dist\*') -Destination (Join-Path $portableDir 'wwwroot') -Recurse -Force
[IO.File]::WriteAllText((Join-Path $portableDir 'appsettings.Production.json'), $prodSettingsJson, [Text.UTF8Encoding]::new($false))
Write-IisWebConfig -PublishFolder $portableDir -ProcessPath 'dotnet' -Arguments '.\VaultShare.Api.dll'

Write-Host "3/4 Publishing Self-Contained win-x86 bundle (runs on ANY Windows IIS Free Host without .NET 10 installed)..."
& $dotnetExe publish $apiProj -c Release -r win-x86 --self-contained true -o $selfContainedDir /p:DebugType=None /p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw "Self-contained win-x86 publish failed." }
New-Item -ItemType Directory -Path (Join-Path $selfContainedDir 'wwwroot'), (Join-Path $selfContainedDir 'App_Data\logs') -Force | Out-Null
Copy-Item -Path (Join-Path $webRoot 'dist\*') -Destination (Join-Path $selfContainedDir 'wwwroot') -Recurse -Force
[IO.File]::WriteAllText((Join-Path $selfContainedDir 'appsettings.Production.json'), $prodSettingsJson, [Text.UTF8Encoding]::new($false))
Write-IisWebConfig -PublishFolder $selfContainedDir -ProcessPath '.\VaultShare.Api.exe' -Arguments ''

Write-Host "4/4 Stripping native debug symbols (.pdb) & unused exotic architectures and creating ZIP archives..."
Get-ChildItem -Path $portableDir, $selfContainedDir -Recurse -Filter "*.pdb" -File -ErrorAction SilentlyContinue | Remove-Item -Force
$keepRuntimes = @('win', 'win-x86', 'win-x64', 'linux-x64', 'unix')
$runtimesPath = Join-Path $portableDir 'runtimes'
if (Test-Path -LiteralPath $runtimesPath) {
    Get-ChildItem -LiteralPath $runtimesPath -Directory | Where-Object { $_.Name -notin $keepRuntimes } | Remove-Item -Recurse -Force
}
$portableZip = Join-Path $OutputDir 'VaultShare-FreeHost-Portable.zip'
$selfContainedZip = Join-Path $OutputDir 'VaultShare-FreeHost-SelfContained-win-x86.zip'
if (Test-Path -LiteralPath $portableZip) { Remove-Item -LiteralPath $portableZip -Force }
if (Test-Path -LiteralPath $selfContainedZip) { Remove-Item -LiteralPath $selfContainedZip -Force }
Compress-Archive -Path (Join-Path $portableDir '*') -DestinationPath $portableZip -CompressionLevel Optimal
Compress-Archive -Path (Join-Path $selfContainedDir '*') -DestinationPath $selfContainedZip -CompressionLevel Optimal

Write-Host "Done! Created:"
Get-Item $portableZip, $selfContainedZip | Select-Object FullName, Length
