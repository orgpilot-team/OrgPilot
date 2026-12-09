"""Exercise real cookie-authenticated Backend HTTP requests on isolated loopback.
No Web UI or Cloudflare dependency. Never print response bodies, protocol URLs or secrets.
"""
import os
import secrets
import subprocess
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


def require_status(response, expected, label):
    require(response.status == expected,
            f"{label} (expected {expected}, received {response.status})")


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

        # Exercise the real browser session against every existing product command.
        # This installation intentionally has no analytical projection or eligible KPI.
        commands = [
            ("/questions", {"questionId": "http-question", "conversationId": "http-conversation",
                            "text": "Registered metric", "scopeId": "ORG", "resource": "metrics",
                            "mode": "registered", "measure": "KPI"}, 403),
            ("/documents/absent/revise", {"requestId": "http-revision", "feedback": "Revise"}, 409),
            ("/documents/absent/adopt", {"expectedCardVersion": 1}, 409),
            ("/decisions", {"id": str(uuid.uuid4()), "action": "Test", "affectedScopes": ["ORG"],
                            "deadline": "2099-01-01", "criterion": None}, 409),
            ("/decisions/from-report", {"sourceRef": "absent", "affectedScopes": ["ORG"]}, 409),
            ("/decisions/signals/close", {"reportId": "absent", "episodeId": "absent",
                                         "commandId": str(uuid.uuid4())}, 403),
            ("/decisions/signals/refer", {"reportId": "absent", "episodeId": "absent",
                                         "commandId": str(uuid.uuid4()), "recipientId": "absent"}, 403),
            ("/decisions/" + str(uuid.uuid4()) + "/review", {"review": None, "tasks": []}, 409),
        ]
        # Use explicit JSON media type so a malformed test payload cannot be
        # mistaken for an authorization result.
        question = commands[0][1]
        for route, body, expected in commands:
            url = origin + "/api/account" + route
            def send(context, csrf=None):
                headers = {"Content-Type": "application/json"}
                if csrf is not None:
                    headers["X-OrgPilot-Antiforgery"] = csrf
                return context.request.post(url, data=body, headers=headers, max_redirects=0)
            require_status(send(anonymous), 401, "Anonymous product command denied: " + route)
            require_status(send(admin, token), 403, "Unbound administrator product command denied: " + route)
            require_status(send(manager), 403, "Manager product command without antiforgery denied: " + route)
            require_status(send(manager, token), 403, "Cross-session antiforgery token denied: " + route)
            require_status(send(manager, manager_session["antiforgeryToken"]), expected,
                           "Authenticated invalid or unavailable command denied: " + route)
        for route in ("/questions/absent", "/documents/absent"):
            url = origin + "/api/account" + route
            require(anonymous.request.get(url).status == 401, "Anonymous job status denied: " + route)
            require(admin.request.get(url).status == 403, "Unbound administrator job status denied: " + route)
            require(manager.request.get(url).status == 404, "Unknown job status is not enumerable: " + route)
        worklist = manager.request.get(origin + "/api/account/decisions")
        require_status(worklist, 200, "Authorized manager reads decision worklist")
        require(worklist.json()["worklist"]["decisions"] == [],
                "Authorized manager reads empty decision worklist before data exists")

        # Positive admission against real HTTP, current authenticated identity and
        # durable PostgreSQL, with an explicitly synthetic projection and no model.
        subprocess.run(["bash", "deploy/ci/bootstrap-http-fixture.sh"], check=True)
        current = manager.request.get(session_path)
        require_status(current, 200, "Manager session after scoped fixture")
        current_session = current.json()
        require(current_session["dashboard"]["snapshotId"] == "http-command-fixture",
                "Manager session pins the approved organization and fixture snapshot")
        question_url = origin + "/api/account/questions"
        headers = {"Content-Type": "application/json",
                   "X-OrgPilot-Antiforgery": current_session["antiforgeryToken"]}
        accepted = manager.request.post(question_url, data=question, headers=headers, max_redirects=0)
        require_status(accepted, 202, "Authorized question commits a durable job")
        job_id = accepted.json()["jobId"]
        require(isinstance(job_id, str) and job_id.startswith("agent-"),
                "Question returns a durable job identifier")
        status_url = question_url + "/" + job_id
        ready = manager.request.get(status_url, max_redirects=0)
        require_status(ready, 200, "Submitting manager can read durable job status")
        status = ready.json()
        require(status["state"] == "ready" and status["answer"] is None
                and status["resultRef"] is None and status["validationReceiptRef"] is None,
                "A queued job never pretends to be a completed answer")
        retry = manager.request.post(question_url, data=question, headers=headers, max_redirects=0)
        require_status(retry, 202, "Exact question retry is accepted")
        require(retry.json()["jobId"] == job_id, "Exact retry returns the original durable job")
        require_status(manager.request.post(question_url, data=dict(question, text="Changed request"),
                                           headers=headers, max_redirects=0), 409,
                       "Changed payload with the same question identity conflicts")
        require_status(manager.request.post(question_url, data=dict(question, questionId="http-next-question"),
                                           headers=headers, max_redirects=0), 409,
                       "Concurrent question cannot change a pending conversation")
        require_status(admin.request.get(status_url, max_redirects=0), 403,
                       "Unbound account cannot read the known job")
        require_status(anonymous.request.get(status_url, max_redirects=0), 401,
                       "Anonymous account cannot read the known job")
    except Exception as exc:
        # A browser exception can contain OAuth state, a code or a form value.
        raise SystemExit(str(exc) if isinstance(exc, AssertionError)
                         else "Bootstrap HTTP acceptance failed: " + type(exc).__name__) from None
    finally:
        anonymous.close()
        manager.close()
        admin.close()
        browser.close()
