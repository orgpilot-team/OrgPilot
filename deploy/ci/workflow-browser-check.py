"""Real browser / API acceptance against the disposable HTTPS Workflow fixture.

No mocks, request interception, screenshots, traces, raw response logging or
credentials in artifacts. The administrator provisions two real OIDC accounts.
"""
import os
import re
import secrets
from urllib.parse import urlparse, urlencode

from playwright.sync_api import expect, sync_playwright


origin = os.environ["PREVIEW_ORIGIN"]
session_url = origin + "/api/account/session"
workflow_url = origin + "/api/account/dashboard/workflows"
digits = str.maketrans("۰۱۲۳۴۵۶۷۸۹٫٪", "0123456789.%")


class CheckFailure(Exception):
    pass


def require(condition, label):
    if not condition:
        raise CheckFailure(label)
    print("PASS " + label, flush=True)


def session(context):
    response = context.request.get(session_url)
    require(response.status == 200, "Real authenticated session")
    return response.json()


def sign_in(context, username, password, temporary):
    page = context.new_page()
    page.set_default_timeout(45_000)
    try:
        page.goto(origin + "/api/account/login", wait_until="domcontentloaded")
        page.locator("#username").fill(username)
        page.locator("#password").fill(password)
        page.locator("#kc-login").click()
        changed = False
        for _ in range(5):
            page.wait_for_load_state("domcontentloaded")
            if page.url == origin + "/dashboard":
                break
            if page.locator("#password-new").is_visible():
                new_password = secrets.token_hex(24)
                page.locator("#password-new").fill(new_password)
                page.locator("#password-confirm").fill(new_password)
                page.locator("form").filter(has=page.locator("#password-new")).locator(
                    'input[type="submit"],button[type="submit"]').first.click()
                changed = True
            elif page.locator("#firstName").is_visible():
                page.locator("#firstName").fill("Workflow")
                page.locator("#lastName").fill("Acceptance")
                if page.locator("#email").is_visible():
                    page.locator("#email").fill(username + "@example.invalid")
                page.locator("form").filter(has=page.locator("#firstName")).locator(
                    'input[type="submit"],button[type="submit"]').first.click()
            else:
                break
        page.wait_for_url(origin + "/dashboard", wait_until="domcontentloaded")
        require(not temporary or changed, "Provider required first password change")
        return session(context)
    finally:
        page.close()


def is_workflow_response(response):
    return urlparse(response.url).path == "/api/account/dashboard/workflows"


def read_snapshot(response, expected_date, revision, expected_values):
    require(response.status == 200, "Actual authorized Workflow API response")
    envelope = response.json()
    room = envelope.get("controlRoom")
    require(room is not None, "Actual API contains the populated aggregate contract")
    selected = room["selection"]
    pin = selected["snapshot"]
    require(selected["provenance"]["kind"] == "backend" and envelope["snapshot"]["id"] == pin["id"]
            and pin["observationDate"] == expected_date and pin["revision"] == revision,
            "API uses the requested pinned Worker revision, not a development mock")
    require([w["id"] for w in selected["workflows"]] == ["WF1", "WF2", "WF3"]
            and [len(w["stages"]) for w in selected["workflows"]] == [5, 3, 4]
            and all(not stage["recordSelections"] for w in selected["workflows"] for stage in w["stages"]),
            "Three workflows, twelve stages and no supporting-record grants")
    for kpi, value in expected_values.items():
        measured = selected["results"][kpi]["reading"]["observation"]
        require(measured["value"] == value and measured["availability"] ==
                ("missing" if value is None else "available"),
                "Reference KPI matches " + kpi + " for " + revision)
    return room


