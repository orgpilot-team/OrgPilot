#!/usr/bin/env bash
# Source only on a disposable GitHub-hosted CI runner.
set -euo pipefail

[[ "${GITHUB_ACTIONS:-}" == true && "${RUNNER_ENVIRONMENT:-}" == github-hosted ]] || {
  echo "This script requires a disposable GitHub-hosted runner." >&2
  exit 1
}
STATE="${RUNNER_TEMP:?}/orgpilot-ci"
mkdir -p "$STATE"
chmod 700 "$STATE"
ENV_FILE="$STATE/env"

product() {
  docker compose -p orgpilot-ci --env-file "$ENV_FILE" -f compose.yaml -f deploy/ci/compose.override.yaml --profile acceptance "$@"
}
identity() {
  docker compose -p orgpilot-ci-identity --env-file "$ENV_FILE" -f deploy/compose.product-login.yaml "$@"
}
password() { openssl rand -hex 24; }
write_secret() {
  local name="$1" value="$2"
  echo "::add-mask::$value"
  printf '%s=%s\n' "$name" "$value" >> "$ENV_FILE"
}
prepare_env() {
  umask 077
  : > "$ENV_FILE"
  local name
  for name in ORGPILOT_POSTGRES_PASSWORD ORGPILOT_MIGRATOR_PASSWORD ORGPILOT_API_PASSWORD \
      ORGPILOT_WORKER_PASSWORD ORGPILOT_AGENT_RUNTIME_PASSWORD ORGPILOT_IDENTITY_DB_PASSWORD ORGPILOT_OIDC_CLIENT_SECRET \
      ORGPILOT_OIDC_PROVISION_SECRET; do
    write_secret "$name" "$(password)"
  done
  write_secret ORGPILOT_FIRST_ADMIN_PASSWORD "$(password)"
  cat >> "$ENV_FILE" <<'EOF'
ORGPILOT_POSTGRES_PORT=5432
ORGPILOT_API_PORT=5080
ORGPILOT_WEB_PORT=5081
ORGPILOT_IDENTITY_PORT=8081
ORGPILOT_API_ORIGIN=http://localhost:5080
ORGPILOT_FIRST_ADMIN_USERNAME=preview-admin
ORGPILOT_FIRST_ADMIN_EMAIL=preview-admin@example.invalid
ORGPILOT_REPLAY_CONTROL_KEY=
ORGPILOT_REPLAY_COMMAND_PROFILE=
ORGPILOT_OTLP_EXPORT_ENABLED=false
EOF
}
load_env() {
  # File is created by prepare_env and contains only validated/generated values.
  set -a
  source "$ENV_FILE"
  set +a
}
wait_http() {
  local url="$1"
  for ((i=0; i<90; i++)); do
    if curl --noproxy '*' -fsS --max-time 3 "$url" -o /dev/null 2>/dev/null; then return 0; fi
    sleep 2
  done
  # Report transport outcome without response bodies, headers or credentials.
  local status exit_code=0
  status="$(curl --noproxy '*' -sS --max-time 3 -o /dev/null -w '%{http_code}' "$url" 2>/dev/null)" || exit_code=$?
  printf 'Readiness timed out for %s (HTTP %s, curl exit %s)\n' "$url" "$status" "$exit_code" >&2
  return 1
}
cleanup() {
  if [[ -f "$STATE/host-api.pid" ]]; then
    kill "$(cat "$STATE/host-api.pid")" 2>/dev/null || true
  fi
  if [[ -f "$ENV_FILE" ]]; then
    identity down --volumes --remove-orphans || true
    product down --volumes --remove-orphans || true
  fi
}
