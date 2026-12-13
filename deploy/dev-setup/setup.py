"""Prepare Arka managers and dashboard evidence for local development.

setup.json contains shared setup settings. Manager IDs and names come from the Arka CSV
and the Keycloak realm template comes from deploy/keycloak. This command writes
.env.arka/compose.env for Compose and .env.arka/orgpilot-realm.json for Keycloak.
The generated realm's users list contains the local manager logins. Organization
and dashboard data are persisted in PostgreSQL. Start the development services
with docker compose --env-file .env.arka/compose.env up -d. Compose picks up
compose.override.yaml automatically.
"""

import argparse
import csv
import json
import os
import re
import secrets
import subprocess
import time
from datetime import datetime, timedelta, timezone
from pathlib import Path
from urllib.error import URLError
from urllib.request import build_opener, HTTPRedirectHandler, ProxyHandler
from uuid import UUID, uuid4


ROOT = Path(__file__).resolve().parents[2]
CONFIG = json.loads(Path(__file__).with_name("setup.json").read_text(encoding="utf-8"))
STATE = ROOT / ".env.arka"
LEGACY_STATE = ROOT / "output" / "arka-dev-setup"
SETTINGS = STATE / "compose.env"
REALM = STATE / "orgpilot-realm.json"
KEYCLOAK = CONFIG["keycloak"]
EVIDENCE = CONFIG["evidence"]
SECRET_NAMES = (
    "POSTGRES_PASSWORD", "MIGRATOR_PASSWORD", "API_PASSWORD", "WORKER_PASSWORD",
    "AGENT_RUNTIME_PASSWORD", "IDENTITY_DB_PASSWORD", "OIDC_CLIENT_SECRET",
    "OIDC_PROVISION_SECRET", "FIRST_ADMIN_PASSWORD",
)
COMPOSE = ["docker", "compose", "--project-name", CONFIG["project"], "--env-file", str(SETTINGS)]


def command(args, *, capture=False, sql=None):
    result = subprocess.run(args, cwd=ROOT, env=COMMAND_ENV, input=sql, text=True, encoding="utf-8",
                            check=True, stdout=subprocess.PIPE if capture else None)
    return result.stdout.strip() if capture else None


def compose(*args):
    command([*COMPOSE, *args])


def postgres(sql, *, identity=False):
    database = CONFIG["databases"]["identity" if identity else "product"]
    return command([*COMPOSE, "exec", "-T", database["service"], "psql", "-XAt", "-U", database["user"],
                    "-d", database["name"],
                    "-v", "ON_ERROR_STOP=1"], capture=True, sql=sql)


def read_settings(path):
    return dict(line.split("=", 1) for line in path.read_text(encoding="utf-8-sig").splitlines()
                if re.fullmatch(r"[A-Z_][A-Z_0-9]*=.*", line)) if path.exists() else {}


def write_private(path, content):
    temporary = path.with_suffix(".tmp")
    descriptor = os.open(temporary, os.O_CREAT | os.O_TRUNC | os.O_WRONLY, 0o600)
    with os.fdopen(descriptor, "w", encoding="utf-8", newline="\n") as output:
        output.write(content)
    os.chmod(temporary, 0o600)
    temporary.replace(path)


def load_accounts():
    if not REALM.exists():
        legacy = LEGACY_STATE / "accounts.json"
        return json.loads(legacy.read_text(encoding="utf-8")) if legacy.exists() else []

    realm = json.loads(REALM.read_text(encoding="utf-8"))
    accounts = []
    for user in realm["users"]:
        username = user["username"]
        if re.fullmatch(r"m[0-9]+", username):
            password = next(item["value"] for item in user["credentials"] if item["type"] == "password")
            accounts.append({"managerId": username.upper(), "username": username,
                             "subject": user["id"], "password": password})
    return accounts


def write_settings(settings):
    write_private(SETTINGS, "".join(f"{key}={value}\n" for key, value in settings.items()))


