"""Prepare Arka managers and real dashboard evidence in the local OrgPilot Compose project."""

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
STATE = ROOT / "output" / "arka-dev-setup"
SETTINGS = STATE / "compose.env"
ACCOUNTS = STATE / "accounts.json"
REALM = STATE / "orgpilot-realm.json"
FIXTURE_DONE = STATE / "evidence-ready"
MANAGERS = ROOT / "docs" / "arka_dataset" / "org" / "managers.csv"
PORTS = {"ORGPILOT_API_PORT": "15080", "ORGPILOT_WEB_PORT": "15081",
         "ORGPILOT_IDENTITY_PORT": "8081", "ORGPILOT_POSTGRES_PORT": "5432"}
SECRET_NAMES = (
    "POSTGRES_PASSWORD", "MIGRATOR_PASSWORD", "API_PASSWORD", "WORKER_PASSWORD",
    "AGENT_RUNTIME_PASSWORD", "IDENTITY_DB_PASSWORD", "OIDC_CLIENT_SECRET",
    "OIDC_PROVISION_SECRET", "FIRST_ADMIN_PASSWORD",
)
COMPOSE = ["docker", "compose", "--project-name", "orgpilot", "--env-file", str(SETTINGS),
           "-f", "compose.yaml", "-f", "deploy/compose.product-login.yaml",
           "-f", "deploy/dev-setup/compose.yaml"]


def command(args, *, capture=False, sql=None):
    result = subprocess.run(args, cwd=ROOT, env=COMMAND_ENV, input=sql, text=True, encoding="utf-8",
                            check=True, stdout=subprocess.PIPE if capture else None)
    return result.stdout.strip() if capture else None


def compose(*args):
    command([*COMPOSE, *args])


