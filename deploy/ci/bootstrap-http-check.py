"""Exercise real cookie-authenticated Backend HTTP requests on isolated loopback.
No Web UI or Cloudflare dependency. Never print response bodies, protocol URLs or secrets.
"""
import os
import secrets
import uuid
from playwright.sync_api import sync_playwright

origin = "http://localhost:5080"
session_path = origin + "/api/account/session"
setup_path = origin + "/api/account/first-install"
access_path = origin + "/api/account/configuration-access"


def require(condition, label):
    if not condition:
        raise AssertionError(label)
    print("PASS " + label, flush=True)


def sign_in(context, username, password):
    page = context.new_page()
    page.set_default_timeout(30_000)
    try:
        page.goto(origin + "/api/account/login", wait_until="domcontentloaded")
        page.locator("#username").fill(username)
        page.locator("#password").fill(password)
        page.locator("#kc-login").click()
        # The provider owns first-password change and its required profile fields.
        # Supply disposable profile data only when the actual provider requests it.
        changed = False
        for _ in range(4):
            page.wait_for_load_state("domcontentloaded")
            if page.url == session_path:
                break
            if page.locator("#password-new").is_visible():
                new_password = secrets.token_hex(24)
                page.locator("#password-new").fill(new_password)
                page.locator("#password-confirm").fill(new_password)
                page.locator("form").filter(has=page.locator("#password-new")).locator(
                    'input[type="submit"],button[type="submit"]').first.click()
                changed = True
            elif page.locator("#firstName").is_visible():
                page.locator("#firstName").fill("Acceptance")
                page.locator("#lastName").fill("Manager")
                if page.locator("#email").is_visible():
                    page.locator("#email").fill(username + "@example.invalid")
                page.locator("form").filter(has=page.locator("#firstName")).locator(
                    'input[type="submit"],button[type="submit"]').first.click()
                print("PASS Provider requested and completed disposable profile fields", flush=True)
            else:
                break
        page.wait_for_url(session_path, wait_until="domcontentloaded")
        require(changed, "Identity provider required a first password change")
        response = context.request.get(session_path)
        require(response.status == 200, "Real authenticated Backend cookie session")
        return response.json()
    finally:
        page.close()


def post(context, payload, token=None):
    headers = {"X-OrgPilot-Antiforgery": token} if token else {}
    return context.request.post(setup_path, data=payload, headers=headers).status


with sync_playwright() as playwright:
    browser = playwright.chromium.launch(args=["--no-proxy-server"])
    admin = browser.new_context()
    manager = browser.new_context()
    anonymous = browser.new_context()
    try:
        payload = {
            "operationId": str(uuid.uuid4()),
            "organizationName": "HTTP acceptance organization",
            "managerName": "HTTP acceptance manager",
            "username": "http-first-manager",
            "temporaryPassword": secrets.token_hex(24),
            "confirmed": True,
        }
        require(post(anonymous, payload) == 401, "Anonymous first-install HTTP request denied")
        require(anonymous.request.get(access_path).status == 401, "Anonymous configuration access denied")
        admin_session = sign_in(admin, os.environ["ORGPILOT_FIRST_ADMIN_USERNAME"],
                                os.environ["ORGPILOT_FIRST_ADMIN_PASSWORD"])
        require(admin_session["canManageAccounts"] is True and admin_session["managerId"] is None,
                "Deployment administrator has no manager identity")
        require(admin.request.get(access_path).status == 403,
                "Account administrator cannot configure organization as a manager")
        token = admin_session["antiforgeryToken"]
        require(post(admin, payload) == 400, "Authenticated setup without antiforgery is rejected")
        require(post(admin, dict(payload, confirmed=False), token) == 400,
                "Unconfirmed setup is rejected")
        require(post(admin, payload, token) == 204, "Authenticated confirmed first-install HTTP request completes")
        require(post(admin, payload, token) == 204, "Exact confirmed operation is idempotent over HTTP")
        require(post(admin, dict(payload, operationId=str(uuid.uuid4())), token) == 409,
                "A new first-install operation is refused after completion")
        require(admin.request.get(access_path).status == 403,
                "Completed setup does not grant administrator management authority")
        manager_session = sign_in(manager, payload["username"], payload["temporaryPassword"])
        require(manager_session["managerId"] is not None and manager_session["canManageAccounts"] is False,
                "First Senior Manager signs in as a separate management identity")
        require(manager.request.get(access_path).status == 204,
                "First Senior Manager has current configuration access without analytical snapshots")
        require(manager_session["dashboard"] is None and manager_session["pageAccess"] == "unavailable",
                "Configuration authority does not fabricate analytical availability")
        require(manager.request.get(origin + "/api/account/evidence?resource=Metrics&purpose=MonitorPerformance"
                                    "&scopeId=ORG").status == 409, "Evidence without a snapshot stays unavailable")
        require(post(manager, payload, manager_session["antiforgeryToken"]) == 403,
                "Senior Manager cannot exercise account administrator bootstrap authority")
    except Exception as exc:
        # A browser exception can contain OAuth state, a code or a form value.
        raise SystemExit(str(exc) if isinstance(exc, AssertionError)
                         else "Bootstrap HTTP acceptance failed: " + type(exc).__name__) from None
    finally:
        anonymous.close()
        manager.close()
        admin.close()
        browser.close()
