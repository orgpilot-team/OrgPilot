#!/usr/bin/env bash
# The preview is a throwaway installation; no dataset or production credentials are accepted.
set -euo pipefail
source deploy/ci/common.sh

preview_cleanup() {
  docker rm -f orgpilot-ci-tunnel orgpilot-ci-preview-gateway >/dev/null 2>&1 || true
  if [[ -f "$STATE/host" ]]; then
    # Delete only the entry created by this script.
    sudo sed -i '/# orgpilot-ci-preview$/d' /etc/hosts || true
    sudo rm -f /usr/local/share/ca-certificates/orgpilot-ci-preview.crt
    sudo update-ca-certificates >/dev/null 2>&1 || true
  fi
  cleanup
  rm -rf "$STATE"
}

if [[ "${1:-}" == cleanup ]]; then
  preview_cleanup
  exit 0
fi
if [[ "${1:-}" == hold ]]; then
  minutes="${PREVIEW_MINUTES:-60}"
  [[ "$minutes" =~ ^(15|30|60)$ ]] || exit 1
  for ((elapsed=0; elapsed<minutes*60; elapsed+=10)); do
    [[ "$(docker inspect -f '{{.State.Running}}' orgpilot-ci-tunnel)" == true ]]
    [[ "$(docker inspect -f '{{.State.Running}}' orgpilot-ci-preview-gateway)" == true ]]
    kill -0 "$(cat "$STATE/host-api.pid")"
    sleep 10
  done
  exit 0
fi

mode="${1:-}"
[[ "$mode" == start || "$mode" == local-check ]] || exit 2
trap 'preview_cleanup' ERR
if [[ "$mode" == local-check ]]; then
  trap preview_cleanup EXIT
fi
umask 077
# The protected tunnel is an explicit opt-in. No unauthenticated fallback.
if [[ "$mode" == start ]]; then
[[ "${PREVIEW_MINUTES:-60}" =~ ^(15|30|60)$ ]] || {
  echo "::error::Preview duration must be 15, 30 or 60 minutes."; exit 1;
}
preview_password="${PREVIEW_ADMIN_PASSWORD:-}"
[[ "${#preview_password}" -ge 12 && "${#preview_password}" -le 128 &&
   ! "$preview_password" =~ [[:cntrl:]] &&
   "$preview_password" =~ [^[:space:]] ]] || {
  echo "::error::Set PREVIEW_ADMIN_PASSWORD (12–128 characters, no control characters) in the protected environment."; exit 1;
}
[[ -n "${PREVIEW_ALLOWED_EMAILS:-}" ]] || {
  echo "::error::Set PREVIEW_ALLOWED_EMAILS in the protected environment."; exit 1;
}
IFS=',' read -r -a emails <<< "$PREVIEW_ALLOWED_EMAILS"
for email in "${emails[@]}"; do
  [[ "$email" =~ ^[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}$ ]] || {
    echo "::error::Use explicit comma-separated allowed email addresses, not wildcards."; exit 1;
  }
  echo "::add-mask::$email"
done
[[ "$PREVIEW_ALLOWED_EMAILS" != *, ]] || exit 1
fi

prepare_env
# Keep the environment file limited to generated, shell-safe values.
# Never write or source the user-supplied password as shell syntax.
load_env

product config --quiet
product build backend-api database-migrate background-worker worker-database-migrate web-app scheduler-replay
if ! product up -d --wait --wait-timeout 240 backend-api background-worker web-app scheduler-replay; then
  echo "::error::Disposable preview stack did not become healthy."
  for service in backend-api background-worker database-migrate worker-database-migrate; do
    container="$(product ps -aq "$service")"
    if [[ -n "$container" ]]; then
      docker inspect --format '{{.Name}} status={{.State.Status}} exit={{.State.ExitCode}} oom={{.State.OOMKilled}}' "$container"
    fi
  done
  exit 1
fi
wait_http http://127.0.0.1:5081/dashboard
product stop backend-api scheduler-replay

