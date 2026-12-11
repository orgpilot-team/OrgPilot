"""Real browser / API acceptance against the disposable HTTPS Workflow fixture.

No mocks, request interception, screenshots, traces, raw response logging or
credentials in artifacts. The administrator provisions two real OIDC accounts.
"""
import os
import re
import secrets
import subprocess
import importlib.util
from datetime import datetime, timedelta, timezone
from decimal import Decimal
from uuid import uuid4
from pathlib import Path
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

def complete_browser_job(kind, job_id):
    # The disposable .NET acceptance executable claims the real job and
    # simulates only a candidate/provider selection. It cannot set final rows.
    completed = subprocess.run(["dotnet", os.environ["BROWSER_ACCEPTANCE_DLL"],
                                "--complete-browser-job", "--isolated-https-fixture", kind, job_id],
                               capture_output=True, timeout=90, check=False)
    for line in (completed.stdout + completed.stderr).decode("utf-8", errors="replace").splitlines():
        if line.startswith("PASS Browser fixture ") or re.fullmatch(r"FAIL Browser fixture [A-Za-z]+(?: SQLSTATE [A-Z0-9]{5})?", line):
            print(line, flush=True)
    require(completed.returncode == 0, "Fenced isolated " + kind + " completion exited successfully")


def independent_reference():
    path = Path(__file__).resolve().parents[2] / "src/WebApp/scripts/extract-dashboard-reference.py"
    spec = importlib.util.spec_from_file_location("dashboard_reference", path)
    reference = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(reference)
    calendar = [{"d": row.pop("date"), **row} for row in
                reference.read_rows(reference.DATASET / "calendar/calendar_days.csv")]
    definitions = {row["kpi_id"]: row for row in reference.read_rows(reference.CONFIG / "kpi_dictionary.csv")}
    latest, support = reference.reference_results(calendar, definitions, 90, 90)
    corrected, corrected_support = reference.reference_results(calendar, definitions, 67, 66)
    teams = {row["team_id"]: row for row in reference.read_rows(reference.DATASET / "org/teams.csv")}
    starts = {key: team["effective_from_date"] for key, team in teams.items()}
    metrics = {**reference.UNIT_METRICS, **{
        kpi: (reference.registered_precision(definitions[kpi]["sql"]), *window)
        for kpi, window in {**reference.TEAM_METRICS, **{
            f"K_TASK_OVERDUE_{team}": ("history", reference.TASK_FACT) for team in teams}}.items()
    }}
    scoped = reference.scoped_history(calendar, definitions, metrics, starts, "2026-10-20", "2026-10-20")
    return latest[-1]["values"], support, corrected[-1]["values"], corrected_support, scoped[-1]["values"], definitions


