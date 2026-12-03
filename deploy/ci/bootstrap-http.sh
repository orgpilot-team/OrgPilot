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
        OR (SELECT count(*) FROM configuration.candidates) <> 1
        OR (SELECT count(*) FROM configuration.approvals) <> 1
        OR (SELECT count(*) FROM identity_access.manager_bindings) <> 1
        OR EXISTS (SELECT 1 FROM scoped_evidence.projections)
        OR (SELECT count(*) FROM configuration.first_install_audit WHERE outcome = 'completed') <> 2
        OR (SELECT count(*) FROM configuration.first_install_audit WHERE outcome = 'invalid') <> 1
        OR (SELECT count(*) FROM configuration.first_install_audit WHERE outcome = 'conflict') <> 1
        OR (SELECT count(*) FROM configuration.first_install_audit WHERE outcome = 'requested') <> 4
    THEN
        RAISE EXCEPTION 'First-install HTTP acceptance database invariant failed';
    END IF;
END $$;
SQL
echo "PASS Exactly one completed installation, separate binding, audited attempts and no analytical projection"
echo 'Authenticated loopback first-install HTTP acceptance passed; not a public preview or production deployment.' >> "$GITHUB_STEP_SUMMARY"