# Cloudflare protected Quick Tunnel: verified feature, version-pinned; fail if unavailable.
if [[ "$mode" == start ]]; then
image=cloudflare/cloudflared:2026.11.2
docker pull "$image"
docker run --rm "$image" tunnel --help > "$STATE/tunnel-help" 2>&1
grep -q -- '--allowed-mail' "$STATE/tunnel-help" || {
  echo "::error::The selected cloudflared version lacks protected Quick Tunnels."; exit 1;
}
docker run -d --name orgpilot-ci-tunnel --network host "$image" \
  tunnel --no-autoupdate --url http://127.0.0.1:8085 --allowed-mail "$PREVIEW_ALLOWED_EMAILS" >/dev/null
origin=
for ((i=0; i<90; i++)); do
  docker logs orgpilot-ci-tunnel > "$STATE/tunnel.log" 2>&1
  origin="$(grep -Eo 'https://[a-z0-9-]+\.trycloudflare\.com' "$STATE/tunnel.log" | head -n 1 || true)"
  [[ -n "$origin" ]] && break
  sleep 2
done
[[ "$origin" =~ ^https://[a-z0-9-]+\.trycloudflare\.com$ ]] || {
  echo "::error::Protected tunnel did not return a hostname."; exit 1;
}
host="${origin#https://}"
# Save an edge IP before installing the runner-only DNS override.
edge_ip=
for ((i=0; i<30; i++)); do
  edge_ip="$(getent ahostsv4 "$host" | awk 'NR==1 {print $1}' || true)"
  [[ -n "$edge_ip" ]] && break
  sleep 2
done
[[ "$edge_ip" =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$ ]] || exit 1
else
  host=preview.orgpilot.invalid
  origin="https://$host"
fi
printf '%s\n' "$host" > "$STATE/host"

# A local CA exists only for this disposable runner. The browser uses Cloudflare's public TLS.
mkdir -p "$STATE/gateway"
openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj '/CN=OrgPilot CI temporary CA' \
  -addext 'basicConstraints=critical,CA:TRUE' -addext 'keyUsage=critical,keyCertSign,cRLSign' \
  -keyout "$STATE/ca.key" -out "$STATE/gateway/ca.crt" >/dev/null 2>&1
openssl req -new -newkey rsa:2048 -nodes -subj "/CN=$host" \
  -keyout "$STATE/gateway/server.key" -out "$STATE/server.csr" >/dev/null 2>&1
printf 'subjectAltName=DNS:%s\nextendedKeyUsage=serverAuth\nbasicConstraints=critical,CA:FALSE\n' "$host" \
  > "$STATE/server.ext"
openssl x509 -req -in "$STATE/server.csr" -CA "$STATE/gateway/ca.crt" -CAkey "$STATE/ca.key" \
  -CAcreateserial -days 1 -extfile "$STATE/server.ext" -out "$STATE/gateway/server.crt" >/dev/null 2>&1
sudo cp "$STATE/gateway/ca.crt" /usr/local/share/ca-certificates/orgpilot-ci-preview.crt
sudo update-ca-certificates >/dev/null
printf '127.0.0.1 %s # orgpilot-ci-preview\n' "$host" | sudo tee -a /etc/hosts >/dev/null

for file in nginx.conf public.inc backend.inc identity.inc; do
  sed "s/__HOST__/$host/g" "deploy/ci/preview-$file" > "$STATE/gateway/$file"
done
docker run --rm --network host -v "$STATE/gateway:/preview:ro" nginx:1.28-alpine \
  nginx -t -c /preview/nginx.conf
docker run -d --name orgpilot-ci-preview-gateway --network host \
  -v "$STATE/gateway:/preview:ro" nginx:1.28-alpine nginx -c /preview/nginx.conf -g 'daemon off;' >/dev/null

# Import a fresh realm with callbacks on the SAME public origin.
# Host environment overrides compose interpolation; the saved file supports cleanup.
sed -i "s|^ORGPILOT_API_ORIGIN=.*|ORGPILOT_API_ORIGIN=$origin|" "$ENV_FILE"
load_env
if [[ "$mode" == start ]]; then
  export ORGPILOT_FIRST_ADMIN_PASSWORD="$PREVIEW_ADMIN_PASSWORD"
fi
docker compose -p orgpilot-ci-identity --env-file "$ENV_FILE" -f deploy/compose.product-login.yaml \
  -f deploy/ci/identity.override.yaml up -d --wait --wait-timeout 240
wait_http "$origin/realms/orgpilot/.well-known/openid-configuration"
curl --noproxy '*' -fsS "$origin/realms/orgpilot/.well-known/openid-configuration" | \
  python -c 'import json,sys; assert json.load(sys.stdin)["issuer"] == sys.argv[1]' "$origin/realms/orgpilot"

# The Backend runs on the runner loopback using TLS itself, not untrusted forwarded headers.
# Its HTTPS client resolves the public issuer to the local, trusted TLS gateway.
export PFX_PASSWORD="$(password)"
echo "::add-mask::$PFX_PASSWORD"
openssl pkcs12 -export -in "$STATE/gateway/server.crt" -inkey "$STATE/gateway/server.key" \
  -certfile "$STATE/gateway/ca.crt" -out "$STATE/backend.pfx" -passout env:PFX_PASSWORD
export ASPNETCORE_ENVIRONMENT=Development
export ASPNETCORE_URLS=https://127.0.0.1:5080
export ASPNETCORE_Kestrel__Certificates__Default__Path="$STATE/backend.pfx"
export ASPNETCORE_Kestrel__Certificates__Default__Password="$PFX_PASSWORD"
export ConnectionStrings__Product="Host=127.0.0.1;Database=orgpilot;Username=orgpilot_api;Password=$ORGPILOT_API_PASSWORD;Timeout=5;GSS Encryption Mode=Disable"
export Archive__RootPath="$STATE/archive"
export ProductLogin__Enabled=true
export ProductLogin__Issuer="$origin/realms/orgpilot"
export ProductLogin__FrontendOrigin="$origin"
export ProductLogin__ClientId=orgpilot-web
export ProductLogin__ClientSecret="$ORGPILOT_OIDC_CLIENT_SECRET"
export ProductLogin__ProvisioningClientId=orgpilot-provision
export ProductLogin__ProvisioningClientSecret="$ORGPILOT_OIDC_PROVISION_SECRET"
export Replay__ControlKey=
# Only the disposable populated browser acceptance uses this trusted test clock.
# Keep the external protected preview configuration unchanged.
if [[ "$mode" == local-check ]]; then
  export DecisionFollowUp__FirstBusinessDay="$(TZ=Asia/Tehran date -d '91 days ago' +%F)"
fi
# Product report/question handlers resolve formal schema services through DI.
# Supply only the canonical output contracts, not the evaluation dataset.
git sparse-checkout add docs/arka_dataset/output_contract
export DATA_DIR="$STATE/contracts"
export OUTPUT_DIR="$STATE/submission"
mkdir -p "$DATA_DIR/output_contract" "$OUTPUT_DIR"
install -m 600 docs/arka_dataset/output_contract/{brief_schema,qa_answer_schema}.json "$DATA_DIR/output_contract/"
mkdir -p "$Archive__RootPath"
dotnet build src/BackendApi/OrgPilot.BackendApi.csproj -c Release -o "$STATE/host-api"
nohup dotnet "$STATE/host-api/OrgPilot.BackendApi.dll" > "$STATE/host-api.log" 2>&1 </dev/null &
echo "$!" > "$STATE/host-api.pid"

# Use the certificate's hostname rather than disabling TLS checks.
for ((i=0; i<90; i++)); do
  status="$(curl --noproxy '*' -sS -o /dev/null -w '%{http_code}' --max-time 3 "$origin/api/account/session" 2>/dev/null || true)"
  [[ "$status" == 401 ]] && break
  sleep 2
done
[[ "$status" == 401 ]]
wait_http "$origin/dashboard"
curl --noproxy '*' -fsS -o /dev/null -D "$STATE/preview-login.headers" "$origin/api/account/login"
python - "$STATE/preview-login.headers" "$origin" <<'PY'
import sys
from urllib.parse import urlparse, parse_qs
headers = open(sys.argv[1]).read().splitlines()
location = next(h.split(':',1)[1].strip() for h in headers if h.lower().startswith('location:'))
assert location.startswith(sys.argv[2] + '/realms/orgpilot/protocol/openid-connect/auth?')
query = parse_qs(urlparse(location).query)
if 'request_uri' in query:
    # ASP.NET Core uses Pushed Authorization Requests when Keycloak advertises PAR.
    # The callback is validated at the provider's PAR endpoint, and the browser
    # challenge carries an opaque request reference instead of redirect_uri.
    assert len(query['request_uri']) == 1 and query['request_uri'][0].startswith('urn:')
    assert query.get('client_id') == ['orgpilot-web']
    if 'redirect_uri' in query:
        assert query['redirect_uri'] == [sys.argv[2] + '/signin-oidc']
    print('PASS OIDC pushed authorization challenge')
else:
    assert query.get('redirect_uri') == [sys.argv[2] + '/signin-oidc']
    print('PASS OIDC authorization challenge callback')
PY
rm -f "$STATE/preview-login.headers"
# Test the public-origin gateway itself, including denial of sensitive routes.
[[ "$(curl -sS -H "Host: $host" http://127.0.0.1:8085/_preview_probe)" == orgpilot-preview-origin ]]
for route in /admin/realms/orgpilot/users /internal /openapi /health/ready; do
  [[ "$(curl -sS -H "Host: $host" -o /dev/null -w '%{http_code}' "http://127.0.0.1:8085$route")" == 404 ]]
done
if [[ "$mode" == local-check ]]; then
  # The local-check mode never starts cloudflared or reads preview secrets.
  # Chromium uses the runner's temporary CA, with no global certificate bypass.
  mkdir -p "$HOME/.pki/nssdb"
  if [[ ! -f "$HOME/.pki/nssdb/cert9.db" ]]; then
    certutil -N --empty-password -d "sql:$HOME/.pki/nssdb"
  fi
  certutil -A -d "sql:$HOME/.pki/nssdb" -t 'C,,' -n orgpilot-ci-preview -i "$STATE/gateway/ca.crt"
  export PREVIEW_ORIGIN="$origin"
  export PREVIEW_NEW_PASSWORD="$(password)"
  echo "::add-mask::$PREVIEW_NEW_PASSWORD"
  # Playwright APIRequestContext uses the Node driver, not Chromium's NSS store.
  # Trust only this disposable CA in addition to the driver's default roots.
  NODE_EXTRA_CA_CERTS="$STATE/gateway/ca.crt" python deploy/ci/preview-browser-check.py

  # Only after the empty-installation checks, prepare real Worker evidence in
  # this disposable, non-tunnel job. Do not mount any writable reference inputs.
  product exec -T postgresql psql -U orgpilot_admin -d orgpilot -v ON_ERROR_STOP=1 < deploy/postgresql/scoped-evidence-reader.sql
  git sparse-checkout add docs/arka_dataset/calendar docs/arka_dataset/config docs/arka_dataset/org docs/arka_dataset/drops
  workflow_data="$RUNNER_TEMP/orgpilot-workflow-browser-data"
  install -d -m 755 "$workflow_data"
  for part in calendar config org drops output_contract; do
    cp -R "docs/arka_dataset/$part" "$workflow_data/"
  done
  find "$workflow_data" -type d -exec chmod 755 {} +
  find "$workflow_data" -type f -exec chmod 644 {} +
  product build analytics-acceptance
  product run --rm --no-deps -v "$workflow_data:/workflow-data:ro" \
    -e DATA_DIR=/workflow-data \
    -e "ConnectionStrings__EvidenceFixture=Host=postgresql;Database=orgpilot;Username=orgpilot_admin;Password=$ORGPILOT_POSTGRES_PASSWORD;Timeout=5;GSS Encryption Mode=Disable" \
    analytics-acceptance --check-workflow-browser-fixture --isolated-empty-database
  # Compile the isolated completion harness once. It has no provider connection.
  dotnet build src/SchedulerReplay/Acceptance/OrgPilot.Acceptance.csproj -c Release -o "$STATE/browser-acceptance"
  export BROWSER_ACCEPTANCE_DLL="$STATE/browser-acceptance/OrgPilot.Acceptance.dll"
  export ConnectionStrings__AgentRuntime="Host=127.0.0.1;Database=orgpilot;Username=orgpilot_agent_runtime;Password=$ORGPILOT_AGENT_RUNTIME_PASSWORD;Timeout=5;GSS Encryption Mode=Disable"
  export ConnectionStrings__EvidenceFixture="Host=127.0.0.1;Database=orgpilot;Username=orgpilot_admin;Password=$ORGPILOT_POSTGRES_PASSWORD;Timeout=5;GSS Encryption Mode=Disable"
  NODE_EXTRA_CA_CERTS="$STATE/gateway/ca.crt" python deploy/ci/workflow-browser-check.py
  certutil -D -d "sql:$HOME/.pki/nssdb" -n orgpilot-ci-preview
  {
    echo '## Local HTTPS preview validation'
    echo '- Gateway allowlist, trusted TLS, Keycloak discovery and exact callback checked.'
    echo '- Real Chromium administrator login, first password change, session and antiforgery checked.'
    echo '- Real Worker evidence, targeted historical aggregate rebuild, real Senior/Unit accounts, all 12 stage tabs and original/restated selection checked.'
    echo '- No Cloudflare tunnel opened. The external protected preview remains an opt-in check.'
  } >> "$GITHUB_STEP_SUMMARY"
  exit 0
fi
# Probe Cloudflare from outside the runner's split DNS, without authentication.
# Do not publish a link unless the unauthenticated client is stopped before reaching the origin.
protected=false
for ((i=0; i<20; i++)); do
  : > "$STATE/edge-response"
  : > "$STATE/edge-headers"
  status="$(curl --noproxy '*' --resolve "$host:443:$edge_ip" -sS --max-time 10 \
    -D "$STATE/edge-headers" -o "$STATE/edge-response" -w '%{http_code}' \
    "$origin/_preview_probe" 2>/dev/null || true)"
  if grep -q 'orgpilot-preview-origin' "$STATE/edge-response"; then
    echo "::error::Unauthenticated public probe reached the origin."; exit 1
  fi
  # Require an explicit Access authentication redirect, not an arbitrary 200/403/503
  # response that might be a broken edge or an unrelated intermediary.
  if [[ "$status" =~ ^(302|303|307|308)$ ]] && python - "$STATE/edge-headers" "$host" <<'PY'
import sys
from urllib.parse import urlparse
headers = open(sys.argv[1]).read().splitlines()
locations = [h.split(':', 1)[1].strip() for h in headers if h.lower().startswith('location:')]
if len(locations) != 1:
    raise SystemExit(1)
target = urlparse(locations[0])
allowed = (target.scheme == 'https' and target.hostname is not None
           and target.hostname.endswith('.cloudflareaccess.com'))
local = ((not target.netloc or target.hostname == sys.argv[2])
         and target.path.startswith('/cdn-cgi/access/login'))
raise SystemExit(0 if allowed or local else 1)
PY
  then
    protected=true
    break
  fi
  sleep 3
done
[[ "$protected" == true ]] || {
  echo "::error::Could not verify the explicit Cloudflare Access authentication challenge."; exit 1;
}
rm -f "$STATE/edge-headers" "$STATE/edge-response"
minutes="${PREVIEW_MINUTES:-60}"
{
  echo '## Protected interactive preview'
  echo
  printf '**[Open the temporary product](%s)**\n\n' "$origin"
  printf 'Available for up to %s minutes after this step. Authenticate with an allowed email, then use the privately supplied temporary preview administrator credentials. The username is preview-admin.\n\n' "$minutes"
  echo 'This is a fresh development installation. Bootstrap HTTP and live analytical APIs are not yet implemented; no fixture manager or snapshot is manufactured.'
  echo 'Cancel the run to close the tunnel early. No raw credentials, cookies, or provider logs are uploaded.'
} >> "$GITHUB_STEP_SUMMARY"
printf 'Protected preview: %s\n' "$origin"
trap - ERR
