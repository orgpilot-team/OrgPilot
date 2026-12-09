#!/usr/bin/env bash
set -euo pipefail
source deploy/ci/common.sh
prepare_env
load_env
trap cleanup EXIT

# Separate disposable installation: only database, migration jobs and the identity provider.
# No dataset, Web server, external tunnel or browser gateway is involved.
product config --quiet
identity config --quiet
product build database-migrate worker-database-migrate
product up -d --wait --wait-timeout 240 postgresql
product run --rm --no-deps database-migrate
product run --rm --no-deps worker-database-migrate
product exec -T postgresql psql -U orgpilot_admin -d orgpilot < deploy/postgresql/scoped-evidence-reader.sql
identity up -d --wait --wait-timeout 240
wait_http http://localhost:8081/realms/orgpilot/.well-known/openid-configuration

export ASPNETCORE_ENVIRONMENT=Development
export ASPNETCORE_URLS=http://127.0.0.1:5080
export ConnectionStrings__Product="Host=127.0.0.1;Database=orgpilot;Username=orgpilot_api;Password=$ORGPILOT_API_PASSWORD;Timeout=5;GSS Encryption Mode=Disable"
export Archive__RootPath="$STATE/archive"
export ProductLogin__Enabled=true
export ProductLogin__Issuer=http://localhost:8081/realms/orgpilot
export ProductLogin__ClientId=orgpilot-web
export ProductLogin__ClientSecret="$ORGPILOT_OIDC_CLIENT_SECRET"
export ProductLogin__ProvisioningClientId=orgpilot-provision
export ProductLogin__ProvisioningClientSecret="$ORGPILOT_OIDC_PROVISION_SECRET"
export Replay__ControlKey=
# Trusted calendar for this isolated CI installation; never obtained from a request or snapshot.
export DecisionFollowUp__FirstBusinessDay="$(TZ=Asia/Tehran date -d '3 days ago' +%F)"
# The real question endpoint resolves SubmissionSchemas and SubmissionExporter
# even before admission. Supply their real contract inputs and isolated output.
git sparse-checkout add docs/arka_dataset/output_contract
export DATA_DIR="$STATE/http-contract"
export OUTPUT_DIR="$STATE/http-output"
mkdir -p "$Archive__RootPath" "$DATA_DIR/output_contract" "$OUTPUT_DIR"
install -m 644 docs/arka_dataset/output_contract/{qa_answer_schema,brief_schema}.json "$DATA_DIR/output_contract/"
dotnet build src/BackendApi/OrgPilot.BackendApi.csproj -c Release -o "$STATE/host-api"
dotnet "$STATE/host-api/OrgPilot.BackendApi.dll" > "$STATE/host-api.log" 2>&1 &
echo "$!" > "$STATE/host-api.pid"
wait_http http://localhost:5080/health/ready
python deploy/ci/bootstrap-http-check.py

