#!/usr/bin/env bash
set -euo pipefail
source deploy/ci/common.sh
prepare_env
load_env
trap cleanup EXIT

# TEMP: report-recovery development loop. The complete integration suite remains
# available on pull requests, manual dispatch and other branches.
if [[ "${ORGPILOT_CI_REPORTS_ONLY:-false}" == true && "${GITHUB_EVENT_NAME:-}" == push &&
      "${GITHUB_REF:-}" == refs/heads/msoltani/feat/reports ]]; then
  product config --quiet
  product build backend-api database-migrate background-worker worker-database-migrate scheduler-replay analytics-acceptance
  product up -d --wait --wait-timeout 240 backend-api background-worker scheduler-replay
  product exec -T postgresql psql -U orgpilot_admin -d orgpilot -v ON_ERROR_STOP=1 < deploy/postgresql/scoped-evidence-reader.sql
  wait_http http://127.0.0.1:5080/health/ready
  product run --rm --no-deps scheduler-replay --check

  for check in --check-migrations --check-manager-identity --check-report-writer \
      --check-product-replay-selection --check-chart-presentation; do
    product run --rm --no-deps analytics-acceptance "$check"
  done

  git sparse-checkout add docs/arka_dataset/output_contract
  schema_dir="${RUNNER_TEMP}/orgpilot-report-schemas"
  install -d -m 755 "$schema_dir" "$schema_dir/output_contract"
  # The CI secret setup uses umask 077; the acceptance container is non-root.
  chmod 755 "$schema_dir" "$schema_dir/output_contract"
  install -m 644 docs/arka_dataset/output_contract/{qa_answer_schema,brief_schema}.json "$schema_dir/output_contract/"
  product run --rm --no-deps -v "$schema_dir:/stage6-data:ro" \
    -e DATA_DIR=/stage6-data analytics-acceptance --check-report-escalation

  # The publication/restatement and authorization checks share this database fixture.
  # Keep its complete execution rather than skipping prerequisite fixture assertions.
  contract_file="$schema_dir/web-v1.openapi.json"
  install -m 644 src/WebApp/src/shared/api/web-v1.openapi.json "$contract_file"
  product run --rm --no-deps -v "$schema_dir:/stage6-data:ro" \
    -v "$contract_file:/stage7-web-v1.openapi.json:ro" \
    -e WEB_API_CONTRACT_PATH=/stage7-web-v1.openapi.json \
    -e DATA_DIR=/stage6-data \
    -e "Backend__BaseUrl=http://backend-api:8080" \
    -e "ConnectionStrings__EvidenceFixture=Host=postgresql;Database=orgpilot;Username=orgpilot_admin;Password=$ORGPILOT_POSTGRES_PASSWORD;Timeout=5;GSS Encryption Mode=Disable" \
    analytics-acceptance --check-extended-evidence

  {
    echo '## Focused report recovery integration (temporary)'
    echo '- Backend, Worker, Scheduler and acceptance build; fresh database migration checks.'
    echo '- Report writer, escalation, access, chart, selected replay and extended evidence/publication checks.'
    echo '- Full product, browser and first-install suites are deferred on this feature-branch push only.'
  } >> "$GITHUB_STEP_SUMMARY"
  exit 0
fi

product config --quiet
identity config --quiet
# Validate the login redirect and generated visual assets before the integration build.
node --experimental-strip-types --test src/WebApp/scripts/tests/login-redirect.test.mjs
node deploy/keycloak/build-theme.mjs "$STATE/didrah-theme"
test -s "$STATE/didrah-theme/resources/css/tokens.css"
test -s "$STATE/didrah-theme/resources/fonts/dastkhat/Dastkhat-Variable-v1.220.woff2"
test -s "$STATE/didrah-theme/resources/licenses/dastkhat/OFL.txt"