def prepare_inputs(reset=False):
    with (ROOT / CONFIG["managers_csv"]).open(encoding="utf-8-sig", newline="") as source:
        manager_rows = list(csv.DictReader(source))
    managers = {row["manager_id"]: row["name_fa"].split(maxsplit=1) for row in manager_rows}
    if not managers or len(managers) != len(manager_rows) or not all(
            re.fullmatch(r"M[0-9]+", manager) and len(name) == 2 for manager, name in managers.items()):
        raise ValueError("The Arka dataset contains invalid manager IDs or names.")

    ports = CONFIG["default_ports"].copy()
    if not all(value.isascii() and value.isdigit() and 1 <= int(value) <= 65535 for value in ports.values()):
        raise ValueError("The local Compose ports must be numeric TCP ports.")
    previous = read_settings(SETTINGS if SETTINGS.exists() else LEGACY_STATE / "compose.env")
    settings = previous.copy()
    for name in SECRET_NAMES:
        key = "ORGPILOT_" + name
        settings.setdefault(key, secrets.token_hex(24))
    settings.update(CONFIG["runtime_environment"])
    settings.update(ports)
    settings.update(COMPOSE_PROJECT_NAME=CONFIG["project"],
                    ORGPILOT_FIRST_ADMIN_USERNAME=KEYCLOAK["administrator_username"],
                    ORGPILOT_FIRST_ADMIN_EMAIL=KEYCLOAK["administrator_email"],
                    ORGPILOT_ARKA_REALM=KEYCLOAK["realm_name"],
                    ORGPILOT_API_ORIGIN=f"http://localhost:{ports['ORGPILOT_API_PORT']}")
    # The acceptance fixture evaluates reference day 90 on business day 91.
    today = datetime.now(timezone(timedelta(minutes=EVIDENCE["business_timezone_offset_minutes"]))).date()
    first_business_day = (today - timedelta(days=EVIDENCE["business_day_offset"])).isoformat()
    settings.setdefault("ORGPILOT_FIRST_BUSINESS_DAY", first_business_day)
    write_settings(settings)
    try:
        # Use the ports that the merged Compose configuration actually publishes.
        services = json.loads(command([*COMPOSE, "config", "--format", "json"], capture=True))["services"]
        for name, service in (("ORGPILOT_API_PORT", "backend-api"), ("ORGPILOT_WEB_PORT", "web-app"),
                              ("ORGPILOT_IDENTITY_PORT", "identity-provider"), ("ORGPILOT_POSTGRES_PORT", "postgresql")):
            bindings = services[service]["ports"]
            if len(bindings) != 1 or bindings[0].get("host_ip") != "127.0.0.1" or bindings[0].get("protocol") != "tcp":
                raise ValueError(f"{service} must publish one TCP port on 127.0.0.1 for local Arka setup.")
            port = str(int(bindings[0]["published"]))
            if not reset and name != "ORGPILOT_POSTGRES_PORT" and previous.get(name, port) != port:
                raise ValueError(f"Local {service} login port changed. Restore it or use --reset-arka to reimport Keycloak.")
            ports[name] = port
        settings.update(ports, ORGPILOT_API_ORIGIN=f"http://localhost:{ports['ORGPILOT_API_PORT']}")
        write_settings(settings)
    except (OSError, ValueError, subprocess.CalledProcessError):
        if previous:
            write_settings(previous)
        raise

    accounts = load_accounts()
    if accounts and sorted(account["managerId"] for account in accounts) != sorted(managers):
        if not reset:
            raise ValueError("The Arka manager list changed. Recreate this development dataset with --reset-arka.")
        accounts = []
    if not accounts:
        accounts = [{"managerId": manager, "username": manager.lower(), "subject": str(uuid4()),
                     "password": secrets.token_hex(20)} for manager in managers]

    realm = json.loads((ROOT / KEYCLOAK["realm_template"]).read_text(encoding="utf-8"))
    if realm["realm"] != KEYCLOAK["realm_name"] or not re.fullmatch(r"[a-z0-9._-]+", realm["realm"]):
        raise ValueError("The configured Keycloak realm does not match the realm template.")
    web_client = next(client for client in realm["clients"] if client["clientId"] == KEYCLOAK["web_client_id"])
    origins = (settings["ORGPILOT_API_ORIGIN"], f"http://localhost:{ports['ORGPILOT_WEB_PORT']}")
    web_client["redirectUris"] = [origin + KEYCLOAK["sign_in_callback"] for origin in origins]
    web_client["attributes"]["post.logout.redirect.uris"] = "##".join(
        origin + KEYCLOAK["sign_out_callback"] for origin in origins)
    realm["users"].extend({"id": account["subject"], "username": account["username"], "enabled": True,
                           "email": account["username"] + "@" + KEYCLOAK["manager_email_domain"],
                           "emailVerified": True,
                           "firstName": managers[account["managerId"]][0],
                           "lastName": managers[account["managerId"]][1],
                           "credentials": [{"type": "password", "temporary": False, "value": account["password"]}]}
                          for account in accounts)
    write_private(REALM, json.dumps(realm, indent=2) + "\n")
    # Keycloak reads the bind-mounted file as its container user. On POSIX the
    # containing host directory restricts access to the developer who ran setup.
    os.chmod(REALM, 0o644)
    return ports, accounts


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


def wait_http(url, expected, timeout=180):
    opener = build_opener(ProxyHandler({}), NoRedirect())
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        try:
            with opener.open(url, timeout=3) as response:
                if response.status == expected:
                    return
        except URLError as error:
            if getattr(error, "code", None) == expected:
                return
        except (ConnectionError, TimeoutError):
            pass
        time.sleep(2)
    raise ValueError(f"Timed out waiting for HTTP {expected} at {url}.")