def verify_dashboard_values(context, bound, values, support=None, historical_id=None, cutoff="2026-10-20"):
    dashboard = bound["dashboard"]
    params = {"scopeId": dashboard["scopeId"], "expectedSnapshotId": dashboard["snapshotId"]}
    if historical_id is not None:
        params.update(dataThrough=cutoff, expectedHistoricalSnapshotId=historical_id)
    expected_pin = historical_id or dashboard["snapshotId"]
    seen = set()
    for _ in range(32):
        response = context.request.get(origin + "/api/account/dashboard/scope?" + urlencode(params), timeout=120_000)
        require(response.status == 200, "Authorized reference dashboard batch")
        body = response.json()
        require(body["scopeId"] == dashboard["scopeId"] and body["snapshot"]["id"] == expected_pin
                and body["cutoff"] == cutoff, "Reference batch preserves selected snapshot and scope")
        for item in body["items"]:
            definition = item["definition"]
            key = definition["kpiId"]
            if key not in values:
                continue
            require(key not in seen, "No repeated reference measure across pages")
            seen.add(key)
            points = [point for history in item["historyPages"] for point in history["points"] if point["period"] == cutoff]
            expected = values[key]
            if expected in (None, "missing-source", "not-computable", "unavailable"):
                require(not points and definition["referenceStatus"] != "available", "Unavailable independent observation remains missing: " + key)
            else:
                require(len(points) == 1 and Decimal(points[0]["value"]) == Decimal(expected)
                        and definition["referenceStatus"] == "available", "Independent SQLite daily value matches " + key)
            if support and key == "K_ORG_ORDERS":
                require(definition.get("baseline") is not None and Decimal(definition["baseline"]) == Decimal(str(support["orderBaseline"])),
                        "Independent weekday order baseline matches")
            if support and key == "K_ORG_ONTIME":
                require(int(definition["numerator"]) == support["onTime"] and int(definition["population"]) == support["delivered"],
                        "Independent on-time delivery numerator and population match")
            if support and key == "K_ORG_CSAT":
                require(int(definition["population"]) == support["responses"], "Independent CSAT population matches")
        if body["nextCursor"] is None:
            break
        require(body["nextCursor"] != params.get("after"), "Dashboard cursor advances")
        params["after"] = body["nextCursor"]
    require(seen == set(values), "Every applicable independent direct KPI is covered")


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
        provision = admin.new_page()
        provision.set_default_timeout(60_000)
        provision.goto(origin + "/accounts", wait_until="domcontentloaded")
        expect(provision.get_by_role("heading", name="ایجاد حساب مدیران")).to_be_visible()
        sessions = []
        for context, manager_id, username in ((senior, "M01", "workflow-senior"),
                                               (unit, "M02", "workflow-unit"),
                                               (team, "M07", "workflow-team")):
            password = secrets.token_hex(24)
            provision.get_by_label("شناسه مدیر", exact=True).fill(manager_id)
            provision.get_by_label("نام کاربری", exact=True).fill(username)
            provision.get_by_label("رمز موقت", exact=True).fill(password)
            provision.get_by_role("checkbox").check()
            with provision.expect_response(lambda response: urlparse(response.url).path == "/api/account/managers"
                                           and response.request.method == "POST", timeout=60_000) as created:
                provision.get_by_role("button", name="ایجاد حساب", exact=True).click()
            require(created.value.status == 204, "Administrator provisions a real manager account through Web UI")
            expect(provision.get_by_text("حساب ایجاد و به شناسهٔ مدیر متصل شد.", exact=False)).to_be_visible()
            bound = sign_in(context, username, password, True)
            require(bound["managerId"] == manager_id and not bound["canManageAccounts"],
                    "Real identity binding is not administrator authority")
            sessions.append(bound)
        provision.close()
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

        phase = "independent dashboard reference"
        latest_values, latest_support, corrected_values, corrected_support, scoped_values, definitions = independent_reference()
        verify_dashboard_values(senior, senior_session, latest_values, latest_support)
        verify_dashboard_values(senior, senior_session, corrected_values, corrected_support, corrected_id, "2026-09-26")
        for context, bound in ((unit, unit_session), (team, team_session)):
            direct = {key: value for key, value in scoped_values.items()
                      if definitions[key]["entity_id"] == bound["dashboard"]["scopeId"]}
            require(bool(direct), "Independent scoped reference has direct metrics")
            verify_dashboard_values(context, bound, direct)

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
        phase = "actual historical dashboard selection"
        historic = senior.new_page()
        historic.set_default_timeout(120_000)
        historic.goto(origin + "/dashboard", wait_until="domcontentloaded")
        expect(historic.get_by_role("button", name=re.compile("تاریخ مرجع"))).to_be_visible()
        with historic.expect_response(lambda r: urlparse(r.url).path == "/api/account/dashboard/scope"
                and "expectedHistoricalSnapshotId=" in r.url, timeout=120_000) as changed:
            historic.get_by_role("button", name=re.compile("تاریخ مرجع")).click()
            historic.locator('[role="menuitemradio"] time[datetime="2026-09-26"]').click()
        require(changed.value.status == 200 and changed.value.json()["snapshot"]["id"] == corrected_id,
                "Actual dashboard selects corrected historical snapshot")
        expect(historic.get_by_text("دادهٔ اصلاح‌شده", exact=True)).to_be_visible()
        historic.close()

        phase = "real assistant and management routes"
        require(senior.request.get(origin + "/api/account/questions/history").status == 200,
                "Bound manager can read durable question history")
        actual = senior.new_page()
        actual.set_default_timeout(60_000)
        actual.goto(origin + "/assistant?" + urlencode({"snapshot": corrected_id, "scope": "ORG",
                    "measure": "K_ORG_ORDERS"}), wait_until="domcontentloaded")
        expect(actual.locator(".didrah-assistant-body")).to_be_visible()
        expect(actual.get_by_text("تحلیل نسخهٔ تاریخی انتخاب‌شده:", exact=False)).to_be_visible()
        # Admission is tested against actual product authorization. The preview
        # deliberately has no paid Runtime; simulated completion is covered by
        # the isolated backend acceptance suite.
        question = {"questionId": secrets.token_hex(16), "conversationId": secrets.token_hex(16),
            "text": "تعداد سفارش‌ها در تاریخ انتخاب‌شده چقدر است؟", "scopeId": "ORG",
            "resource": "metrics", "mode": "registered", "measure": "K_ORG_ORDERS",
            "expectedSnapshotId": latest_id, "expectedHistoricalSnapshotId": corrected_id}
        actual.get_by_role("textbox", name="متن پیام", exact=True).fill(question["text"])
        with actual.expect_response(lambda r: urlparse(r.url).path.rstrip("/") == "/api/account/questions"
                                    and r.request.method == "POST", timeout=60_000) as sent:
            actual.get_by_role("button", name="ارسال پیام", exact=True).click()
        admitted = sent.value
        require(admitted.status == 202, "Real UI admits historical question with both authority and evidence pins")
        submitted = admitted.request.post_data_json
        require(submitted["expectedSnapshotId"] == latest_id and submitted["expectedHistoricalSnapshotId"] == corrected_id
                and submitted["scopeId"] == "ORG" and submitted["measure"] == "K_ORG_ORDERS",
                "Browser question preserves requested scope, definition and historical pin")
        question["conversationId"] = submitted["conversationId"]
        job = admitted.json()["jobId"]
        status = senior.request.get(origin + "/api/account/questions/" + job)
        require(status.status == 200, "Owner can read durable historical job status")
        require(unit.request.get(origin + "/api/account/questions/" + job).status == 404,
                "Another manager cannot read the historical job")
        history = senior.request.get(origin + "/api/account/questions/history")
        require(history.status == 200 and any(entry["jobId"] == job and entry["snapshotId"] == corrected_id
                for entry in history.json()["items"]), "Server-owned history preserves historical evidence identity")
        actual.goto(origin + "/assistant?" + urlencode({"conversation": question["conversationId"],
                    "snapshot": corrected_id, "scope": "ORG"}), wait_until="domcontentloaded")
        expect(actual.get_by_text(question["text"], exact=True).first).to_be_visible()
        actual.reload(wait_until="domcontentloaded")
        expect(actual.get_by_text(question["text"], exact=True).first).to_be_visible()
        require(True, "Actual assistant reload restores persisted historical conversation")
        complete_browser_job("question", job)
        answered = senior.request.get(origin + "/api/account/questions/" + job)
        require(answered.status == 200 and answered.json()["state"] == "succeeded"
                and answered.json()["validationReceiptRef"], "Actual registered question has a validated durable result")
        answer = answered.json()["answer"]
        require(answer["answer_status"] == "answered" and any(
            row.get("measure") == "K_ORG_ORDERS" and Decimal(str(row["value"])) == Decimal(corrected_values["K_ORG_ORDERS"])
            for row in answer["rows"]), "Historical answer values match independently verified corrected data")
        expect(actual.get_by_text(answer["answer_fa"], exact=True).first).to_be_visible(timeout=60_000)
        phase = "published report and document admission"
        actual.goto(origin + "/assistant?view=morning-brief", wait_until="domcontentloaded")
        expect(actual.get_by_text("گزارش آزمون یکپارچه بر پایه دادهٔ معتبر", exact=True)).to_be_visible()
        report_page = senior.request.get(origin + "/api/account/reports?" + urlencode({"expectedSnapshotId":latest_id}))
        require(report_page.status == 200 and len(report_page.json()["items"]) == 1, "Real published report index is authorized")
        report = report_page.json()["items"][0]
        require(report["snapshotId"] == latest_id and report["scopeId"] == "ORG", "Report preserves current evidence pin")
        report_response = senior.request.get(origin + "/api/account/reports/version?" + urlencode({
            "expectedSnapshotId":latest_id,"versionRef":report["versionRef"]}))
        require(report_response.status == 200 and Decimal(str(report_response.json()["presentation"]["content"]["numbers"][0]["value"])) == Decimal(latest_values["K_ORG_ORDERS"]),
                "Published report's verified value matches independent reference")
        expect(actual.get_by_text(report["versionRef"], exact=True)).to_be_visible()
        actual.get_by_text("مقادیر و شواهد گزارش", exact=True).click()
        expect(actual.locator("pre").filter(has_text="K_ORG_ORDERS").first).to_be_visible()
        require(unit.request.get(origin + "/api/account/reports/version?" + urlencode({
            "expectedSnapshotId":latest_id,"versionRef":report["versionRef"]})).status == 404,
            "Another manager cannot read the published senior report")
        actual.get_by_role("textbox", name="متن پیام", exact=True).fill("لطفاً سند را بررسی کنید")
        picker = actual.locator('input[type="file"]')
        expect(picker).to_have_attribute("accept", ".md,.markdown,.csv")
        picker.set_input_files({
            "name":"unsupported.txt","mimeType":"text/plain","buffer":b"Unsupported extension."})
        expect(actual.get_by_text("فرمت سند پشتیبانی نمی‌شود؛ فایل Markdown یا CSV انتخاب کنید.", exact=True)).to_be_visible()
        require(actual.get_by_role("button", name="حذف پیوست unsupported.txt", exact=True).count() == 0,
                "Unsupported document does not become an attachment")
        # Navigation and session restoration may have issued a new antiforgery
        # cookie. Bind the direct API probe to the current authenticated session.
        current_session = session(senior)
        require(current_session["managerId"] == senior_session["managerId"]
                and current_session["antiforgeryToken"],
                "Unsupported-format probe uses the current authenticated manager session")
        header = {"X-OrgPilot-Antiforgery": current_session["antiforgeryToken"]}
        rejected = senior.request.post(origin + "/api/account/documents", multipart={
            "requestId": secrets.token_hex(16), "reportId": report["reportId"],
            "text": "Unsupported file check",
            "file": {"name": "unsupported.txt", "mimeType": "text/plain", "buffer": b"Unsupported extension."}},
            headers=header)
        require(rejected.status == 422,
                "Unsupported document HTTP status: " + str(rejected.status) + " (expected 422)")
        rejection = rejected.json()
        require(rejection["parseStatus"] == "unsupported_format" and rejection["jobId"] is None,
                "Server rejects unsupported format without admitting a job")
        picker.set_input_files({
            "name":"acceptance-note.md","mimeType":"text/markdown","buffer":b"# Verify discrepancy with delivery evidence.\n\nReview the quality of the source."})
        expect(actual.get_by_role("button", name="حذف پیوست acceptance-note.md", exact=True)).to_be_visible()
        with actual.expect_response(lambda r: urlparse(r.url).path.rstrip("/") == "/api/account/documents"
                                    and r.request.method == "POST", timeout=60_000) as uploaded:
            actual.get_by_role("button", name="ارسال پیام", exact=True).click()
        require(uploaded.value.status == 202,
                "Actual Web UI document HTTP status: " + str(uploaded.value.status))
        require(uploaded.value.json()["parseStatus"] == "parsed" and uploaded.value.json()["jobId"],
                "Actual Web UI submits and parses an authorized document")
        doc = uploaded.value.json()["jobId"]
        expect(actual.get_by_role("heading", name="وضعیت تحلیل سند", exact=True)).to_be_visible()
        pending_doc = senior.request.get(origin + "/api/account/documents/" + doc)
        require(pending_doc.status == 200 and pending_doc.json()["result"] is None,
                "Pending document does not manufacture an accepted proposal")
        require(unit.request.get(origin + "/api/account/documents/" + doc).status == 404,
                "Another manager cannot read the document job")
        phase = "validated document revision and worklist"
        complete_browser_job("document", doc)
        first = senior.request.get(origin + "/api/account/documents/" + doc)
        require(first.status == 200 and first.json()["state"] == "succeeded"
                and first.json()["validationReceiptRef"], "Original document has a validated result")
        first_draft = first.json()["result"]["draft"]
        expect(actual.get_by_text(first_draft["action"], exact=True)).to_be_visible(timeout=60_000)
        actual.get_by_role("textbox", name="درخواست اصلاح سند", exact=True).fill("کیفیت منبع سند را بررسی کنید")
        with actual.expect_response(lambda r: urlparse(r.url).path.endswith("/documents/" + doc + "/revise")
                                    and r.request.method == "POST", timeout=60_000) as revised:
            actual.get_by_role("button", name="درخواست اصلاح", exact=True).click()
        require(revised.value.status == 202, "Real UI admits document revision")
        revised_id = revised.value.json()["jobId"]
        require(revised_id and revised_id != doc, "Revision has a distinct durable job")
        complete_browser_job("document", revised_id)
        final_document = senior.request.get(origin + "/api/account/documents/" + revised_id)
        require(final_document.status == 200 and final_document.json()["state"] == "succeeded",
                "Revised document is validated by the Backend")
        draft = final_document.json()["result"]["draft"]
        require(draft["id"] == first_draft["id"] and draft["action"] != first_draft["action"]
                and final_document.json()["result"]["fragments"][0]["ordinal"] == 2,
                "Revision preserves decision identity and changes only the supported proposal")
        expect(actual.get_by_text(draft["action"], exact=True)).to_be_visible(timeout=60_000)
        with actual.expect_response(lambda r: urlparse(r.url).path.endswith("/documents/" + revised_id + "/adopt")
                                    and r.request.method == "POST", timeout=60_000) as adopted:
            actual.get_by_role("button", name="ثبت پیشنهاد در کارتابل", exact=True).click()
        require(adopted.value.status == 204, "Manager explicitly adopts revised draft for review")
        worklist = senior.request.get(origin + "/api/account/decisions")
        require(worklist.status == 200 and any(d["id"] == draft["id"] and d["status"] == "Pending"
                and not d["tasks"] for d in worklist.json()["worklist"]["decisions"]),
                "Adoption creates a pending review card, not confirmed or executed tasks")
        actual.goto(origin + "/", wait_until="domcontentloaded")
        expect(actual.get_by_role("heading", name="کارتابل پیگیری", exact=True)).to_be_visible()
        expect(actual.get_by_text(draft["action"], exact=True).first).to_be_visible(timeout=60_000)
        phase = "decision review and assigned execution"
        decision_id = draft["id"]
        decision_url = origin + "/api/account/decisions/" + decision_id
        require(not any(d["id"] == decision_id for d in unit.request.get(
            origin + "/api/account/decisions").json()["worklist"]["decisions"]),
            "Unassigned Unit Manager cannot see the pending senior decision")
        plan = actual.locator("form").filter(has=actual.get_by_role(
            "button", name="تأیید و زمان‌بندی", exact=True))
        plan.locator('input[name$="action"]').fill("Acceptance: verify source quality")
        plan.locator('select[name$="scope"]').select_option("U_SAL")
        plan.locator('select[name$="owner"]').select_option("M02")
        due = (datetime.now(timezone.utc) + timedelta(days=1)).strftime("%Y-%m-%dT%H:%M")
        plan.locator('input[name$="due"]').fill(due)
        with actual.expect_response(lambda r: urlparse(r.url).path.endswith(
                "/decisions/" + decision_id + "/review") and r.request.method == "POST",
                timeout=60_000) as reviewed:
            plan.get_by_role("button", name="تأیید و زمان‌بندی", exact=True).click()
        require(reviewed.value.status == 204, "Senior explicitly confirms and schedules the decision in the UI")
        confirmed_worklist = senior.request.get(origin + "/api/account/decisions")
        require(confirmed_worklist.status == 200, "Senior reads confirmed worklist")
        confirmed_card = next(d for d in confirmed_worklist.json()["worklist"]["decisions"]
                              if d["id"] == decision_id)
        require(confirmed_card["status"] == "Confirmed" and confirmed_card["approverId"] == "M01"
                and confirmed_card["measurementStartsAt"] is None and len(confirmed_card["tasks"]) == 1,
                "Confirmation creates one scheduled task but does not execute or start measurement")
        task = confirmed_card["tasks"][0]
        require(task["status"] == "Scheduled" and task["assigneeId"] == "M02"
                and task["scopeId"] == "U_SAL" and not task["canUpdate"] and not task["history"],
                "Senior sees the assigned task but cannot execute it on behalf of the unit")
        task_url = decision_url + "/tasks/" + task["id"]
        unauthorized = senior.request.post(task_url,
            data={"commandId": str(uuid4()), "status": 1, "executedAt": None, "evidenceReference": None},
            headers={"X-OrgPilot-Antiforgery": confirmed_worklist.json()["antiforgeryToken"]})
        require(unauthorized.status == 403, "Backend denies execution by a non-assignee")
        unit_page = unit.new_page()
        unit_page.set_default_timeout(60_000)
        unit_page.goto(origin + "/", wait_until="domcontentloaded")
        expect(unit_page.get_by_text(task["action"], exact=True)).to_be_visible()
        unit_worklist = unit.request.get(origin + "/api/account/decisions")
        require(unit_worklist.status == 200, "Assigned manager reads task worklist")
        unit_card = next(d for d in unit_worklist.json()["worklist"]["decisions"] if d["id"] == decision_id)
        require(unit_card["action"] is None and unit_card["criterion"] is None
                and not unit_card["canReview"] and len(unit_card["tasks"]) == 1
                and unit_card["tasks"][0]["id"] == task["id"] and unit_card["tasks"][0]["canUpdate"],
                "Unit receives only its assigned task, not the senior decision evidence or review authority")
        team_worklist = team.request.get(origin + "/api/account/decisions")
        require(team_worklist.status == 200 and not any(
            d["id"] == decision_id for d in team_worklist.json()["worklist"]["decisions"]),
            "Unassigned team cannot read the decision or task")
        with unit_page.expect_response(lambda r: r.url == task_url and r.request.method == "POST",
                                       timeout=60_000) as started:
            unit_page.get_by_role("button", name="ثبت شروع کار", exact=True).click()
        require(started.value.status == 204, "Assigned Unit Manager records task start in the UI")
        running = unit.request.get(origin + "/api/account/decisions")
        require(running.status == 200, "Assigned manager reloads persisted task state")
        running_card = next(d for d in running.json()["worklist"]["decisions"] if d["id"] == decision_id)
        running_task = running_card["tasks"][0]
        require(running_task["status"] == "InProgress" and len(running_task["history"]) == 1
                and running_task["history"][0]["actorId"] == "M02",
                "Task start is durable and attributed to the actual assigned manager")
        # Use the persisted server timestamp for the explicit execution receipt.
        # The browser's minute-resolution date input is not a suitable oracle
        # for a same-minute confirmation and execution.
        execution = running_task["history"][0]["recordedAt"]
        recorded = unit.request.post(task_url,
            data={"commandId": str(uuid4()), "status": 2, "executedAt": execution,
                  "evidenceReference": "browser-acceptance-manual-receipt"},
            headers={"X-OrgPilot-Antiforgery": running.json()["antiforgeryToken"]})
        require(recorded.status == 204, "Assigned manager explicitly records execution through the actual API")
        unit_page.reload(wait_until="domcontentloaded")
        expect(unit_page.get_by_text("اجراشده", exact=True)).to_be_visible()
        final_worklist = senior.request.get(origin + "/api/account/decisions")
        require(final_worklist.status == 200, "Senior reads the updated execution receipt")
        final_card = next(d for d in final_worklist.json()["worklist"]["decisions"] if d["id"] == decision_id)
        final_task = final_card["tasks"][0]
        require(final_task["status"] == "Executed" and len(final_task["history"]) == 2
                and final_task["history"][-1]["actorId"] == "M02"
                and final_task["history"][-1]["update"]["evidenceReference"] == "browser-acceptance-manual-receipt"
                and final_card["measurementStartsAt"] == final_task["history"][-1]["update"]["executedAt"]
                and final_card["measurementStartsAt"] is not None,
                "Senior follow-up records execution lineage and anchors measurement to actual execution")
        unit_page.close()
        actual.goto(origin + "/management", wait_until="domcontentloaded")
        expect(actual.get_by_role("heading", name="مرکز مدیریت", exact=True)).to_be_visible()
        phase = "management live SQL preview"
        expect(actual.get_by_role("heading", name="مدیریت شاخص‌ها", exact=True)).to_be_visible(timeout=120_000)
        configuration_url = origin + "/api/account/configuration/"
        active_url = configuration_url + "management/kpis?mode=active"
        active = senior.request.get(active_url)
        require(active.status == 200, "Senior reads the active registered KPI catalog")
        base_catalog = active.json()
        base_metric = next(item for item in base_catalog["items"] if item["kpiId"] == "K_ORG_ONTIME")
        require(base_metric["status"] == "registered" and base_metric["entityId"] == "ORG"
                and Decimal(base_metric["target"]) == 95 and Decimal(base_metric["warn"]) == 90
                and Decimal(base_metric["crit"]) == 85,
                "Active certified delivery KPI matches reference thresholds")
        expected_effective_day = base_catalog["businessDay"] + 1

        def assert_current_configuration(label):
            current = senior.request.get(active_url)
            require(current.status == 200 and current.json()["configurationVersion"] == base_catalog["configurationVersion"]
                    and current.json()["businessDay"] == base_catalog["businessDay"]
                    and current.json()["items"] == base_catalog["items"], label)

        sql = actual.locator("form").filter(has=actual.get_by_role("button", name="اجرای پیش‌نمایش محدود", exact=True))
        order_sql = "SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM orders GROUP BY CAST(created_at AS date)"
        for field, value in {"scope":"ORG","sql":order_sql,"from":"2026-10-20","through":"2026-10-20"}.items():
            sql.locator(f'[name="{field}"]').fill(value)
        with actual.expect_response(lambda r: urlparse(r.url).path.endswith("/management/kpi/sql-preview")
                                    and r.request.method == "POST", timeout=60_000) as previewed_sql:
            sql.get_by_role("button", name="اجرای پیش‌نمایش محدود", exact=True).click()
        require(previewed_sql.value.status == 200,
                "Real SQL preview HTTP status: " + str(previewed_sql.value.status) + " (expected 200)")
        sql_result = previewed_sql.value.json()
        require(sql_result["snapshotId"] == latest_id and sql_result["scopeId"] == "ORG"
                and sql_result["from"] == "2026-10-20" and sql_result["through"] == "2026-10-20"
                and sql_result["outcome"] == "available" and len(sql_result["points"]) == 1
                and sql_result["points"][0]["period"] == "2026-10-20"
                and Decimal(sql_result["points"][0]["value"]) == Decimal(latest_values["K_ORG_ORDERS"]),
                "Live scoped SQL value matches the independent SQLite order count and exact snapshot")
        expect(actual.locator("pre").filter(has_text=sql_result["resultHash"])).to_be_visible()
        unit_token = session(unit)["antiforgeryToken"]
        denied_sql = unit.request.post(configuration_url + "management/kpi/sql-preview",
            data=previewed_sql.value.request.post_data_json,
            headers={"X-OrgPilot-Antiforgery": unit_token})
        require(denied_sql.status == 403, "Unit Manager cannot use the senior SQL preview endpoint")
        assert_current_configuration("Diagnostic SQL preview does not change active configuration")

        phase = "management personal priority — fresh page and form"
        # Separate independent configuration workflows from the preceding large
        # diagnostic SQL result and verify that the real route can be reopened.
        actual.reload(wait_until="domcontentloaded")
        expect(actual.get_by_role("heading", name="اولویت‌های شخصی و آستانه‌های مجاز", exact=True)).to_be_visible(timeout=120_000)
        priority = actual.locator("form").filter(has=actual.get_by_role("button", name="پیش‌نمایش اولویت", exact=True))
        ordered = ["K_ORG_ONTIME", "K_ORG_ORDERS"]
        priority_input = priority.get_by_role("textbox", name="شناسه شاخص‌ها به ترتیب اولویت", exact=True)
        expect(priority_input).to_be_editable(timeout=20_000)
        require(True, "Personal priority form is editable after reopening management")
        phase = "management personal priority — input"
        priority_input.fill("، ".join(ordered), timeout=20_000)
        expect(priority_input).to_have_value("، ".join(ordered))
        require(priority.evaluate("(form) => form.checkValidity()"),
                "Personal priority form has valid native input")
        phase = "management personal priority — submit"
        priority_submit = priority.get_by_role("button", name="پیش‌نمایش اولویت", exact=True)
        expect(priority_submit).to_be_enabled(timeout=20_000)
        priority_submit.scroll_into_view_if_needed(timeout=20_000)
        priority_submit.click(trial=True, timeout=20_000)
        require(True, "Personal priority submit control is actionable")
        with actual.expect_response(lambda r: urlparse(r.url).path.endswith("/configuration/priority/preview")
                                    and r.request.method == "POST", timeout=60_000) as proposed_priority:
            priority_submit.click(timeout=20_000)
            phase = "management personal priority — HTTP response"
            require(True, "Personal priority submit control clicked")
        require(proposed_priority.value.status == 200,
                "Real priority preview HTTP status: " + str(proposed_priority.value.status) + " (expected 200)")
        priority_candidate = proposed_priority.value.json()
        require(priority_candidate["orderedKpiIds"] == ordered
                and priority_candidate["organizationVersion"] == base_catalog["organizationVersion"]
                and priority_candidate["effectiveDay"] == expected_effective_day,
                "Personal priority preserves explicit ordering and next-day effectiveness")
        expect(actual.get_by_text(priority_candidate["candidateId"], exact=False).first).to_be_visible()
        assert_current_configuration("Priority preview does not activate the proposal")
        foreign_priority = unit.request.post(configuration_url + "priority/confirm",
            data={"candidateId":priority_candidate["candidateId"],"confirmed":True},
            headers={"X-OrgPilot-Antiforgery":session(unit)["antiforgeryToken"]})
        require(foreign_priority.status == 403, "Another manager cannot confirm the personal priority proposal")
        with actual.expect_response(lambda r: urlparse(r.url).path.endswith("/configuration/priority/confirm")
                                    and r.request.method == "POST", timeout=60_000) as confirmed_priority:
            actual.get_by_role("button", name="تأیید همین پیش‌نمایش", exact=True).click()
        require(confirmed_priority.value.status == 204 and confirmed_priority.value.request.post_data_json ==
                {"candidateId":priority_candidate["candidateId"],"confirmed":True},
                "Owner explicitly confirms the exact personal priority candidate")
        expect(actual.get_by_role("button", name="تأیید همین پیش‌نمایش", exact=True)).to_have_count(0)
        assert_current_configuration("Confirmed personal priority does not activate on the same business day")

        phase = "management threshold revision — catalog"
        expect(actual.get_by_role("heading", name="اولویت‌های شخصی و آستانه‌های مجاز", exact=True)).to_be_visible(timeout=120_000)
        selector = actual.get_by_role("combobox", name="شاخص برای تنظیم آستانه", exact=True)
        expect(selector).to_be_enabled()
        selector.scroll_into_view_if_needed(timeout=20_000)
        selector.click(timeout=20_000)
        phase = "management threshold revision — select KPI"
        # ORG is the first visible scope and its scalar KPI catalog is ordered by KPI ID.
        actual.locator(".ant-select-dropdown:visible .ant-select-item-option-content").get_by_text(
            "ORG · تحویل به‌موقع", exact=True).click(timeout=20_000)
        require(True, "Threshold selector chooses the certified organization KPI")
        phase = "management threshold revision — preview and confirmation"
        threshold = actual.locator("form").filter(has=actual.get_by_role("button", name="پیش‌نمایش آستانه", exact=True))
        expect(threshold.locator('[name="target"]')).to_have_value(re.compile(r"95(?:\.0+)?"))
        expect(threshold.locator('[name="warn"]')).to_have_value(re.compile(r"90(?:\.0+)?"))
        threshold.locator('[name="target"]').fill("97")
        threshold.locator('[name="warn"]').fill("92")
        with actual.expect_response(lambda r: urlparse(r.url).path.endswith("/configuration/threshold/preview")
                                    and r.request.method == "POST", timeout=60_000) as proposed_threshold:
            threshold.get_by_role("button", name="پیش‌نمایش آستانه", exact=True).click()
        require(proposed_threshold.value.status == 200,
                "Real threshold preview HTTP status: " + str(proposed_threshold.value.status) + " (expected 200)")
        threshold_candidate = proposed_threshold.value.json()
        require(threshold_candidate["kpiId"] == "K_ORG_ONTIME" and threshold_candidate["entityId"] == "ORG"
                and threshold_candidate["currentDefinitionId"] == base_metric["definitionId"]
                and threshold_candidate["definitionId"] != base_metric["definitionId"]
                and threshold_candidate["organizationVersion"] == base_catalog["organizationVersion"]
                and threshold_candidate["effectiveDay"] == expected_effective_day
                and Decimal(threshold_candidate["previousTarget"]) == 95
                and Decimal(threshold_candidate["previousWarn"]) == 90
                and Decimal(threshold_candidate["target"]) == 97 and Decimal(threshold_candidate["warn"]) == 92
                and Decimal(threshold_candidate["crit"]) == 85,
                "Threshold candidate preserves the exact certified base and unchanged critical threshold")
        expect(actual.get_by_text(threshold_candidate["candidateId"], exact=False).first).to_be_visible()
        assert_current_configuration("Threshold preview leaves the active KPI definition unchanged")
        denied_threshold = unit.request.post(configuration_url + "threshold/confirm",
            data={"candidateId":threshold_candidate["candidateId"],"confirmed":True},
            headers={"X-OrgPilot-Antiforgery":session(unit)["antiforgeryToken"]})
        require(denied_threshold.status == 403, "Unit Manager cannot confirm the senior threshold candidate")
        with actual.expect_response(lambda r: urlparse(r.url).path.endswith("/configuration/threshold/confirm")
                                    and r.request.method == "POST", timeout=60_000) as confirmed_threshold:
            actual.get_by_role("button", name="تأیید همین پیش‌نمایش", exact=True).click()
        require(confirmed_threshold.value.status == 204 and confirmed_threshold.value.request.post_data_json ==
                {"candidateId":threshold_candidate["candidateId"],"confirmed":True},
                "Senior explicitly confirms the exact threshold candidate")
        expect(actual.get_by_role("button", name="تأیید همین پیش‌نمایش", exact=True)).to_have_count(0)
        assert_current_configuration("Confirmed threshold revision preserves the active definition until the next business day")

        phase = "management preview and confirmation"
        expect(actual.get_by_role("heading", name="مدیریت شاخص‌ها", exact=True)).to_be_visible(timeout=120_000)
        native = actual.locator("form").filter(has=actual.get_by_role("button", name="پیش‌نمایش تعریف شاخص", exact=True))
        for field, value in {"kpiId":"P_BROWSER_SESSIONS","entityId":"ORG","name":"Sessions",
                "unit":"count","sql":"SELECT date AS d, SUM(sessions) AS value FROM web_sessions GROUP BY date",
                "target":"20","warn":"18","crit":"15","escalate":"2","precision":"0"}.items():
            native.locator(f'[name="{field}"]').fill(value)
        with actual.expect_response(lambda r: urlparse(r.url).path.endswith("/management/kpi/preview")
                                    and r.request.method == "POST", timeout=60_000) as proposed:
            native.get_by_role("button", name="پیش‌نمایش تعریف شاخص", exact=True).click()
        require(proposed.value.status == 200, "Real UI previews native KPI with explicit values")
        candidate = proposed.value.json()
        expect(actual.get_by_text(candidate["candidateId"], exact=False).first).to_be_visible()
        with actual.expect_response(lambda r: urlparse(r.url).path.endswith("/management/kpi/confirm")
                                    and r.request.method == "POST", timeout=60_000) as confirmed:
            actual.get_by_role("button", name="تأیید همین پیش‌نمایش", exact=True).click()
        require(confirmed.value.status == 204, "Real UI confirms exact native KPI candidate")
        actual.close()
    except Exception as exc:
        # Even browser assertion diagnostics can contain URLs, cookies or data.
        # Only the fixed phase and exception category are allowed in CI logs.
        if isinstance(exc, CheckFailure):
            raise SystemExit("Workflow browser check failed at " + phase + ": " + str(exc)) from None
        raise SystemExit("Workflow browser check failed at " + phase + ": " + type(exc).__name__) from None
    finally:
        browser.close()
