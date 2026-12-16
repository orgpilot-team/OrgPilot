$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
$compose = @('compose','--env-file','.env.arka/compose.env')
$name = 'didrah-limited-api'
try {
    $key = $env:ORGPILOT_REPLAY_CONTROL_KEY
    if (!$key) {
        $key = (Get-Content .env.arka/compose.env | Where-Object { $_ -match '^ORGPILOT_REPLAY_CONTROL_KEY=' } |
            Select-Object -First 1) -replace '^ORGPILOT_REPLAY_CONTROL_KEY=',''
    }
    $mac = [Security.Cryptography.HMACSHA256]::new([Convert]::FromBase64String($key.Trim('"',"'")))
    # Use the repository bytes (LF) that produced the original replay. Leave the Windows checkout intact.
    $root = Join-Path $PSScriptRoot '.local/replay-inputs'
    New-Item -ItemType Directory -Force -Path $root | Out-Null
    git -c core.autocrlf=false archive --format=tar --output="$root/inputs.tar" HEAD docs/arka_dataset deploy/replay-command-grants.json
    if ($LASTEXITCODE -ne 0) { throw 'Cannot export replay inputs.' }
    tar -xf "$root/inputs.tar" -C $root
    if ($LASTEXITCODE -ne 0) { throw 'Cannot read replay inputs.' }
    # The day 61 receipt uses CRLF for monthly targets.
    $targets = 'docs/arka_dataset/config/monthly_targets.csv'
    if ((Get-FileHash $targets).Hash -ne '8ebe72b159e9d516d31e0953f3b03d916bde3528b107780b878808c110816019') {
        throw 'Monthly targets do not match the baseline.'
    }
    Copy-Item -LiteralPath $targets -Destination "$root/$targets" -Force
    $container = docker @compose run --rm -d --no-deps --name $name -v "${root}:/pinned:ro" -e DATA_DIR=/pinned/docs/arka_dataset -e Replay__CommandProfile=/pinned/deploy/replay-command-grants.json -e AgentReports__Enabled=false -e AgentReports__ModelEnabled=false -e AgentReports__RecoveryEnabled=false -p 127.0.0.1:15983:8080 backend-api
    if ($LASTEXITCODE -ne 0) { throw 'Cannot start the isolated replay API.' }
    try {
        for ($i=0; $i -lt 60; $i++) {
            $health = docker inspect --format '{{.State.Health.Status}}' $name
            if ($health -eq 'healthy') { break }
            if ($LASTEXITCODE -ne 0) { throw 'Replay API stopped.' }
            Start-Sleep 1
        }
        if ($health -ne 'healthy') { throw 'Replay API did not become ready.' }
        $stamp = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
        $bytes = [Text.Encoding]::UTF8.GetBytes("orgpilot-replay-v1`nGET`n/internal/replay/calendar`n$stamp")
        $hash = [BitConverter]::ToString($mac.ComputeHash($bytes)).Replace('-','').ToLowerInvariant()
        $calendar = Invoke-RestMethod -Uri http://127.0.0.1:15983/internal/replay/calendar -Headers @{'X-OrgPilot-Replay'="$stamp.$hash"}
        $calendar | Format-List replayId,firstBusinessDay,lastDropDay
        if ($calendar.replayId -ne '7071df4d0822799caa05d191173ed5de20fda6ea506efff3be47c19de34f86ff' -or
            ([DateTime]$calendar.firstBusinessDay).AddDays(71).ToString('yyyy-MM-dd') -ne '2026-10-02' -or
            $calendar.lastDropDay -lt 72) { throw 'Unexpected analytics replay or calendar.' }
        docker @compose run --rm -T --no-deps -e Backend__BaseUrl=http://didrah-limited-api:8080 scheduler-replay --replay 62 72
        if ($LASTEXITCODE -ne 0) { throw 'Replay failed. Check the last completed drop before retrying.' }
    } finally { docker stop $container | Out-Null }
} finally { Pop-Location }