def prepare_evidence():
    ready = postgres("""SELECT EXISTS (
        SELECT 1 FROM scoped_evidence.projections p
        JOIN scoped_evidence.workflow_control_projections w USING (snapshot_id)
        JOIN report_analysis.published_versions r USING (snapshot_id)
        WHERE p.cutoff = (SELECT max(cutoff) FROM scoped_evidence.projections)
    );""") == "t"
    if not ready:
        print("Preparing pinned Arka evidence with the existing Worker acceptance command.", flush=True)
        postgres((ROOT / EVIDENCE["reader_grants_sql"]).read_text(encoding="utf-8"))
        compose("-f", "compose.yaml", "-f", EVIDENCE["compose_override"],
                "run", "--rm", "--no-deps", EVIDENCE["service"], *EVIDENCE["command"])


def bind_accounts(accounts, issuer):
    # Bind the imported Keycloak subjects only after checking both stores.
    users = postgres(f"""SELECT u.username || '|' || u.id FROM user_entity u
        JOIN realm r ON r.id = u.realm_id WHERE r.name = '{KEYCLOAK['realm_name']}' AND u.enabled;""", identity=True)
    subjects = dict(line.split("|", 1) for line in users.splitlines())
    active_managers = set(postgres("""SELECT m->>'Id' FROM scoped_evidence.projections p
        CROSS JOIN LATERAL jsonb_array_elements(p.organization::jsonb->'Managers') m
        WHERE p.cutoff = (SELECT max(cutoff) FROM scoped_evidence.projections);""").splitlines())
    bindings = []
    for account in accounts:
        manager = account["managerId"]
        subject = str(UUID(account["subject"]))
        if manager not in active_managers or subjects.get(manager.lower()) != subject:
            raise ValueError(f"Manager {manager} does not match the Arka projection and Keycloak realm.")
        bindings.append(f"('{issuer}', '{subject}', '{manager}', 'arka-dev-setup')")
    expected = {account["managerId"] + "|" + account["subject"] for account in accounts}
    read_bindings = ("SELECT manager_id || '|' || subject FROM identity_access.manager_bindings "
                     f"WHERE issuer = '{issuer}';")
    if not set(postgres(read_bindings).splitlines()).issubset(expected):
        raise ValueError("An existing manager binding conflicts with the generated Arka accounts.")
    postgres("""BEGIN;
        INSERT INTO identity_access.manager_bindings (issuer, subject, manager_id, linked_by)
        VALUES """ + ",\n".join(bindings) + " ON CONFLICT (issuer, subject) DO NOTHING; COMMIT;")
    if set(postgres(read_bindings).splitlines()) != expected:
        raise ValueError("The Arka account bindings do not match the generated accounts.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--reset-arka", action="store_true", help="Recreate the four Arka development volumes.")
    args = parser.parse_args()
    endpoint = COMMAND_ENV.get("DOCKER_HOST")
    if COMMAND_ENV.get("DOCKER_CONTEXT") or not endpoint:
        endpoint = command(["docker", "context", "inspect", "--format", "{{.Endpoints.docker.Host}}"], capture=True)
    if not endpoint.startswith(("npipe://", "unix://")):
        raise ValueError("The Arka setup requires a local Docker socket.")
    STATE.mkdir(parents=True, exist_ok=True)
    os.chmod(STATE, 0o700)
    with (STATE / "setup.lock").open("x") as lock:
        try:
            ports, accounts = prepare_inputs(args.reset_arka)
            issuer = f"http://localhost:{ports['ORGPILOT_IDENTITY_PORT']}/realms/{KEYCLOAK['realm_name']}"
            compose("build", "database-migrate", "worker-database-migrate", EVIDENCE["service"])
            if args.reset_arka:
                compose("down", "--volumes")
            legacy = command(["docker", "ps", "-q", "--filter",
                              f"label=com.docker.compose.project={KEYCLOAK['legacy_project']}",
                              "--filter", "label=com.docker.compose.service=identity-provider"], capture=True)
            if legacy:
                command(["docker", "stop", *legacy.splitlines()])
            compose("up", "-d", "--wait", "--wait-timeout", "180", "worker-database-migrate", "identity-provider")
            compose("wait", "worker-database-migrate")
            prepare_evidence()
            wait_http(issuer + "/.well-known/openid-configuration", 200)
            bind_accounts(accounts, issuer)
            print(f"Arka data and manager logins are ready. Manager logins: users in {REALM}")
            print("Start the app with: docker compose --env-file .env.arka/compose.env up -d")
        finally:
            lock.close()
            (STATE / "setup.lock").unlink()


# Compose reads only the generated env file for this development installation.
COMMAND_ENV = {key: value for key, value in os.environ.items()
               if not key.upper().startswith(("ORGPILOT_", "COMPOSE_", "LLM_"))}


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        raise SystemExit(f"Arka setup stopped: {error}") from None
