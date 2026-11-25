#requires -Version 7.0
param([string]$OpenApiUrl, [string]$OpenApiPath)
$ErrorActionPreference = 'Stop'
$backendRoot = Split-Path $PSScriptRoot -Parent
$docs = Join-Path $backendRoot 'docs'
New-Item -ItemType Directory -Path $docs -Force | Out-Null
if ($OpenApiUrl) {
    $document = Invoke-RestMethod $OpenApiUrl
    $document | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath (Join-Path $docs 'openapi.json')
} else {
    if (!$OpenApiPath) { $OpenApiPath = Join-Path $docs 'openapi.json' }
    $document = Get-Content -Raw -LiteralPath $OpenApiPath | ConvertFrom-Json
}
function Normalize-Route([string]$route) {
    $route = $route -replace ':\w+', '{}' -replace '\{[^}]+\}', '{}'
    return $route
}
$routes = @{}
foreach ($path in $document.paths.PSObject.Properties) {
    foreach ($operation in $path.Value.PSObject.Properties | Where-Object Name -in @('get','post','put','patch','delete')) {
        $key = $operation.Name.ToUpperInvariant() + ' ' + (Normalize-Route $path.Name)
        $routes[$key] = $operation.Name.ToUpperInvariant() + ' ' + $path.Name
    }
}
$frontend = Join-Path (Split-Path $backendRoot -Parent) 'vaultshare-web-main/src/mocks/handlers'
$coverage = foreach ($source in Get-ChildItem -LiteralPath $frontend -Filter '*.ts') {
    foreach ($match in [regex]::Matches((Get-Content -Raw -LiteralPath $source.FullName), 'http\.(get|post|put|patch|delete)\(`\$\{API\}([^`]+)`')) {
        $method = $match.Groups[1].Value.ToUpperInvariant()
        $path = '/api/v1' + $match.Groups[2].Value
        $key = $method + ' ' + (Normalize-Route $path)
        [ordered]@{ source=$source.Name; contract="$method $path"; implementation=$routes[$key]; covered=$routes.ContainsKey($key) }
    }
}
$manifest = [ordered]@{ contractRoutes=@($coverage).Count; implementedOperations=$routes.Count; missing=@($coverage | Where-Object { !$_.covered }); routes=@($coverage | Sort-Object contract); additions=@($routes.Values | Where-Object { (Normalize-Route $_) -notin @($coverage | ForEach-Object { Normalize-Route $_.contract }) } | Sort-Object) }
$manifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $docs 'route-manifest.json')
Write-Output "$($manifest.contractRoutes) current frontend routes checked; $($manifest.missing.Count) missing; $($manifest.implementedOperations) total OpenAPI operations."
if ($manifest.missing.Count -gt 0) { $manifest.missing | ConvertTo-Json; throw 'API contract coverage is incomplete.' }