product build backend-api database-migrate background-worker worker-database-migrate web-app scheduler-replay analytics-acceptance agent-runtime
# Exercise the Python runner contract without a model provider or product data.
docker build -f deploy/Dockerfile.agent --target tests -t orgpilot-agent-tests:ci .
docker run --rm --network none orgpilot-agent-tests:ci
product up -d --wait --wait-timeout 240 backend-api background-worker web-app scheduler-replay agent-runtime
# Existing administrator provisioning, after the owning migrations have created the views.
product exec -T postgresql psql -U orgpilot_admin -d orgpilot < deploy/postgresql/scoped-evidence-reader.sql
product run --rm --no-deps agent-runtime --check
wait_http http://127.0.0.1:5080/health/ready
wait_http http://127.0.0.1:5081/dashboard
# Only intended Web-facing routes may reach the API.
[[ "$(curl -sS -o /dev/null -w '%{http_code}' http://127.0.0.1:5081/health/ready)" == 404 ]]
[[ "$(curl -sS -o /dev/null -w '%{http_code}' -X POST -H 'Content-Type: application/json' -d '{}' http://127.0.0.1:5081/internal/agent-jobs/report-analysis/input)" == 404 ]]
product run --rm --no-deps scheduler-replay --check

acceptance() {
  product run --rm --no-deps analytics-acceptance "$@"
}
acceptance --check-migrations

# Exercise an existing installation's schema adoption separately from the fresh product stack.
# Only the disposable GitHub-hosted database is used; the main acceptance data is untouched.
product exec -T postgresql psql -U orgpilot_admin -d orgpilot -v ON_ERROR_STOP=1 <<'SQL'
CREATE DATABASE orgpilot_schema_upgrade;
REVOKE CONNECT, TEMPORARY ON DATABASE orgpilot_schema_upgrade FROM PUBLIC;
GRANT CONNECT, CREATE ON DATABASE orgpilot_schema_upgrade TO orgpilot_migrator;
GRANT CONNECT ON DATABASE orgpilot_schema_upgrade TO orgpilot_api, orgpilot_worker;
SQL
product exec -T postgresql psql -U orgpilot_admin -d orgpilot_schema_upgrade -v ON_ERROR_STOP=1 <<'SQL'
REVOKE ALL ON SCHEMA public FROM PUBLIC;
CREATE SCHEMA foundation AUTHORIZATION orgpilot_migrator;
SQL
product run --rm --no-deps \
  -e "ConnectionStrings__SchemaUpgrade=Host=postgresql;Database=orgpilot_schema_upgrade;Username=orgpilot_migrator;Password=$ORGPILOT_MIGRATOR_PASSWORD;Timeout=5;GSS Encryption Mode=Disable" \
  analytics-acceptance --check-schema-adoption-upgrade --isolated-empty-database
product exec -T postgresql psql -U orgpilot_admin -d orgpilot -v ON_ERROR_STOP=1 \
  -c 'DROP DATABASE orgpilot_schema_upgrade WITH (FORCE)'
acceptance --check-agent-job-gateway --isolated-empty-database
acceptance --check-manager-identity
acceptance --check-command-authorization
acceptance --check-daily-analytics-rules
acceptance --check-account-provisioning

# Stage 6 deterministic component gates. No model endpoint or credentials are required.
acceptance --check-report-writer
acceptance --check-product-replay-selection
acceptance --check-chart-presentation
acceptance --check-decision-review
acceptance --check-decision-effects
acceptance --check-document-parser
# Sparse CI checkout excludes the dataset. Copy only the two contract schemas to a readable fixture directory.
git sparse-checkout add docs/arka_dataset/output_contract
test -f docs/arka_dataset/output_contract/qa_answer_schema.json
test -f docs/arka_dataset/output_contract/brief_schema.json
schema_dir="${RUNNER_TEMP}/orgpilot-stage6-schemas"
install -d -m 755 "$schema_dir" "$schema_dir/output_contract"
install -m 644 docs/arka_dataset/output_contract/{qa_answer_schema,brief_schema}.json "$schema_dir/output_contract/"
for check in --check-question-answer --check-submission-export --check-report-escalation; do
  product run --rm --no-deps -v "$schema_dir:/stage6-data:ro" \
    -e DATA_DIR=/stage6-data analytics-acceptance "$check"
done

# The existing supported login topology is host Backend + separate Keycloak.
# Do not assume the Compose Backend can reach a host-loopback issuer.
product stop backend-api scheduler-replay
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
mkdir -p "$Archive__RootPath"
# Run storage and interrupted-provider recovery together against the same disposable empty installation.
dotnet run --project src/SchedulerReplay/Acceptance/OrgPilot.Acceptance.csproj -c Release -- \
  --check-first-install-recovery --isolated-empty-database