# Inspect only aggregate assertions with the disposable database owner, not audit contents.
product exec -T postgresql psql -X -q -v ON_ERROR_STOP=1 -U orgpilot_admin -d orgpilot <<'SQL'
DO $$
BEGIN
    IF (SELECT count(*) FROM configuration.first_install WHERE completed_at IS NOT NULL) <> 1
        OR (SELECT count(*) FROM configuration.candidates) <> 9
        OR (SELECT count(*) FROM configuration.approvals) <> 6
        OR (SELECT count(*) FROM configuration.candidates WHERE "CommandId" LIKE 'product:organization:%') <> 1
        OR EXISTS (SELECT 1 FROM configuration.candidates c JOIN configuration.approvals a ON a."CandidateId"=c."Id"
            WHERE c."CommandId" LIKE 'product:organization:%')
        OR (SELECT count(*) FROM configuration.candidates c JOIN configuration.approvals a ON a."CandidateId"=c."Id"
            JOIN kpi.definitions d ON d."Id"=c."PayloadJson"::jsonb->>'DefinitionVersion'
            WHERE c."CommandId" LIKE 'product:kpi:%' AND c."EffectiveDay"=c."SubmittedDay"+1
                AND a."ActorId"=c."ActorId" AND a."ApprovedDay"=c."SubmittedDay"
                AND d."KpiId"='P_HTTP_SESSIONS' AND d."DictionaryHash"='product-native-v1'
                AND NOT EXISTS (SELECT 1 FROM kpi.parity_receipts p WHERE p."DefinitionId"=d."Id")) <> 1
        OR (SELECT count(*) FROM configuration.candidates WHERE "CommandId" LIKE 'product:threshold:%') <> 2
        OR (SELECT count(*) FROM configuration.candidates c JOIN configuration.approvals a ON a."CandidateId"=c."Id"
            JOIN kpi.definitions d ON d."Id"=c."PayloadJson"::jsonb->>'DefinitionVersion'
            WHERE c."CommandId" LIKE 'product:threshold:%' AND c."EffectiveDay"=c."SubmittedDay"+1
                AND a."ApprovedDay"=c."SubmittedDay" AND a."ActorId"=c."ActorId"
                AND d."KpiId"='HTTP_TARGET' AND d."Target"=21.125 AND d."Warn"=18 AND d."Crit"=15
                AND NOT EXISTS (SELECT 1 FROM kpi.parity_receipts p WHERE p."DefinitionId"=d."Id")) <> 1
        OR (SELECT count(*) FROM kpi.definitions WHERE "KpiId"='HTTP_TARGET') <> 2
        OR (SELECT count(*) FROM configuration.candidates WHERE "CommandId" LIKE 'product:priority:%') <> 2
        OR (SELECT count(*) FROM configuration.candidates c JOIN configuration.approvals a ON a."CandidateId"=c."Id"
            WHERE c."CommandId" LIKE 'product:priority:%' AND c."EffectiveDay"=c."SubmittedDay"+1
                AND a."ApprovedDay"=c."SubmittedDay" AND a."ActorId"=c."ActorId"
                AND c."PayloadJson"::jsonb->'OrderedKpiIds'='["HTTP_TARGET","HTTP_GUARD"]'::jsonb) <> 1
        OR (SELECT count(*) FROM identity_access.manager_bindings) <> 1
        OR (SELECT count(*) FROM scoped_evidence.projections) <> 1
        OR NOT EXISTS (SELECT 1 FROM scoped_evidence.projections WHERE snapshot_id='http-command-fixture')
        OR (SELECT count(*) FROM agent_jobs.jobs) <> 2
        OR (SELECT count(*) FROM agent_jobs.document_receipts) <> 2
        OR (SELECT count(*) FROM agent_jobs.document_results) <> 0
        OR NOT EXISTS (SELECT 1 FROM agent_jobs.jobs WHERE job_type='AnalyzeDocument' AND state='ready' AND result_ref IS NULL)
        OR (SELECT count(*) FROM decision_follow_up.decisions) <> 2
        OR (SELECT count(*) FROM decision_follow_up.history) <> 8
        OR (SELECT count(*) FROM decision_follow_up.signal_dispositions) <> 2
        OR NOT EXISTS (SELECT 1 FROM decision_follow_up.signal_dispositions WHERE action='Close'
            AND episode_id='http-close-episode' AND scope_id='ORG' AND recipient_id IS NULL)
        OR NOT EXISTS (SELECT 1 FROM decision_follow_up.signal_dispositions WHERE action='Refer'
            AND episode_id='http-refer-episode' AND scope_id='ORG' AND recipient_id=actor_id)
        OR NOT EXISTS (SELECT 1 FROM decision_follow_up.decisions WHERE revision=4
            AND state#>>'{Review,Status}'='3' AND state#>>'{Review,Card,CardVersion}'='2'
            AND jsonb_array_length(state->'Tasks')=0)
        OR NOT EXISTS (SELECT 1 FROM decision_follow_up.decisions WHERE revision=4
            AND state#>>'{Review,Status}'='1' AND state#>>'{Tasks,0,History,1,Update,Status}'='2')
        OR NOT EXISTS (SELECT 1 FROM agent_jobs.jobs WHERE job_type='AnswerManagerQuestion'
            AND run_id IS NULL AND state='ready' AND result_ref IS NULL
            AND trusted_context->>'snapshot_id'='http-command-fixture')
        OR (SELECT count(*) FROM configuration.first_install_audit WHERE outcome = 'completed') <> 2
        OR (SELECT count(*) FROM configuration.first_install_audit WHERE outcome = 'invalid') <> 1
        OR (SELECT count(*) FROM configuration.first_install_audit WHERE outcome = 'conflict') <> 1
        OR (SELECT count(*) FROM configuration.first_install_audit WHERE outcome = 'requested') <> 4
    THEN
        RAISE EXCEPTION 'First-install HTTP acceptance database invariant failed';
    END IF;
END $$;
SQL
echo "PASS One completed installation, two pending fixture jobs, eight immutable decision revisions and two signal dispositions"
# The real HTTP assertions above must pass first. Advance only an injected test
# clock in the acceptance process, not the running host or product calendar.
dotnet run --project src/SchedulerReplay/Acceptance/OrgPilot.Acceptance.csproj -c Release -- \
  --check-product-threshold-lifecycle --isolated-http-fixture
echo 'Authenticated loopback first-install and chained threshold lifecycle acceptance passed; not a public preview or production deployment.' >> "$GITHUB_STEP_SUMMARY"
