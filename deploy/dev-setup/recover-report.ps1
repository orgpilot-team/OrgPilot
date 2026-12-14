#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{64}$')][string]$ReplayId,
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9_-]{1,100}$')][string]$Manager,
    [Parameter(Mandatory)][ValidateSet('original', 'restated')][string]$Kind,
    [Parameter(Mandatory)][ValidateRange(0, 2147483647)][int]$FirstDrop,
    [Parameter(Mandatory)][ValidateRange(0, 2147483647)][int]$LastDrop,
    [switch]$Preview,
    [ValidateRange(1, 10000)][int]$ExpectedPerDrop,
    [string]$PreviewDirectory = (Join-Path $PSScriptRoot '../../output/report-recovery-preview'),
    [ValidateRange(1, 65535)][int]$ApiPort = 15080,
    [string]$EnvFile = (Join-Path $PSScriptRoot '../../.env.arka/compose.env')
)

$ErrorActionPreference = 'Stop'
if ($FirstDrop -gt $LastDrop) {
    throw 'FirstDrop must be at most LastDrop.'
}

$controlLine = Get-Content -LiteralPath $EnvFile |
    Where-Object { $_ -match '^ORGPILOT_REPLAY_CONTROL_KEY=' } | Select-Object -First 1
if (-not $controlLine) {
    throw 'The local Compose env file does not contain ORGPILOT_REPLAY_CONTROL_KEY.'
}

if ($Preview) {
    New-Item -ItemType Directory -Force -Path $PreviewDirectory | Out-Null
}
$operation = if ($Preview) { 'preview' } else { 'recover' }

$encodedKey = ($controlLine -split '=', 2)[1].Trim().Trim('"').Trim("'")
$hmac = [System.Security.Cryptography.HMACSHA256]::new([Convert]::FromBase64String($encodedKey))
try {
    foreach ($drop in $FirstDrop..$LastDrop) {
        $path = "/internal/replay/$ReplayId/reports/$drop/$operation/$Manager/$Kind"
        $stamp = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
        $message = @('orgpilot-replay-v1', 'POST', $path, $stamp) -join [char]10
        $signature = [Convert]::ToHexString($hmac.ComputeHash([Text.Encoding]::UTF8.GetBytes($message))).ToLowerInvariant()
        $response = Invoke-WebRequest -Uri ("http://localhost:${ApiPort}" + $path) -Method Post `
            -Headers @{ 'X-OrgPilot-Replay' = "$stamp.$signature" } -TimeoutSec 100 `
            -MaximumRedirection 0 -SkipHttpErrorCheck
        if ([int]$response.StatusCode -ne 200) {
            throw "Report $operation for drop $drop returned HTTP $($response.StatusCode). See the backend-api logs."
        }

        if ($Preview) {
            $file = Join-Path $PreviewDirectory "$ReplayId-$Manager-$Kind-drop-$drop.json"
            Set-Content -LiteralPath $file -Value $response.Content -Encoding utf8
        }

        $versions = ConvertFrom-Json -InputObject $response.Content -NoEnumerate
        if ($PSBoundParameters.ContainsKey('ExpectedPerDrop') -and $versions.Count -ne $ExpectedPerDrop) {
            throw "Drop $drop returned $($versions.Count) eligible reports; expected $ExpectedPerDrop."
        }
        if ($versions.Count -eq 0) {
            Write-Output "drop=$drop manager=$Manager kind=$Kind eligible-reports=0"
        }
        foreach ($version in $versions) {
            if ($Preview) {
                if ($version.status -ne 'validated') {
                    throw "Preview failed for drop $drop, report day $($version.reportDay), manager $Manager : $($version.failureCode)."
                }
                Write-Output "drop=$drop report-day=$($version.reportDay) manager=$Manager kind=$Kind status=$($version.status) preview=$file"
            }
            else {
                if ($version.status -notin @('available', 'already-published') -or -not $version.versionRef) {
                    throw "Recovery failed for drop $drop, report day $($version.reportDay), manager $Manager : $($version.failureCode)."
                }
                Write-Output "drop=$drop report-day=$($version.reportDay) manager=$Manager kind=$Kind status=$($version.status) version=$($version.versionRef)"
            }
        }
    }
}
finally {
    $hmac.Dispose()
}