# Run fixture-writing evidence tests only after the isolated first-install checks.
# Reuse the Compose Backend to exercise the actual private HTTP transport.
product up -d --wait --wait-timeout 60 backend-api
contract_file="$PWD/src/WebApp/src/shared/api/web-v1.openapi.json"
test -s "$contract_file"
product run --rm --no-deps -v "$schema_dir:/stage6-data:ro" \
  -v "$contract_file:/stage7-web-v1.openapi.json:ro" \
  -e WEB_API_CONTRACT_PATH=/stage7-web-v1.openapi.json \
  -e DATA_DIR=/stage6-data \
  -e "Backend__BaseUrl=http://backend-api:8080" \
  -e "ConnectionStrings__EvidenceFixture=Host=postgresql;Database=orgpilot;Username=orgpilot_admin;Password=$ORGPILOT_POSTGRES_PASSWORD;Timeout=5;GSS Encryption Mode=Disable" \
  analytics-acceptance --check-extended-evidence
# The representative restatement chain starts with the first two reference drops.
# The remaining drops are available only to certify otherwise unpopulated KPI definitions
# at the known reference cutoff; this is not the final evaluation Replay.
git sparse-checkout add docs/arka_dataset/calendar docs/arka_dataset/config docs/arka_dataset/org \
  docs/arka_dataset/drops docs/arka_dataset/output_contract
restatement_dir="${RUNNER_TEMP}/orgpilot-restatement-data"
install -d -m 755 "$restatement_dir" "$restatement_dir/drops"
for part in calendar config org drops output_contract; do
  cp -R "docs/arka_dataset/$part" "$restatement_dir/$(dirname "$part")/"
done
find "$restatement_dir" -type d -exec chmod 755 {} +
find "$restatement_dir" -type f -exec chmod 644 {} +
workflow_output="${RUNNER_TEMP}/orgpilot-workflow-parity"
install -d -m 777 "$workflow_output"
product run --rm --no-deps -v "$restatement_dir:/restatement-data:ro" \
  -v "$workflow_output:/workflow-parity" \
  -e WORKFLOW_CONTROL_ACCEPTANCE_OUTPUT=/workflow-parity/worker.json \
  -e DATA_DIR=/restatement-data analytics-acceptance --check-restatement-rebuild
parity_failed=0
for pin in worker day70 day66-original day66-restated; do
  if ! node --experimental-strip-types src/WebApp/scripts/check-workflow-backend-parity.mjs "$workflow_output/$pin.json"; then
    parity_failed=1
  fi
done
[[ "$parity_failed" == 0 ]]
product stop backend-api
dotnet build src/BackendApi/OrgPilot.BackendApi.csproj -c Release -o "$STATE/host-api"
dotnet "$STATE/host-api/OrgPilot.BackendApi.dll" > "$STATE/host-api.log" 2>&1 &
echo "$!" > "$STATE/host-api.pid"
wait_http http://localhost:5080/health/ready
[[ "$(curl -sS -o /dev/null -w '%{http_code}' http://localhost:5080/api/account/session)" == 401 ]]
[[ "$(curl -sS -o /dev/null -w '%{http_code}' http://localhost:5080/api/account/configuration-access)" == 401 ]]
[[ "$(curl -sS -o /dev/null -w '%{http_code}' -X POST -H 'Content-Type: application/json' \
  -d '{}' http://localhost:5080/api/account/first-install)" == 401 ]]
curl -fsS -o /dev/null -D "$STATE/login.headers" http://localhost:5080/api/account/login
grep -qi '^location: http://localhost:8081/realms/orgpilot/protocol/openid-connect/auth?' "$STATE/login.headers"
# These headers contain protocol state; never print or upload them.
rm -f "$STATE/login.headers"
echo "PASS fresh Compose deployment, migration reconciliation, authorization, provisioning, bootstrap storage and OIDC challenge"
{
  echo '## Product integration'
  echo '- Fresh isolated PostgreSQL and separate Keycloak; no Replay/dataset mounts.'
  echo '- API, Worker, Scheduler and Web images built; readiness and Web route checked.'
  echo '- Migration, identity, authorization, provisioning, first-install storage, interrupted-provider recovery, current-organization configuration authority, D+1 and restricted grant checks passed.'
  echo '- Stage 6 offline model transport, Writer, decision, document, QA and submission component checks passed.'
  echo '- Actual host Backend OIDC challenge and anonymous session denial checked.'
  echo '- Browser sign-in and the new Bootstrap HTTP flow are not yet certified.'
} >> "$GITHUB_STEP_SUMMARY"
