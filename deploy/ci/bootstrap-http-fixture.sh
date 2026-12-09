#!/usr/bin/env bash
set -euo pipefail
source deploy/ci/common.sh
load_env

# Only the disposable GitHub-hosted test installation is touched. Reuse the
# genuine approved organization; do not fabricate KPI rows or publish reports.
# The preceding HTTP checks exercise the completely empty analytical state.
product exec -T postgresql psql -X -q -v ON_ERROR_STOP=1 -U orgpilot_admin -d orgpilot <<'SQL'
BEGIN;
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM scoped_evidence.projections)
        OR EXISTS (SELECT 1 FROM agent_jobs.jobs)
        OR (SELECT count(*) FROM configuration.first_install WHERE completed_at IS NOT NULL) <> 1
        OR (SELECT count(*) FROM configuration.candidates) <> 1
        OR (SELECT count(*) FROM configuration.approvals) <> 1 THEN
        RAISE EXCEPTION 'HTTP admission fixture requires a completed empty disposable installation';
    END IF;
END $$;
INSERT INTO scoped_evidence.projections
    (snapshot_id, policy_version, organization_version, cutoff, organization, content_hash)
SELECT 'http-command-fixture', 'manager-read-projections-v1', c."Id",
    date '2026-11-30', c."PayloadJson"::jsonb, 'synthetic-http-admission-fixture'
FROM configuration.first_install f JOIN configuration.candidates c ON c."Id"=f.candidate_id
WHERE f.completed_at IS NOT NULL;
COMMIT;
SQL
