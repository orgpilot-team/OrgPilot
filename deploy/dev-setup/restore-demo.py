"""Install the supplied DIDRAH demo as-is in a fresh local OrgPilot checkout."""

import argparse
import hashlib
import io
import json
import os
import re
import secrets
import socket
import subprocess
import tempfile
import time
import zipfile
from pathlib import Path

from setup import COMMAND_ENV, ROOT, wait_http

PACKAGE = ROOT / "tmp" / "DIDRAH-Handoff-Minimal.zip"
DIGEST = "d589eec18ab8b27392b454eabe6f7a5dce7068529c370e88ce1f89716f6f2440"
POSTGRES = "postgres:18.7"
NODE = "node:22.20.0-bookworm-slim"
ARCHIVE_HASHES = {
    "units": "bec322243c081949760cd365732185331f19ead6960b4ffb43eaab2c0098ad93",
    "teams": "e31c28eeef5a274d51bbba1cdb6dfafc2194b1b45d551047b331d70fcac07dd0",
}
VOLUMES = {"POSTGRES": "postgres-data", "IDENTITY": "identity-data",
           "ARCHIVE": "protected-archive", "SUBMISSION": "report-submission"}
COMPOSE = ("compose", "--project-name", "orgpilot", "--env-file", ".env.arka/compose.env",
           "-f", "compose.yaml", "-f", "compose.override.yaml")
# Keep the key and plaintext off the command line and filesystem. Node is already
# needed for the development web container. No plaintext is emitted before final().
DECRYPT = """
const data = require('fs').readFileSync(0);
const cipher = require('crypto').createDecipheriv('aes-256-gcm', data.subarray(0,32), data.subarray(32,44));
cipher.setAuthTag(data.subarray(-16));
process.stdout.write(Buffer.concat([cipher.update(data.subarray(44,-16)), cipher.final()]));
"""


def docker(*args, data=None, visible=False, env=COMMAND_ENV):
    result = subprocess.run(["docker", *args], cwd=ROOT, env=env, input=data, check=True,
                            stdout=None if visible else subprocess.PIPE,
                            stderr=None if visible else subprocess.PIPE)
    return result.stdout


def read_package(path):
    raw = path.read_bytes()
    if hashlib.sha256(raw).hexdigest() != DIGEST:
        raise ValueError("Unexpected ZIP SHA-256. Obtain the original minimal demo package.")
    return zipfile.ZipFile(io.BytesIO(raw))


def decrypt(package, key, name):
    try:
        return docker("run", "--rm", "-i", "--log-driver=none", "--network", "none", NODE, "node", "-e", DECRYPT,
                      data=key + package.read(name + ".enc"))
    except subprocess.CalledProcessError:
        raise ValueError(f"Cannot authenticate {name}. Check the key and Docker image {NODE}.") from None


def check_checkout(root):
    for name in (".env.arka", "compose.override.yaml", "compose.override.yml",
                 "docker-compose.override.yml", "docker-compose.override.yaml"):
        if os.path.lexists(root / name):
            raise ValueError(f"{name} already exists. Use a fresh checkout. No files replaced.")


def check_project():
    for resource in ("container", "network", "volume"):
        args = ["container", "ls", "-a"] if resource == "container" else [resource, "ls"]
        if docker(*args, "-q", "--filter", "label=com.docker.compose.project=orgpilot").strip():
            raise ValueError(f"Existing orgpilot {resource} detected. Use a separate Docker environment.")
    for port in (5432, 8081, 15080, 15081):
        with socket.socket() as sock:
            try:
                sock.bind(("127.0.0.1", port))
            except OSError:
                raise ValueError(f"Local port {port} is unavailable.") from None


def settings(source):
    prefix = "orgpilot-demo-" + secrets.token_hex(8)
    for key, label in VOLUMES.items():
        name = f"ORGPILOT_{key}_VOLUME"
        source, count = re.subn(f"^{name}=.*$", f"{name}={prefix}-{label}", source, flags=re.MULTILINE)
        if count != 1:
            raise ValueError(f"Invalid volume setting {name}.")
    return source


