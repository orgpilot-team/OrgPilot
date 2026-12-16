param(
    [Parameter(Mandatory)][ValidateSet('S1','S2','S3','Original')][string]$State,
    [switch]$Live,
    [switch]$Fresh
)
$ErrorActionPreference = 'Stop'
if ($Fresh -and $State -ne 'S1') { throw 'Use -Fresh only with S1.' }
if ($Live -and $State -notin 'S2','S3') { throw 'Use -Live with S2 or S3.' }
$archive = if ($Fresh) { 'true' } else { 'false' }
$base = '7d81a8ea96f880f550f600ce52d4a16753ff7dbffd5064751dde36e7b38dd852'
$analytics = '7071df4d0822799caa05d191173ed5de20fda6ea506efff3be47c19de34f86ff'
$day = if ($State -eq 'S3') { 72 } else { 61 }
$source = if ($day -eq 72) { $analytics } else { $base }
$scene = if ($State -eq 'Original') { 'original' } elseif ($State -eq 'S1' -or $Live) { 'live' } else { 'prepared' }
$sql = @"
WITH selection AS (
INSERT INTO decision_follow_up.demo_selection(base_replay,base_drop,selected_replay,selected_drop,scene)
SELECT '$base',61,'$source',$day,'$scene'
WHERE EXISTS (SELECT 1 FROM run_control.runs r JOIN run_control.jobs j ON j.run_id=r.id
    JOIN scoped_evidence.projections p ON p.snapshot_id=j.result
    WHERE r.replay_id='$source' AND r.drop_day=$day AND r.state='succeeded' AND j.stage='snapshot'
    AND j.state='succeeded' AND p.cutoff=DATE '2026-09-21'+($day-61))
AND (SELECT count(*) FROM (
    SELECT r.drop_day FROM run_control.runs r JOIN run_control.jobs j ON j.run_id=r.id
    WHERE r.replay_id IN ('$base','$analytics') AND r.drop_day BETWEEN 0 AND 61 AND j.stage='snapshot'
    GROUP BY r.drop_day HAVING count(*)=2 AND count(DISTINCT j.result)=1
) shared)=62
AND ('$scene' <> 'prepared' OR EXISTS (
    SELECT 1 FROM decision_follow_up.weekly_acceptances a
    JOIN decision_follow_up.weekly_progress g USING (assignment_id)
    WHERE a.replay_id='$base' AND a.scene='prepared' AND a.manager_id='M01' AND a.owner_id='M04'
    AND a.confirmed_at IS NOT NULL AND g.stage='executed' AND g.reported_by=a.owner_id
    AND g.business_day=a.decision_day AND a.decision_day=DATE '2026-09-22'
    AND g.snapshot_id=a.snapshot_id))
ON CONFLICT(base_replay) DO UPDATE SET selected_replay=excluded.selected_replay,
    selected_drop=excluded.selected_drop,scene=excluded.scene
RETURNING selected_drop,scene
), archived AS (
    UPDATE decision_follow_up.weekly_acceptances SET scene='archive-'||txid_current()::text
    WHERE $archive AND scene='live' AND replay_id='$base' AND EXISTS (SELECT 1 FROM selection)
)
SELECT selected_drop,scene FROM selection;
"@
$answer = $sql | docker exec -i orgpilot-postgresql-1 psql -v ON_ERROR_STOP=1 -U orgpilot_admin -d orgpilot -Atq
if ($LASTEXITCODE -ne 0 -or $answer -ne "$day|$scene") { throw 'Snapshot is unavailable. Check replay receipts.' }
Write-Output "DIDRAH $State / $scene / drop $day. Refresh the application in both browser profiles."