def postgres(sql, *, identity=False):
    service, user, database = ("identity-database", "orgpilot_identity", "orgpilot_identity") if identity else (
        "postgresql", "orgpilot_admin", "orgpilot")
    return command([*COMPOSE, "exec", "-T", service, "psql", "-XAt", "-U", user, "-d", database,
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


def prepare_inputs(reset=False):
    with MANAGERS.open(encoding="utf-8-sig", newline="") as source:
        managers = [row["manager_id"] for row in csv.DictReader(source)]
    if not managers or len(managers) != len(set(managers)) or not all(
            re.fullmatch(r"M[0-9]+", manager) for manager in managers):
        raise ValueError("The Arka dataset contains invalid manager IDs.")

    local_settings = read_settings(ROOT / ".env")
    ports = {name: local_settings.get(name, default) for name, default in PORTS.items()}
    if not all(value.isascii() and value.isdigit() and 1 <= int(value) <= 65535 for value in ports.values()):
        raise ValueError("The local Compose ports must be numeric TCP ports.")
    settings = read_settings(SETTINGS)
    if not reset and any(name in settings and settings[name] != port for name, port in ports.items()):
        raise ValueError("The local ports changed. Run with --reset-arka to reimport the development realm.")
    for name in SECRET_NAMES:
        key = "ORGPILOT_" + name
        settings.setdefault(key, secrets.token_hex(24))
    settings.update(ports)
    settings.update(ORGPILOT_FIRST_ADMIN_USERNAME="arka-account-admin",
                    ORGPILOT_FIRST_ADMIN_EMAIL="arka-account-admin@example.invalid",
                    ORGPILOT_API_ORIGIN=f"http://localhost:{ports['ORGPILOT_API_PORT']}")
    # The acceptance fixture evaluates reference day 90 on business day 91.
    today = datetime.now(timezone(timedelta(hours=3, minutes=30))).date()
    settings.setdefault("ORGPILOT_FIRST_BUSINESS_DAY", (today - timedelta(days=91)).isoformat())
    write_private(SETTINGS, "".join(f"{key}={value}\n" for key, value in settings.items()))

    accounts = json.loads(ACCOUNTS.read_text(encoding="utf-8")) if ACCOUNTS.exists() else []
    if accounts and sorted(account["managerId"] for account in accounts) != sorted(managers):
        if not reset:
            raise ValueError("The Arka manager list changed. Recreate this development dataset with --reset-arka.")
        accounts = []
    if not accounts:
        accounts = [{"managerId": manager, "username": manager.lower(), "subject": str(uuid4()),
                     "password": secrets.token_hex(20)} for manager in managers]
        write_private(ACCOUNTS, json.dumps(accounts, indent=2) + "\n")

    realm = json.loads((ROOT / "deploy/keycloak/orgpilot-realm.json").read_text(encoding="utf-8"))
    web_client = next(client for client in realm["clients"] if client["clientId"] == "orgpilot-web")
    origins = (settings["ORGPILOT_API_ORIGIN"], f"http://localhost:{ports['ORGPILOT_WEB_PORT']}")
    web_client["redirectUris"] = [origin + "/signin-oidc" for origin in origins]
    web_client["attributes"]["post.logout.redirect.uris"] = "##".join(
        origin + "/signout-callback-oidc" for origin in origins)
    realm["users"].extend({"id": account["subject"], "username": account["username"], "enabled": True,
                           "email": account["username"] + "@example.invalid", "emailVerified": True,
                           "firstName": "Arka", "lastName": account["managerId"],
                           "credentials": [{"type": "password", "temporary": False,
                                            "value": "${ARKA_DEV_PASSWORD_" + account["managerId"] + "}"}]}
                          for account in accounts)
    write_private(STATE / "identity.env", "".join(f"ARKA_DEV_PASSWORD_{account['managerId']}={account['password']}\n"
                                                   for account in accounts))
    write_private(REALM, json.dumps(realm, indent=2) + "\n")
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
        except TimeoutError:
            pass
        time.sleep(2)
    raise ValueError(f"Timed out waiting for HTTP {expected} at {url}.")


def prepare_evidence():
    projections = int(postgres("SELECT count(*) FROM scoped_evidence.projections;"))
    if not projections or not FIXTURE_DONE.exists():
        print("Preparing pinned Arka evidence with the existing Worker acceptance command.", flush=True)
        postgres((ROOT / "deploy/postgresql/scoped-evidence-reader.sql").read_text(encoding="utf-8"))
        compose("run", "--rm", "--no-deps", "analytics-acceptance",
                "--check-workflow-browser-fixture", "--isolated-empty-database")
        FIXTURE_DONE.touch()


def bind_accounts(accounts, issuer):
    # Bind the imported Keycloak subjects only after checking both stores.
    users = postgres("""SELECT u.username || '|' || u.id FROM user_entity u
        JOIN realm r ON r.id = u.realm_id WHERE r.name = 'orgpilot' AND u.enabled;""", identity=True)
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
            web = f"http://localhost:{ports['ORGPILOT_WEB_PORT']}"
            issuer = f"http://localhost:{ports['ORGPILOT_IDENTITY_PORT']}/realms/orgpilot"
            compose("config", "--quiet")
            compose("build", "database-migrate", "worker-database-migrate", "analytics-acceptance",
                    "backend-api", "web-app")
            if args.reset_arka:
                compose("down", "--volumes")
                FIXTURE_DONE.unlink(missing_ok=True)
            compose("stop", "scheduler-replay", "background-worker")
            legacy = command(["docker", "ps", "-q", "--filter", "label=com.docker.compose.project=orgpilot-dev-identity",
                              "--filter", "label=com.docker.compose.service=identity-provider"], capture=True)
            if legacy:
                command(["docker", "stop", *legacy.splitlines()])
            compose("up", "-d", "--wait", "--wait-timeout", "180", "worker-database-migrate", "identity-provider")
            compose("wait", "worker-database-migrate")
            prepare_evidence()
            wait_http(issuer + "/.well-known/openid-configuration", 200)
            bind_accounts(accounts, issuer)
            compose("up", "-d", "--wait", "--wait-timeout", "180", "web-app", "keycloak-loopback")
            wait_http(web + "/api/account/session", 401)
            wait_http(web + "/api/account/login", 302)
            print(f"Arka is ready at {web}/dashboard. Manager credentials: {ACCOUNTS}")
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