def prepare_services(config):
    # Validate and build before leaving any installation files behind.
    # Pin both database services to the dump's server version.
    override = config["override"].replace("\nservices:\n", f"\nservices:\n  postgresql:\n    image: {POSTGRES}\n"
                                           f"  identity-database:\n    image: {POSTGRES}\n", 1)
    env = settings(config["env"])
    with tempfile.TemporaryDirectory(dir=ROOT, prefix=".env.demo-") as directory:
        temp = Path(directory)
        (temp / "compose.env").write_bytes(env.encode())
        (temp / "override.yaml").write_bytes(override.encode())
        compose = ("compose", "--project-name", "orgpilot", "--env-file", str(temp / "compose.env"),
                   "-f", "compose.yaml", "-f", str(temp / "override.yaml"))
        merged = json.loads(docker(*compose, "config", "--format", "json"))
        for name in ("postgresql", "identity-database"):
            if merged["services"][name]["image"] != POSTGRES:
                raise ValueError("Unexpected database image.")
        if merged["services"]["web-app"].get("image") != NODE:
            raise ValueError("Unexpected web development image.")
        print("Building services. The first build may take several minutes.", flush=True)
        docker(*compose, "build", "backend-api", "agent-runtime", "identity-provider", visible=True)
        docker(*compose, "pull", "--policy", "missing", "postgresql", "keycloak-loopback", visible=True)
    check_project()
    state = ROOT / ".env.arka"
    state.mkdir(mode=0o700)
    for path, content, mode in [(state / "compose.env", env, 0o600),
                                (state / "orgpilot-realm.json", config["realm"], 0o644),
                                (ROOT / "compose.override.yaml", override, 0o600)]:
        with os.fdopen(os.open(path, os.O_CREAT | os.O_EXCL | os.O_WRONLY, mode), "wb") as stream:
            stream.write(content.encode())
    return {key: merged["volumes"][label]["name"] for key, label in VOLUMES.items()}


def restore_database(mount, user, roles, dump, check):
    # The normal Compose init scripts would create conflicting roles.
    name = "didrah-bootstrap-" + secrets.token_hex(8)
    docker("run", "--rm", "-d", "--log-driver=none", "--network", "none", "--name", name,
           "-e", "POSTGRES_USER=" + user, "-e", "POSTGRES_DB=postgres", "-e", "POSTGRES_PASSWORD",
           "--mount", mount, POSTGRES, env={**COMMAND_ENV, "POSTGRES_PASSWORD": secrets.token_hex(32)})
    try:
        for _ in range(90):
            try:
                docker("exec", name, "pg_isready", "-h", "127.0.0.1", "-U", user, "-d", "postgres")
                break
            except subprocess.CalledProcessError:
                time.sleep(1)
        else:
            raise ValueError("Database bootstrap timed out.")
        docker("exec", "-i", name, "psql", "-X", "-v", "ON_ERROR_STOP=1", "-U", user, "-d", "postgres", data=roles)
        docker("exec", "-i", name, "pg_restore", "-e", "-C", "-U", user, "-d", "postgres", data=dump)
        database, sql = check
        if docker("exec", name, "psql", "-XAt", "-U", user, "-d", database, "-c", sql).strip() != b"t":
            raise ValueError(f"Demo data check failed for {database}.")
    finally:
        docker("stop", name)


PRODUCT = ("orgpilot", """
    SELECT count(DISTINCT manager_id)=2 FROM identity_access.manager_bindings
    WHERE manager_id IN ('M01','M04')
""")
IDENTITY = ("orgpilot_identity", """
    SELECT count(DISTINCT u.username)=2 FROM user_entity u JOIN realm r ON r.id=u.realm_id
    WHERE r.name='orgpilot' AND u.enabled AND u.username IN ('m01','m04')
""")


def archive_inputs():
    inputs = []
    for name, digest in ARCHIVE_HASHES.items():
        data = subprocess.check_output(["git", "show", f"HEAD:docs/arka_dataset/org/{name}.csv"], cwd=ROOT)
        if hashlib.sha256(data).hexdigest() != digest:
            raise ValueError(f"{name}.csv differs from the demo. Check the demo/evaluation checkout.")
        inputs.append(data)
    return inputs