def assert_cards(page, expected_values):
    expect(page.get_by_role("heading", name="اتاق کنترل گردش کار")).to_be_visible()
    expect(page.locator("article[data-workflow]")).to_have_count(3)
    expect(page.locator(".workflow-overview__source")).to_contain_text("داده‌های سامانه")
    for workflow, value in expected_values.items():
        card = page.locator(f'article[data-workflow="{workflow}"]')
        label = card.get_by_role("img", name=re.compile("پایبندی به SLA"))
        expect(label).to_be_visible()
        text = label.get_attribute("aria-label").translate(digits)
        require(("داده در دسترس نیست" in text) if value is None else
                (f"{value:g}%" in text), "Rendered SLA matches Worker evidence for " + workflow)


with sync_playwright() as playwright:
    browser = playwright.chromium.launch(args=["--no-proxy-server"])
    admin = browser.new_context()
    senior = browser.new_context(viewport={"width": 1440, "height": 900}, reduced_motion="reduce")
    unit = browser.new_context(viewport={"width": 1440, "height": 900}, reduced_motion="reduce")
    team = browser.new_context(viewport={"width": 1440, "height": 900}, reduced_motion="reduce")
    anonymous = browser.new_context()
    phase = "administrator login"
    try:
        administrator = sign_in(admin, os.environ["ORGPILOT_FIRST_ADMIN_USERNAME"],
                                os.environ["PREVIEW_NEW_PASSWORD"], False)
        require(administrator["canManageAccounts"] and administrator["managerId"] is None,
                "Administrator remains unbound after real evidence is populated")
        require(admin.request.get(workflow_url + "?scopeId=ORG").status == 403,
                "Account administrator cannot read Workflow aggregates")
        require(anonymous.request.get(workflow_url + "?scopeId=ORG").status == 401,
                "Anonymous reader cannot access Workflow aggregates")

        phase = "real account provisioning"
        sessions = []
        for context, manager_id, username in ((senior, "M01", "workflow-senior"),
                                               (unit, "M02", "workflow-unit"),
                                               (team, "M07", "workflow-team")):
            password = secrets.token_hex(24)
            response = admin.request.post(origin + "/api/account/managers",
                data={"username": username, "temporaryPassword": password, "managerId": manager_id},
                headers={"X-OrgPilot-Antiforgery": administrator["antiforgeryToken"]})
            require(response.status == 204, "Administrator provisions a real manager account")
            bound = sign_in(context, username, password, True)
            require(bound["managerId"] == manager_id and not bound["canManageAccounts"],
                    "Real identity binding is not administrator authority")
            sessions.append(bound)
        senior_session, unit_session, team_session = sessions
        require("workflow-control" in senior_session["capabilities"] and
                senior_session["dashboard"]["scopeId"] == "ORG" and
                "workflow-control" not in unit_session["capabilities"] and
                unit_session["dashboard"]["scopeId"] == "U_SAL",
                "Only the actual Senior Manager receives Workflow capability")

        phase = "latest real overview"
        page = senior.new_page()
        page.set_default_timeout(45_000)
        with page.expect_response(is_workflow_response, timeout=60_000) as initial:
            page.goto(origin + "/workflow-control", wait_until="domcontentloaded")
        room = read_snapshot(initial.value, "2026-10-20", "original",
                             {"K_WF1_SLA": 78.1, "K_WF2_SLA": 100, "K_WF3_SLA_7D": 65.1})
        latest_id = senior_session["dashboard"]["snapshotId"]
        require(room["selection"]["snapshot"]["id"] == latest_id, "Current session and page pin agree")
        assert_cards(page, {"WF1": 78.1, "WF2": 100, "WF3": 65.1})
        history = [pin for pin in room["availableSnapshots"] if pin["observationDate"] == "2026-09-26"]
        require(len(history) == 2 and history[0]["revision"] == "restated" and history[1]["revision"] == "original",
                "Date discovery preserves both real historical revisions in preferred order")
        corrected_id, original_id = (pin["id"] for pin in history)

        phase = "all twelve stage tabs"
        for workflow, count in (("WF1", 5), ("WF2", 3), ("WF3", 4)):
            page.locator(f'article[data-workflow="{workflow}"]').get_by_role("button").click()
            investigation = page.locator(f'.workflow-investigation[data-workflow="{workflow}"]')
            expect(investigation).to_be_visible()
            expect(investigation.get_by_role("tab")).to_have_count(count)
            for index in range(1, count + 1):
                stage = f"{workflow}.{index}"
                tab = investigation.locator(f'[role="tab"][id$="-tab-{stage}"]')
                tab.click()
                expect(tab).to_have_attribute("aria-selected", "true")
                panel = investigation.locator(f'[role="tabpanel"][id$="-panel-{stage}"]')
                expect(panel).to_be_visible()
                expect(panel.get_by_role("heading", name="شاخص‌های اصلی عملکرد")).to_be_visible()
                toggle = panel.get_by_role("button", name="اطلاعات تکمیلی مرحله")
                if toggle.get_attribute("aria-expanded") == "false":
                    toggle.click()
                expect(toggle).to_have_attribute("aria-expanded", "true")
            page.get_by_role("button", name="بازگشت به نمای کلی").click()
            expect(page.locator("article[data-workflow]")).to_have_count(3)
        require(True, "All twelve real stage tabs and supplementary evidence views render")

        phase = "historical preferred revision via the date control"
        with page.expect_response(is_workflow_response, timeout=60_000) as historical:
            page.get_by_role("button", name=re.compile("تاریخ مرجع")).click()
            page.locator('[role="menuitemradio"] time[datetime="2026-09-26"]').click()
        preferred = read_snapshot(historical.value, "2026-09-26", "restated", {"K_WF2_SLA": 94.7})
        require(preferred["selection"]["snapshot"]["id"] == corrected_id, "Date control chooses preferred corrected revision")
        assert_cards(page, {"WF2": 94.7})
        expect(page.locator(".workflow-overview__source")).to_contain_text("نسخهٔ اصلاح‌شده")

        phase = "explicit original revision via the selector"
        with page.expect_response(is_workflow_response, timeout=60_000) as earlier:
            page.get_by_role("combobox", name="نسخهٔ داده‌های گردش کار").click()
            page.get_by_text("نسخهٔ اولیه", exact=True).last.click()
        original = read_snapshot(earlier.value, "2026-09-26", "original", {"K_WF2_SLA": None})
        require(original["selection"]["snapshot"]["id"] == original_id, "Explicit original pin is preserved")
        assert_cards(page, {"WF2": None})
        expect(page.locator(".workflow-overview__source")).not_to_contain_text("نسخهٔ اصلاح‌شده")

        phase = "cross-scope and invalid revision rejection"
        wrong_pin = senior.request.get(workflow_url + "?" + urlencode({
            "scopeId": "ORG", "expectedSnapshotId": latest_id,
            "dataThrough": "2026-09-26", "expectedHistoricalSnapshotId": latest_id}))
        require(wrong_pin.status == 409, "A foreign date/revision combination is rejected")
        require(senior.request.get(workflow_url + "?scopeId=U_SAL").status == 403,
                "Workflow grant cannot be switched to a unit scope")
        require(unit.request.get(workflow_url + "?scopeId=ORG").status == 403,
                "A real Unit Manager cannot read the senior aggregate")
        denied_page = unit.new_page()
        denied_page.goto(origin + "/workflow-control", wait_until="domcontentloaded")
        expect(denied_page.get_by_text("دسترسی ممنوع", exact=True)).to_be_visible(timeout=45_000)
        expect(denied_page.locator("article[data-workflow]")).to_have_count(0)
        require(True, "Unit Manager sees no Workflow data on the actual product route")

        phase = "real product dashboards"
        for context, bound, selector in ((senior, senior_session, ".senior-dashboard"),
                                          (unit, unit_session, ".unit-dashboard"),
                                          (team, team_session, ".team-dashboard")):
            dashboard = bound["dashboard"]
            actual = context.new_page()
            actual.set_default_timeout(120_000)
            with actual.expect_response(lambda response: urlparse(response.url).path == "/api/account/dashboard/scope",
                                        timeout=120_000) as scope_response:
                actual.goto(origin + "/dashboard", wait_until="domcontentloaded")
            require(scope_response.value.status == 200, "Real dashboard batch endpoint succeeds")
            body = scope_response.value.json()
            require(body["scopeId"] == dashboard["scopeId"] and body["snapshot"]["id"] == dashboard["snapshotId"],
                    "Dashboard reads exact session scope and snapshot")
            require(len(body["items"]) > 0, "Pinned dashboard catalog contains real metrics")
            expect(actual.locator(selector)).to_be_visible()
            # A visible shell alone is not proof of data rendering. Verify actual
            # pinned server evidence in the default trend selection for each role.
            specialized = [item for item in body["items"] if not item["definition"]["kpiId"].startswith("P_")]
            if selector == ".senior-dashboard":
                senior_ids = {"K_ORG_NET_REV", "K_ORG_REV_MTD_ATTAIN", "K_ORG_ORDERS", "K_ORG_ONTIME", "K_ORG_CSAT", "K_ORG_FRT_MED"}
                specialized = [item for item in specialized if item["definition"]["kpiId"] in senior_ids]
            require(len(specialized) > 0, "Reference data has specialized KPI evidence")
            metric = specialized[0]
            definition = metric["definition"]
            if selector == ".senior-dashboard":
                actual.get_by_role("button", name="جزئیات و شواهد", exact=True).click()
            else:
                actual.get_by_text("جدول داده‌های روند", exact=True).click()
            expect(actual.get_by_text(definition["sourceQueryId"], exact=True).first).to_be_visible()
            expect(actual.get_by_text(definition["definitionId"], exact=True).first).to_be_visible()
            if metric["historyPages"]:
                reference_point = next((point for page in metric["historyPages"] for point in page["points"]
                                        if point["period"] == body["cutoff"]), None)
                if reference_point is not None:
                    expect(actual.get_by_text(reference_point["id"], exact=True).first).to_be_visible()
            require(True, "Dashboard renders scoped source and definition identifiers in the actual evidence view")
            actual.close()
        require(unit.request.get(origin + "/api/account/dashboard/scope?scopeId=ORG").status == 403,
                "Unit cannot switch the dashboard to organization scope")
        require(team.request.get(origin + "/api/account/dashboard/workload?" + urlencode({
            "scopeId": team_session["dashboard"]["scopeId"], "expectedSnapshotId": team_session["dashboard"]["snapshotId"]})).status == 200,
                "Team reads authorized workload at its own pin")
        require(senior.request.get(origin + "/api/account/dashboard/workload?" + urlencode({
            "scopeId": team_session["dashboard"]["scopeId"]})).status == 403,
                "Senior dashboard does not acquire team workload grant")
        phase = "real assistant and management routes"
        require(senior.request.get(origin + "/api/account/questions/history").status == 200,
                "Bound manager can read durable question history")
        actual = senior.new_page()
        actual.set_default_timeout(60_000)
        actual.goto(origin + "/assistant", wait_until="domcontentloaded")
        expect(actual.locator(".didrah-assistant-body")).to_be_visible()
        actual.goto(origin + "/management", wait_until="domcontentloaded")
        expect(actual.get_by_role("heading", name="مرکز مدیریت", exact=True)).to_be_visible()
        actual.close()
    except Exception as exc:
        # Even browser assertion diagnostics can contain URLs, cookies or data.
        # Only the fixed phase and exception category are allowed in CI logs.
        if isinstance(exc, CheckFailure):
            raise SystemExit("Workflow browser check failed at " + phase + ": " + str(exc)) from None
        raise SystemExit("Workflow browser check failed at " + phase + ": " + type(exc).__name__) from None
    finally:
        browser.close()
