#requires -Version 7.0
param([Parameter(Mandatory)][string]$ExportPath,[Parameter(Mandatory)][string]$TrustedPublicKeyPath)
$ErrorActionPreference = 'Stop'

# Match browser JSON.stringify rather than the escaping chosen for the transport JSON.
function ConvertTo-AuditJsonString([string]$Value) {
    $result = [Text.StringBuilder]::new().Append('"')
    for ($index = 0; $index -lt $Value.Length; $index++) {
        $character = $Value[$index]
        switch ([int]$character) {
            34 { [void]$result.Append('\"') }
            92 { [void]$result.Append('\\') }
            8 { [void]$result.Append('\b') }
            12 { [void]$result.Append('\f') }
            10 { [void]$result.Append('\n') }
            13 { [void]$result.Append('\r') }
            9 { [void]$result.Append('\t') }
            default {
                if ([char]::IsHighSurrogate($character) -and $index + 1 -lt $Value.Length -and [char]::IsLowSurrogate($Value[$index + 1])) {
                    [void]$result.Append($character).Append($Value[++$index])
                } elseif ([int]$character -lt 32 -or [char]::IsSurrogate($character)) {
                    [void]$result.Append('\u').Append(([int]$character).ToString('x4', [Globalization.CultureInfo]::InvariantCulture))
                } else { [void]$result.Append($character) }
            }
        }
    }
    return $result.Append('"').ToString()
}

$export = Get-Content -Raw -LiteralPath $ExportPath | ConvertFrom-Json
if ($export.signingVersion -ne 1) { throw 'Unsupported audit export signing version.' }
$rsa = [Security.Cryptography.RSA]::Create()
$rsa.ImportFromPem([IO.File]::ReadAllText((Resolve-Path -LiteralPath $TrustedPublicKeyPath)))
$signature = [Convert]::FromBase64String($export.signature)
$payload = [Convert]::FromBase64String($export.signedPayload)
if (!$rsa.VerifyData($payload,$signature,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pss)) { throw 'Signature does not match the trusted key.' }
$signed = [System.Text.Json.JsonDocument]::Parse([Text.Encoding]::UTF8.GetString($payload))
$previous = '0' * 64
$sequence = 0L
foreach ($entry in ($signed.RootElement.GetProperty('entries').EnumerateArray() | Sort-Object { $_.GetProperty('seq').GetInt64() })) {
    $sequence++
    if ($entry.GetProperty('seq').GetInt64() -ne $sequence -or $entry.GetProperty('prevHash').GetString() -ne $previous) { throw "Chain discontinuity at sequence $sequence. A filtered extract cannot prove full continuity." }
    $timestamp = $entry.GetProperty('timestamp').GetString()
    if ($timestamp -notmatch '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$') { throw "Noncanonical UTC timestamp at sequence $sequence." }
    $actor = $entry.GetProperty('actorId')
    $actorJson = if ($actor.ValueKind -eq [Text.Json.JsonValueKind]::Null) { 'null' } else { ConvertTo-AuditJsonString ([Guid]::Parse($actor.GetString()).ToString('D')) }
    $canonical = '{"seq":' + $sequence.ToString([Globalization.CultureInfo]::InvariantCulture) + ',"timestamp":' + (ConvertTo-AuditJsonString $timestamp) + ',"actorId":' + $actorJson + ',"action":' + (ConvertTo-AuditJsonString $entry.GetProperty('action').GetString()) + ',"resourceId":' + (ConvertTo-AuditJsonString ([Guid]::Parse($entry.GetProperty('resourceId').GetString()).ToString('D'))) + '}'
    [byte[]]$bytes = [Convert]::FromHexString($previous) + [Text.Encoding]::UTF8.GetBytes($canonical)
    $computed = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()
    if ($computed -ne $entry.GetProperty('hash').GetString()) { throw "Hash mismatch at sequence $sequence." }
    $previous = $computed
}
Write-Output "Trusted signature and $sequence signed chain entries verified. Use signedPayload as the authenticated export content."
$rsa.Dispose()
$signed.Dispose()
