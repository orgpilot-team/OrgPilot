"""Exercise real cookie-authenticated Backend HTTP requests on isolated loopback.
No Web UI or Cloudflare dependency. Never print response bodies, protocol URLs or secrets.
"""
import os
import hashlib
import json
import secrets
import subprocess
import uuid
from datetime import datetime, timedelta, timezone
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
            ("/decisions/from-report", {"sourceRef": "absent", "affectedScopes": ["ORG"]}, 403),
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
        # Reproduce the explicit synthetic fixture's canonical definition identity.
        # This is transport coverage, not an assertion of real business parity.
        base_payload = {"Id": "", "KpiId": "HTTP_TARGET", "EntityId": "ORG", "Name": "HTTP_TARGET",
                        "Unit": "count", "Direction": 1, "Rule": "threshold", "Target": 20, "Warn": 18,
                        "Crit": 15, "EscalateAfterDays": 0, "Dimension": None, "Owner": current_session["managerId"],
                        "Precision": 0, "ReferenceSql": "SELECT 1", "PostgreSql": "SELECT 1",
                        "Dependencies": ["http-fixture"], "Window": 0, "DictionaryHash": "a" * 64}
        threshold_base = hashlib.sha256(json.dumps(base_payload, separators=(",", ":")).encode()).hexdigest()
        # Personal priority is a product configuration command, not an Agent job.
        priority_url = origin + "/api/account/configuration/priority"
        priority_headers = {"X-OrgPilot-Antiforgery": current_session["antiforgeryToken"]}
        priority_request = {"commandId": str(uuid.uuid4()), "orderedKpiIds": ["HTTP_TARGET", "HTTP_GUARD"]}
        def preview_priority(context, body, csrf=None):
            return context.request.post(priority_url + "/preview", data=body,
                                        headers=csrf or {}, max_redirects=0)
        require_status(preview_priority(anonymous, priority_request), 401, "Anonymous priority preview refused")
        require_status(preview_priority(admin, priority_request, {"X-OrgPilot-Antiforgery": token}), 403,
                       "Account administrator cannot configure personal priority")
        require_status(preview_priority(manager, priority_request), 403, "Priority preview requires antiforgery")
        require_status(preview_priority(manager, dict(priority_request, orderedKpiIds=["unknown"]), priority_headers),
                       409, "Unknown priority KPI is refused at runtime")
        require_status(preview_priority(manager, dict(priority_request, orderedKpiIds=["HTTP_TARGET", "HTTP_TARGET"]),
                                        priority_headers), 409, "Duplicate KPI is refused")
        preview = preview_priority(manager, priority_request, priority_headers)
        require_status(preview, 200, "Authorized manager previews exact personal priority")
        proposal = preview.json()
        require(proposal["orderedKpiIds"] == priority_request["orderedKpiIds"]
                and proposal["basePriorityId"] is None and len(proposal["candidateId"]) == 64,
                "Preview is bound to the exact priority and its base")
        retry = preview_priority(manager, priority_request, priority_headers)
        require_status(retry, 200, "Identical preview is idempotent")
        require(retry.json() == proposal, "Retry returns the same immutable candidate")
        require_status(preview_priority(manager, dict(priority_request, orderedKpiIds=["HTTP_GUARD"]),
                                        priority_headers), 409, "Command ID cannot be reused with changed priorities")
        competing = preview_priority(manager, {"commandId": str(uuid.uuid4()), "orderedKpiIds": ["HTTP_GUARD"]},
                                     priority_headers)
        require_status(competing, 200, "Another unconfirmed proposal has the same base")
        confirmation = {"candidateId": proposal["candidateId"], "confirmed": True}
        def confirm_priority(context, body, csrf=None):
            return context.request.post(priority_url + "/confirm", data=body,
                                        headers=csrf or {}, max_redirects=0)
        require_status(confirm_priority(manager, confirmation), 403, "Confirmation requires antiforgery")
        require_status(confirm_priority(admin, confirmation, {"X-OrgPilot-Antiforgery": token}), 403,
                       "Another account cannot confirm the proposal")
        require_status(confirm_priority(manager, dict(confirmation, confirmed=False), priority_headers), 400,
                       "Unconfirmed proposal is refused")
        require_status(confirm_priority(manager, confirmation, priority_headers), 204,
                       "Explicit confirmation schedules personal priority")
        require_status(confirm_priority(manager, confirmation, priority_headers), 204,
                       "Exact confirmation retry is idempotent")
        require_status(confirm_priority(manager, {"candidateId": competing.json()["candidateId"], "confirmed": True},
                                        priority_headers), 409, "Competing same-base revision cannot overwrite approval")

        # Authenticated runtime threshold preview and same-manager confirmation.
        threshold_url = origin + "/api/account/configuration/threshold"
        threshold_request = {"commandId": str(uuid.uuid4()), "kpiId": "HTTP_TARGET", "entityId": "ORG",
                             "currentDefinitionId": threshold_base, "target": "21.125", "warn": "18"}
        def threshold_post(context, action, body, csrf=None):
            return context.request.post(threshold_url + "/" + action, data=body,
                                        headers=csrf or {}, max_redirects=0)
        require_status(threshold_post(anonymous, "preview", threshold_request), 401, "Anonymous threshold denied")
        require_status(threshold_post(admin, "preview", threshold_request, {"X-OrgPilot-Antiforgery": token}),
                       403, "Unbound administrator threshold denied")
        require_status(threshold_post(manager, "preview", threshold_request), 403, "Threshold requires antiforgery")
        require_status(threshold_post(manager, "preview", dict(threshold_request, entityId="other-scope"),
                                      priority_headers), 403, "Threshold outside authorized scope denied")
        require_status(threshold_post(manager, "preview", dict(threshold_request, currentDefinitionId="0"*64),
                                      priority_headers), 409, "Stale threshold version denied")
        require_status(threshold_post(manager, "preview", dict(threshold_request, warn="14"),
                                      priority_headers), 409, "Invalid threshold ordering denied")
        require_status(threshold_post(manager, "preview", dict(threshold_request, target="1e2"),
                                      priority_headers), 400, "Inexact wire decimal denied")
        require_status(threshold_post(manager, "preview", {k: v for k, v in threshold_request.items() if k != "warn"},
                                      priority_headers), 400, "Omitted warning is not treated as explicit null")
        require_status(threshold_post(manager, "preview",
            {k: v for k, v in threshold_request.items() if k != "target"}, priority_headers),
            400, "Omitted target is not treated as explicit null")
        require_status(threshold_post(manager, "preview", dict(threshold_request, target=21.125),
                                      priority_headers), 400, "JSON numbers cannot bypass lossless threshold strings")
        require_status(threshold_post(manager, "preview", dict(threshold_request, warn=None),
                                      priority_headers), 409, "Explicit null warning cannot remove a critical threshold pair")
        threshold = threshold_post(manager, "preview", threshold_request, priority_headers)
        require_status(threshold, 200, "Manager previews exact new threshold version")
        threshold_proposal = threshold.json()
        require(threshold_proposal["previousTarget"] == "20" and threshold_proposal["target"] == "21.125"
                and threshold_proposal["currentDefinitionId"] == threshold_base
                and threshold_proposal["definitionId"] != threshold_base
                and len(threshold_proposal["definitionId"]) == 64
                and threshold_proposal["effectiveDay"] == proposal["effectiveDay"],
                "Preview binds immutable definition and trusted D+1 with exact decimals")
        repeated = threshold_post(manager, "preview", threshold_request, priority_headers)
        require_status(repeated, 200, "Threshold preview is idempotent")
        require(repeated.json() == threshold_proposal, "Threshold retry preserves exact preview")
        competing_threshold = threshold_post(manager, "preview",
            dict(threshold_request, commandId=str(uuid.uuid4()), target="22"), priority_headers)
        require_status(competing_threshold, 200, "Competing threshold preview remains inactive")
        confirmation = {"candidateId": threshold_proposal["candidateId"], "confirmed": True}
        require_status(threshold_post(manager, "confirm", confirmation), 403, "Threshold confirmation requires antiforgery")
        require_status(threshold_post(admin, "confirm", confirmation, {"X-OrgPilot-Antiforgery": token}),
                       403, "Another identity cannot confirm threshold")
        require_status(threshold_post(manager, "confirm", dict(confirmation, confirmed=False), priority_headers),
                       400, "Explicit threshold confirmation required")
        require_status(threshold_post(manager, "confirm", confirmation, priority_headers), 204,
                       "Manager confirms and schedules exact threshold version")
        require_status(threshold_post(manager, "confirm", confirmation, priority_headers), 204,
                       "Threshold confirmation retry is idempotent")
        require_status(threshold_post(manager, "confirm",
            {"candidateId": competing_threshold.json()["candidateId"], "confirmed": True}, priority_headers),
            409, "Competing same-day threshold cannot replace scheduled version")

        # Management-only reads and writes reuse the verified current organization,
        # not the historical analytical projection. The separate service lifecycle
        # advances the isolated trusted clock for positive D+1 organization/availability.
        management_url = origin + "/api/account/configuration/management"
        def management_post(context, action, body, csrf=None):
            return context.request.post(management_url + "/" + action, data=body,
                                        headers=csrf or {}, max_redirects=0)
        def management_get(context, path, params=None):
            return context.request.get(management_url + "/" + path, params=params or {}, max_redirects=0)
        require_status(management_get(anonymous, "organization"), 401, "Anonymous management read denied")
        require_status(management_get(admin, "organization"), 403, "Unbound administrator management read denied")
        organization = management_get(manager, "organization")
        require_status(organization, 200, "Senior Manager reads current organization for manual configuration")
        org = organization.json()
        require(org["organizationVersion"] == current_session["dashboard"]["organizationVersion"]
                and len(org["units"]) == 1 and org["units"][0]["id"] == "ORG"
                and len(org["levelDefinitions"]) == 3, "Management reads the approved organization and configured levels")
        require_status(management_get(admin, "kpis", {"mode": "active"}), 403, "Administrator cannot read configuration SQL")
        first_page = management_get(manager, "kpis", {"mode": "active", "limit": 1})
        require_status(first_page, 200, "Senior Manager reads bounded current KPI catalog")
        first_catalog = first_page.json()
        require(len(first_catalog["items"]) == 1 and first_catalog["nextCursor"] is not None,
                "Catalog page is bounded and has a continuation cursor")
        require_status(management_get(manager, "kpis", {"mode": "active", "after": first_catalog["nextCursor"]}),
                       400, "Catalog continuation requires current configuration version")
        require_status(management_get(manager, "kpis", {"mode": "active", "after": first_catalog["nextCursor"],
                       "expectedVersion": "stale"}), 409, "Stale catalog continuation is rejected")
        second_page = management_get(manager, "kpis", {"mode": "active", "limit": 1,
                       "after": first_catalog["nextCursor"], "expectedVersion": first_catalog["configurationVersion"]})
        require_status(second_page, 200, "Catalog continuation preserves configuration version")
        target_row = second_page.json()["items"][0]
        require(target_row["kpiId"] == "HTTP_TARGET" and target_row["definitionId"] == threshold_base
                and target_row["sql"] == "SELECT 1" and target_row["target"] == "20"
                and target_row["status"] == "registered" and not target_row["disabled"],
                "Management catalog returns exact currently approved SQL and thresholds, not next-day proposal")
        certified = management_get(manager, "kpis", {"mode": "certified"})
        require_status(certified, 200, "Senior Manager can discover certified registration options")
        require(certified.json()["items"] == [], "Already registered KPI identities are not new registration options")
        require_status(management_get(manager, "kpis", {"mode": "active", "limit": 101}),
                       400, "Catalog page limit is enforced")
        organization_draft = {"commandId": str(uuid.uuid4()), "baseVersion": org["organizationVersion"],
                              "units": org["units"], "teams": org["teams"],
                              "managers": org["managers"], "staff": org["staff"]}
        require_status(management_post(manager, "organization/preview", organization_draft),
                       403, "Organization preview requires antiforgery")
        require_status(management_post(admin, "organization/preview", organization_draft,
                       {"X-OrgPilot-Antiforgery": token}), 403, "Unbound administrator cannot propose organization")
        org_preview = management_post(manager, "organization/preview", organization_draft, priority_headers)
        require_status(org_preview, 200, "Senior Manager previews exact organization proposal over HTTP")
        org_confirm = {"candidateId": org_preview.json()["candidateId"], "confirmed": True}
        require_status(management_post(manager, "organization/confirm", org_confirm, priority_headers), 409,
                       "Organization confirmation cannot invalidate already scheduled operational changes")
        native_request = {"commandId": str(uuid.uuid4()), "kpiId": "P_HTTP_SESSIONS", "entityId": "ORG",
                          "currentDefinitionId": None, "certifiedDefinitionId": None, "certifiedReceiptId": None,
                          "name": "Sessions", "unit": "count",
                          "sql": "SELECT date AS d, SUM(sessions) AS value FROM web_sessions GROUP BY date",
                          "direction": 1, "target": "20", "warn": "18", "crit": "15",
                          "escalateAfterDays": 2, "precision": 0}
        require_status(management_post(anonymous, "kpi/preview", native_request), 401, "Anonymous KPI management denied")
        require_status(management_post(manager, "kpi/preview", native_request), 403, "KPI management requires antiforgery")
        require_status(management_post(manager, "kpi/preview", dict(native_request, sql="SELECT pg_sleep(10)"),
                       priority_headers), 409, "Unsupported SQL rejected before registration")
        native_preview = management_post(manager, "kpi/preview", native_request, priority_headers)
        require_status(native_preview, 200, "Senior Manager previews native SQL through authenticated HTTP")
        native_candidate = native_preview.json()
        require(native_candidate["sql"] == native_request["sql"] and native_candidate["validationMode"] == "product-native-v1"
                and native_candidate["effectiveDay"] == threshold_proposal["effectiveDay"],
                "Native HTTP preview binds validated SQL and trusted effective day")
        native_confirm = {"candidateId": native_candidate["candidateId"], "confirmed": True}
        require_status(management_post(manager, "kpi/confirm", native_confirm), 403, "Native confirmation requires antiforgery")
        require_status(management_post(admin, "kpi/confirm", native_confirm, {"X-OrgPilot-Antiforgery": token}),
                       403, "Administrator cannot confirm native KPI")
        require_status(management_post(manager, "kpi/confirm", dict(native_confirm, confirmed=False),
                       priority_headers), 400, "Native confirmation requires explicit confirmation")
        require_status(management_post(manager, "kpi/confirm", native_confirm, priority_headers),
                       204, "Senior Manager registers and schedules exact native definition via HTTP")
        require_status(management_post(manager, "kpi/confirm", native_confirm, priority_headers),
                       204, "Native confirmation is idempotent")
        availability_request = {"commandId": str(uuid.uuid4()), "kpiId": "P_HTTP_SESSIONS", "entityId": "ORG",
                                "currentDefinitionId": native_candidate["definitionId"], "disabled": True}
        require_status(management_post(manager, "availability/preview", availability_request, priority_headers),
                       409, "Next-day native registration cannot be disabled before activation")
        require_status(management_post(manager, "availability/preview", dict(availability_request, kpiId="HTTP_TARGET",
                       currentDefinitionId=threshold_base), priority_headers), 409, "Availability cannot overwrite an already scheduled threshold revision")

        # The loopback transport fixture has a scoped projection but no real
        # ingestion batches for this native aggregate. It must not fabricate points.
        live_request={"scopeId":"ORG","sql":native_request["sql"],"expectedSnapshotId":"http-command-fixture",
                      "from":"2026-11-30","through":"2026-11-30"}
        require_status(management_post(anonymous,"kpi/sql-preview",live_request),401,"Anonymous live SQL preview denied")
        require_status(management_post(manager,"kpi/sql-preview",live_request),403,"Live preview requires antiforgery")
        require_status(management_post(admin,"kpi/sql-preview",live_request,{"X-OrgPilot-Antiforgery":token}),
                       403,"Unbound administrator cannot read native preview")
        require_status(management_post(manager,"kpi/sql-preview",dict(live_request,sql="SELECT pg_sleep(10)"),priority_headers),
                       409,"Native preview rejects unapproved SQL")
        require_status(management_post(manager,"kpi/sql-preview",dict(live_request,expectedSnapshotId="stale"),priority_headers),
                       409,"Live preview requires the exact current projection")
        live=management_post(manager,"kpi/sql-preview",live_request,priority_headers)
        require_status(live,200,"Live preview explicitly handles absent canonical input")
        require(live.json()["outcome"]=="data_unavailable" and live.json()["points"]==[],
                "No source rows never become fabricated KPI values")
        visual_request={"commandId":str(uuid.uuid4()),"kpiId":"P_HTTP_SESSIONS","entityId":"ORG",
                        "definitionId":native_candidate["definitionId"],"baseVersion":None,"chartType":"bar"}
        require_status(management_post(manager,"visualization/preview",visual_request),403,"Shared setting requires antiforgery")
        require_status(management_post(admin,"visualization/preview",visual_request,{"X-OrgPilot-Antiforgery":token}),
                       403,"Unbound administrator cannot change shared setting")
        require_status(management_post(manager,"visualization/preview",dict(visual_request,chartType="donut"),priority_headers),
                       400,"Incompatible chart type is rejected")
        require_status(management_post(manager,"visualization/preview",visual_request,priority_headers),
                       409,"A scheduled native registration is not yet an active visualization target")
        additional_url=origin+"/api/account/dashboard/additional-kpis"
        require_status(anonymous.request.get(additional_url,params={"scopeId":"ORG","from":"2026-11-30","through":"2026-11-30"}),401,
                       "Anonymous additional dashboard read denied")
        require_status(manager.request.get(additional_url,params={"scopeId":"ORG","from":"2026-11-30","through":"2026-11-30",
                       "expectedSnapshotId":"stale"}),409,"Additional dashboard rejects stale snapshot")
        additional=manager.request.get(additional_url,params={"scopeId":"ORG","from":"2026-11-30","through":"2026-11-30",
                       "expectedSnapshotId":"http-command-fixture"})
        require_status(additional,200,"Additional dashboard uses the currently pinned projection")
        require(additional.json()["items"]==[],"Scheduled but unpinned native definition does not enter dashboard")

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

        # Upload over the actual multipart endpoint, preserving real archive/parser,
        # immutable receipt and durable-job behavior. No model runs in this fixture.
        doc_url = origin + "/api/account/documents/"
        doc_headers = {"X-OrgPilot-Antiforgery": current_session["antiforgeryToken"]}
        def upload(context, request_id, report_id="http-internal-report", filename="note.md",
                   content=b"Review the recorded operational issue.", csrf=True):
            return context.request.post(doc_url, multipart={
                "requestId": request_id, "reportId": report_id, "text": "Review this note",
                "file": {"name": filename, "mimeType": "text/plain", "buffer": content}},
                headers=doc_headers if csrf else {}, max_redirects=0)
        require_status(upload(anonymous, "http-denied", csrf=False), 401, "Anonymous upload denied")
        require_status(upload(manager, "http-no-csrf", csrf=False), 403, "Upload requires antiforgery")
        require_status(upload(manager, "http-no-report", report_id="absent"), 403, "Unknown report upload denied")
        doc = upload(manager, "http-document")
        require_status(doc, 202, "Authorized multipart upload commits a document job")
        receipt = doc.json()
        require(receipt["parseStatus"] == "parsed" and receipt["jobId"] and receipt["receiptRef"],
                "Document admission contains the parse receipt and job ID")
        retry_doc = upload(manager, "http-document")
        require_status(retry_doc, 202, "Identical document upload retry accepted")
        require(retry_doc.json() == receipt, "Document retry preserves the original receipt and job")
        require_status(upload(manager, "http-document", content=b"Changed note"), 409,
                       "Changed upload cannot reuse an immutable request identity")
        unsupported = upload(manager, "http-unsupported", filename="note.exe")
        require_status(unsupported, 422, "Unsupported document format is explicitly rejected")
        require(unsupported.json()["jobId"] is None, "Unsupported format creates no job")
        document_status_url = doc_url + receipt["jobId"]
        pending_doc = manager.request.get(document_status_url, max_redirects=0)
        require_status(pending_doc, 200, "Owner reads pending document status")
        require(pending_doc.json()["state"] == "ready" and pending_doc.json()["result"] is None
                and pending_doc.json()["validationReceiptRef"] is None,
                "Pending document is not a validated proposal")
        require_status(admin.request.get(document_status_url, max_redirects=0), 403, "Unbound document read denied")
        require_status(manager.request.post(document_status_url + "/adopt", data={"expectedCardVersion": None},
                                           headers=headers), 409, "Pending document cannot be adopted")
        require_status(manager.request.post(document_status_url + "/revise",
                                           data={"requestId": "http-doc-revise", "feedback": "Change"},
                                           headers=headers), 409, "Pending document cannot be revised")

        # Explicit human decision with two eligible synthetic definitions. All
        # actual transitions go through the production service and HTTP endpoints.
        decision_url = origin + "/api/account/decisions/"
        decision_id = str(uuid.uuid4())
        task_id = str(uuid.uuid4())
        def utc_now():
            return datetime.now(timezone.utc)
        draft = {"id": decision_id, "action": "Review operating procedure", "affectedScopes": ["ORG"],
                 "deadline": (utc_now() + timedelta(days=5)).date().isoformat(),
                 "criterion": {"target": {"kpiId": "HTTP_TARGET", "entityId": "ORG",
                                           "value": 20, "comparison": 1},
                               "measurementDays": 3,
                               "guardrail": {"kpiId": "HTTP_GUARD", "entityId": "ORG",
                                             "value": 5, "comparison": 3}}}
        def command(url, body, expected, label):
            require_status(manager.request.post(url, data=body, headers=headers, max_redirects=0), expected, label)
        def decision():
            response = manager.request.get(decision_url, max_redirects=0)
            require_status(response, 200, "Read current decision worklist")
            rows = response.json()["worklist"]["decisions"]
            require(len(rows) == 1 and rows[0]["id"] == decision_id, "Exactly one visible decision")
            return rows[0]
        command(decision_url, draft, 204, "Authorized manual decision proposal")
        command(decision_url, draft, 204, "Identical decision proposal retry")
        pending = decision()
        require(pending["status"] == "Pending" and pending["canReview"] and pending["tasks"] == []
                and pending["criterion"]["target"]["definitionId"] == threshold_base,
                "Pending decision pins eligible KPI revision and awaits human review")
        review_url = decision_url + decision_id + "/review"
        review = {"review": {"commandId": str(uuid.uuid4()), "expectedCardVersion": pending["cardVersion"],
                             "expectedCardHash": pending["cardHash"], "action": 0, "editRequest": None},
                  "tasks": [{"id": task_id, "action": "Execute approved procedure", "scopeId": "ORG",
                             "assigneeId": current_session["managerId"], "dueAt": (utc_now()+timedelta(days=1)).isoformat(),
                             "prerequisiteId": None, "startsMeasurement": True}]}
        command(review_url, dict(review, review=dict(review["review"], expectedCardHash="stale")),
                409, "Stale decision revision cannot be confirmed")
        command(review_url, review, 204, "Human confirmation creates the assigned task")
        command(review_url, review, 204, "Exact review retry preserves task plan")
        confirmed = decision()
        require(confirmed["status"] == "Confirmed" and confirmed["measurementStartsAt"] is None
                and confirmed["tasks"][0]["status"] == "Scheduled",
                "Confirmation is not execution and cannot start effect measurement")
        task_url = decision_url + decision_id + "/tasks/" + task_id
        in_progress = {"commandId": str(uuid.uuid4()), "status": 1, "executedAt": None, "evidenceReference": None}
        command(task_url, in_progress, 204, "Assigned manager records task in progress")
        executed = {"commandId": str(uuid.uuid4()), "status": 2, "executedAt": utc_now().isoformat(),
                    "evidenceReference": "http-fixture-execution"}
        command(task_url, dict(executed, executedAt=(utc_now()+timedelta(days=1)).isoformat()),
                409, "Future execution timestamp denied")
        command(task_url, executed, 204, "Actual execution starts effect measurement")
        command(task_url, executed, 204, "Execution retry does not duplicate history")
        completed = decision()
        require(completed["measurementStartsAt"] is not None and completed["tasks"][0]["status"] == "Executed"
                and len(completed["tasks"][0]["history"]) == 2,
                "Worklist preserves actual execution and exact task history")
        require_status(admin.request.post(task_url, data=executed, headers=headers), 403,
                       "Unbound administrator cannot execute a known decision task")

        # The other human review outcomes must preserve the original card, require
        # a new exact version for revision, and never create execution tasks.
        edited_id = str(uuid.uuid4())
        editable = dict(draft, id=edited_id)
        command(decision_url, editable, 204, "Separate decision is admitted for editing")
        def edited_decision():
            response = manager.request.get(decision_url, max_redirects=0)
            require_status(response, 200, "Read revision worklist")
            rows = response.json()["worklist"]["decisions"]
            require(len(rows) == 2 and {row["id"] for row in rows} == {decision_id, edited_id},
                    "Both decisions remain independently visible")
            return next(row for row in rows if row["id"] == edited_id)
        original = edited_decision()
        edit_url = decision_url + edited_id + "/review"
        edit = {"review": {"commandId": str(uuid.uuid4()), "expectedCardVersion": original["cardVersion"],
                           "expectedCardHash": original["cardHash"], "action": 1,
                           "editRequest": "Clarify the procedure"}, "tasks": []}
        command(edit_url, edit, 204, "Human requests a revision")
        command(edit_url, edit, 204, "Exact edit retry preserves the review receipt")
        requested = edited_decision()
        require(requested["status"] == "RevisionRequested" and requested["canRevise"]
                and requested["cardHash"] == original["cardHash"]
                and requested["feedback"] == edit["review"]["editRequest"]
                and requested["tasks"] == [], "Edit is not approval or execution")
        revised = dict(editable, action="Review clarified procedure", expectedCardVersion=1)
        command(decision_url, dict(revised, expectedCardVersion=2), 409, "Stale revision base is rejected")
        command(decision_url, revised, 204, "Author registers revised decision version")
        command(decision_url, revised, 204, "Exact revised proposal retry")
        revision = edited_decision()
        require(revision["status"] == "Pending" and revision["cardVersion"] == 2
                and revision["cardHash"] != original["cardHash"] and revision["tasks"] == [],
                "Revision creates a distinct card and requires fresh human review")
        reject = {"review": {"commandId": str(uuid.uuid4()), "expectedCardVersion": 2,
                             "expectedCardHash": revision["cardHash"], "action": 2, "editRequest": None},
                  "tasks": []}
        command(edit_url, reject, 204, "Human rejects the revised decision")
        command(edit_url, reject, 204, "Exact rejection retry")
        denied = edited_decision()
        require(denied["status"] == "Rejected" and denied["tasks"] == []
                and denied["measurementStartsAt"] is None and not denied["canReview"],
                "Rejected decision creates no tasks and starts no measurement")
        command(edit_url, dict(reject, review=dict(reject["review"], commandId=str(uuid.uuid4()), action=0),
                              tasks=review["tasks"]), 409, "Rejected revision cannot be confirmed")

        # Synthetic canonical episode references, not a model result or generated signal.
        # The fixture has one root manager, so a positive referral exercises an
        # authorized recipient in the same scope, not a fabricated subordinate.
        close_url = decision_url + "signals/close"
        refer_url = decision_url + "signals/refer"
        close = {"reportId": "http-internal-report", "episodeId": "http-close-episode",
                 "commandId": str(uuid.uuid4()), "recipientId": None}
        command(close_url, close, 204, "Senior manager closes a selected canonical episode")
        command(close_url, close, 204, "Exact signal close retry")
        command(close_url, dict(close, episodeId="http-refer-episode"), 409,
                "Signal command identity cannot be reused for another episode")
        command(close_url, dict(close, commandId=str(uuid.uuid4()), episodeId="http-unselected-episode"),
                403, "Unselected signal cannot be closed through the report")
        refer = {"reportId": "http-internal-report", "episodeId": "http-refer-episode",
                 "commandId": str(uuid.uuid4()), "recipientId": current_session["managerId"]}
        command(refer_url, dict(refer, recipientId="absent"), 403, "Unknown signal recipient is denied")
        command(refer_url, refer, 204, "Senior manager records an authorized referral")
        command(refer_url, refer, 204, "Exact signal referral retry")
        require_status(admin.request.post(close_url, data=close, headers=headers), 403,
                       "Unbound administrator cannot close a known signal")
    except Exception as exc:
        # A browser exception can contain OAuth state, a code or a form value.
        raise SystemExit(str(exc) if isinstance(exc, AssertionError)
                         else "Bootstrap HTTP acceptance failed: " + type(exc).__name__) from None
    finally:
        anonymous.close()
        manager.close()
        admin.close()
        browser.close()