def install(files, inputs):
    volumes = prepare_services(json.loads(files["config"]))
    # Let Compose create and label the fresh named volumes without running migrations.
    docker(*COMPOSE, "up", "--no-deps", "--no-build", "--no-start", "postgresql", "identity-database",
           "backend-api", visible=True)
    for service, volume, user, check in [
            ("postgresql", "POSTGRES", "orgpilot_admin", PRODUCT),
            ("identity-database", "IDENTITY", "orgpilot_identity", IDENTITY)]:
        print(f"Restoring and verifying {service}...", flush=True)
        restore_database(f"type=volume,src={volumes[volume]},dst=/var/lib/postgresql", user,
                         files[service + ".roles"], files[service + ".dump"], check)
    for data in inputs:
        digest = hashlib.sha256(data).hexdigest()
        docker("run", "--rm", "-i", "--network", "none", "-v", volumes["ARCHIVE"] + ":/archive",
               "-v", volumes["SUBMISSION"] + ":/submission", POSTGRES, "sh", "-ec",
               'chown 1654:1654 /archive /submission; cat > "/archive/$1"', "sh", digest, data=data)
    (ROOT / ".env.arka" / "demo-restored").write_text(json.dumps(volumes), encoding="ascii")
    start()


def start():
    for services in [("postgresql", "identity-database"), ("identity-provider",),
                     ("backend-api", "agent-runtime"), ("keycloak-loopback", "web-app")]:
        docker(*COMPOSE, "up", "-d", "--wait", "--wait-timeout", "300", "--no-deps", "--no-build",
               *services, visible=True)
        if "identity-provider" in services:
            wait_http("http://localhost:8081/realms/orgpilot/.well-known/openid-configuration", 200)
    wait_http("http://localhost:15080/health/ready", 200)
    wait_http("http://localhost:15081/", 200)
    print("Open http://localhost:15081/  |  m01 and m04 passwords: .env.arka/orgpilot-realm.json (users)")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="Authenticate the package only. No installation.")
    args = parser.parse_args()
    endpoint = COMMAND_ENV.get("DOCKER_HOST")
    if COMMAND_ENV.get("DOCKER_CONTEXT") or not endpoint:
        endpoint = docker("context", "inspect", "--format", "{{.Endpoints.docker.Host}}").decode().strip()
    if not endpoint.startswith(("npipe://", "unix://")) or docker("info", "--format", "{{.OSType}}").strip() != b"linux":
        raise ValueError("Start a local Docker Engine with Linux containers.")
    if not args.check:
        marker = ROOT / ".env.arka" / "demo-restored"
        if marker.is_file():
            saved = json.loads(marker.read_text(encoding="ascii"))
            current = json.loads(docker(*COMPOSE, "config", "--format", "json"))
            available = docker("volume", "ls", "-q", "--filter",
                               "label=com.docker.compose.project=orgpilot").decode().splitlines()
            if any(saved.get(key) != current["volumes"][label]["name"] or saved.get(key) not in available
                   for key, label in VOLUMES.items()):
                raise ValueError("Restored volumes missing or different. Check the original Docker context.")
            print("Demo already restored. Starting existing services only.", flush=True)
            start()
            return
        check_checkout(ROOT)
    with read_package(PACKAGE) as package:
        key = bytes.fromhex(PACKAGE.with_suffix(".key").read_text(encoding="utf-8-sig").strip())
        if len(key) != 32:
            raise ValueError("Invalid demo key length.")
        if not args.check:
            check_project()
        inputs = archive_inputs()
        print("Checking encrypted configuration and database backups...", flush=True)
        files = {name: decrypt(package, key, name) for name in
                 ("config", "postgresql.roles", "postgresql.dump", "identity-database.roles", "identity-database.dump")}
        if args.check:
            print("Verified package SHA-256, all five AES-GCM payloads and Git inputs.")
            return
        install(files, inputs)


if __name__ == "__main__":
    try:
        main()
    except subprocess.CalledProcessError as error:
        raise SystemExit(f"Demo stopped: {error.cmd[0]} {error.cmd[1]} failed (exit {error.returncode}). "
                         "Check Docker Desktop, available disk space and image access.") from None
    except (OSError, ValueError, zipfile.BadZipFile) as error:
        raise SystemExit(f"Demo stopped: {error}") from None
