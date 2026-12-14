-- Local development diagnostics only. Supply the intended replay id via psql -v replay_id=...
-- Reads the pinned run lineage and publication counts, never starts jobs or writes reports.
\set ON_ERROR_STOP on
\pset pager off
BEGIN TRANSACTION READ ONLY;

SELECT drop_day, state, due_at,
       COALESCE((plan->>'RequiresManagerInteractions')::boolean,false) AS requires_interactions
FROM run_control.runs
WHERE replay_id=:'replay_id' AND drop_day BETWEEN 59 AND 61
ORDER BY drop_day;

-- Check the exact deterministic predecessor and interaction conditions for starting drop 61.
WITH expected AS (
    SELECT generate_series(0,60) AS drop_day
), eligible AS (
    SELECT r.drop_day
    FROM run_control.runs r
    JOIN run_control.jobs intake ON intake.run_id=r.id AND intake.stage='intake'
    JOIN run_control.jobs evidence ON evidence.run_id=r.id AND evidence.stage='report-evidence'
    WHERE r.replay_id=:'replay_id' AND r.drop_day BETWEEN 0 AND 60 AND r.state='succeeded'
      AND (NOT COALESCE((r.plan->>'RequiresManagerInteractions')::boolean,false)
           OR NOT EXISTS (
               SELECT 1 FROM jsonb_array_elements(r.plan->'Inputs') input
               WHERE input->>'Kind' IN ('question','upload','decision')
                 AND NOT EXISTS (
                     SELECT 1 FROM run_control.interaction_receipts receipt
                     WHERE receipt.run_id=r.id AND receipt.input_id=input->>'Id'
                       AND receipt.kind=input->>'Kind'
                       AND (receipt.state IN ('applied','exported')
                            OR (receipt.kind='question' AND receipt.state='artifact_failed')))))
)
SELECT count(*) AS expected_predecessors,
       count(e.drop_day) AS eligible_predecessors,
       COALESCE(array_agg(x.drop_day ORDER BY x.drop_day)
           FILTER (WHERE e.drop_day IS NULL),'{}') AS missing_drops
FROM expected x LEFT JOIN eligible e USING (drop_day);

SELECT v.manager_id, v.version_kind, count(*) AS versions,
       min(v.report_day) AS first_day, max(v.report_day) AS last_day,
       count(*) FILTER (WHERE v.report_day=61) AS morning_61
FROM report_analysis.published_versions v
WHERE v.replay_id=:'replay_id'
GROUP BY v.manager_id,v.version_kind
ORDER BY v.manager_id,v.version_kind;

-- Identify the original morning-61 source and any already published version.
SELECT i."ManagerId" AS manager_id, i."ReportId" AS report_id, d."SnapshotId" AS snapshot_id,
       v.version_ref, v.content_hash
FROM run_control.runs r
JOIN run_control.jobs j ON j.run_id=r.id AND j.stage='report-evidence' AND j.state='succeeded'
JOIN report_evidence.daily_results d ON d."Id"=j.result AND d."ReportDay"=61
JOIN report_evidence.internal_reports i ON i."ResultId"=d."Id"
LEFT JOIN report_analysis.published_versions v ON v.run_id=r.id AND v.report_id=i."ReportId"
WHERE r.replay_id=:'replay_id' AND r.drop_day=60
ORDER BY i."ManagerId";

SELECT j.job_type,j.state,j.failure_code,count(*) AS jobs
FROM agent_jobs.jobs j JOIN run_control.runs r ON r.id=j.run_id
WHERE r.replay_id=:'replay_id' AND r.drop_day=60
GROUP BY j.job_type,j.state,j.failure_code
ORDER BY j.job_type,j.state,j.failure_code;

SELECT count(*) AS model_calls_for_drop_60
FROM agent_jobs.model_calls c JOIN run_control.runs r ON r.id=c.run_id
WHERE r.replay_id=:'replay_id' AND r.drop_day=60;

ROLLBACK;
