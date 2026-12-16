#!/usr/bin/env python3
"""Run the Assistant Shell UI against controlled, model-free API fixtures."""

from __future__ import annotations

import json
import os
import subprocess
import sys
import time
import urllib.error
import urllib.request
from pathlib import Path
from typing import Any

from playwright.sync_api import BrowserContext, Page, Route, sync_playwright


ROOT = Path(__file__).resolve().parents[2]
WEB_APP = ROOT / "src" / "WebApp"
ARTIFACTS = Path(os.environ.get("ASSISTANT_UI_ARTIFACTS", ROOT / "artifacts" / "assistant-ui-review"))
ORIGIN = os.environ.get("ASSISTANT_UI_ORIGIN", "http://127.0.0.1:4173")
ARTIFACTS.mkdir(parents=True, exist_ok=True)

session_state: dict[str, Any] = {
    "managerId": "manager-1",
    "capabilities": ["home", "assistant", "dashboard", "workflow-control"],
    "snapshotId": "snapshot-1",
    "scopeId": "ORG",
    "organizationVersion": "org-v1",
    "policyVersion": "policy-v1",
    "canManageAccounts": True,
}
submitted_items: list[dict[str, Any]] = []
status_counts: dict[str, int] = {}

def require(condition: bool, message: str) -> None:
    if not condition:
        raise AssertionError(message)


def account_session() -> dict[str, Any]:
    return {
        "managerId": session_state["managerId"],
        "displayName": "سارا توانا",
        "canManageAccounts": session_state["canManageAccounts"],
        "antiforgeryToken": "assistant-ui-fixture-token",
        "pageAccess": "authorized",
        "capabilities": session_state["capabilities"],
        "dashboard": {
            "role": "seniorManager",
            "managedScopeType": "organization",
            "scopeId": session_state["scopeId"],
            "scopeDisplayName": "سازمان دیدراه",
            "organizationVersion": session_state["organizationVersion"],
            "policyVersion": session_state["policyVersion"],
            "snapshotId": session_state["snapshotId"],
            "visibleScopes": [{"id": session_state["scopeId"], "parentId": None}],
        },
    }


def history_items() -> list[dict[str, Any]]:
    if session_state["managerId"] != "manager-1":
        return []
    seeded = [
        {
            "jobId": "job-1",
            "questionId": "question-1",
            "conversationId": "conversation-1",
            "text": "فروش این هفته را خلاصه کن",
            "scopeId": "ORG",
            "snapshotId": "snapshot-1",
            "createdAt": "2026-12-15T08:30:00Z",
            "resource": "metrics",
        },
        {
            "jobId": "job-2",
            "questionId": "question-2",
            "conversationId": "conversation-2",
            "text": "کدام سفارش‌ها نیاز به پیگیری دارند؟",
            "scopeId": "ORG",
            "snapshotId": "snapshot-1",
            "createdAt": "2026-12-15T07:15:00Z",
            "resource": "workflow",
        },
    ]
    return seeded + submitted_items


def history_page() -> dict[str, Any]:
    return {
        "managerId": session_state["managerId"],
        "organizationVersion": session_state["organizationVersion"],
        "policyVersion": session_state["policyVersion"],
        "items": history_items(),
        "nextBeforeCreatedAt": None,
        "nextBeforeJobId": None,
    }


def question_status(job_id: str) -> dict[str, Any]:
    item = next((entry for entry in history_items() if entry["jobId"] == job_id), None)
    if item is None:
        return {"state": "failed", "resultRef": None, "validationReceiptRef": None,
                "failureCode": "not_found", "answer": None, "presentation": None}
    if job_id.startswith("job-submitted-"):
        status_counts[job_id] = status_counts.get(job_id, 0) + 1
        if status_counts[job_id] <= 2:
            return {"state": "leased", "resultRef": None, "validationReceiptRef": None,
                    "failureCode": None, "answer": None, "presentation": None}
    answer = {
        "question_id": item["questionId"],
        "manager_id": session_state["managerId"],
        "answer_status": "answered",
        "answer_fa": "این پاسخ آزمایشی فقط برای بررسی رابط کاربری است.",
    }
    return {
        "state": "succeeded",
        "resultRef": job_id + "/answer",
        "validationReceiptRef": "fixture-receipt-" + job_id,
        "failureCode": None,
        "answer": answer,
        "presentation": None,
    }


def fulfill_json(route: Route, value: Any, status: int = 200) -> None:
    route.fulfill(status=status, content_type="application/json", body=json.dumps(value, ensure_ascii=False))


def mock_api(route: Route) -> None:
    request = route.request
    path = request.url.split("?", 1)[0]
    if path.endswith("/api/account/session"):
        fulfill_json(route, account_session())
    elif path.endswith("/api/account/configuration-access"):
        route.fulfill(status=204, body="")
    elif path.endswith("/api/account/first-install"):
        # A null no-setup fixture keeps the separate account-provisioning capability visible.
        route.fulfill(status=200, content_type="application/json", body="null")
    elif path.endswith("/api/account/decisions"):
        fulfill_json(route, {"worklist": {"decisions": [], "visibleScopes": [session_state["scopeId"]],
            "assignableManagers": [], "canPropose": False, "proposals": []}, "antiforgeryToken": "assistant-ui-fixture-token"})
    elif path.endswith("/api/account/questions/history"):
        fulfill_json(route, history_page())
    elif path.endswith("/api/account/reports"):
        fulfill_json(route, {"snapshotId": session_state["snapshotId"], "scopeId": session_state["scopeId"],
                             "items": [], "nextBeforeVersionRef": None})
    elif path.endswith("/api/account/questions") and request.method == "POST":
        body = request.post_data_json
        job_id = "job-submitted-" + str(len(submitted_items) + 1)
        submitted_items.append({
            "jobId": job_id,
            "questionId": body["questionId"],
            "conversationId": body["conversationId"],
            "text": body["text"],
            "scopeId": body["scopeId"],
            "snapshotId": body["expectedSnapshotId"],
            "createdAt": "2026-12-15T09:00:00Z",
            "resource": body.get("resource") or "metrics",
        })
        fulfill_json(route, {"jobId": job_id})
    elif "/api/account/questions/" in path:
        fulfill_json(route, question_status(path.rsplit("/", 1)[-1]))
    else:
        # Unused feature APIs return a quiet empty fixture; dedicated access checks below cover denial.
        fulfill_json(route, None)


def wait_for_server(origin: str, server: subprocess.Popen[bytes] | None) -> None:
    deadline = time.monotonic() + 60
    while time.monotonic() < deadline:
        if server and server.poll() is not None:
            raise RuntimeError("Vite stopped before becoming ready")
        try:
            with urllib.request.urlopen(origin, timeout=2):
                return
        except (urllib.error.URLError, TimeoutError):
            time.sleep(0.25)
    raise TimeoutError("Vite did not become ready within 60 seconds")


def capture(page: Page, name: str) -> None:
    page.screenshot(path=str(ARTIFACTS / name), full_page=False, animations="disabled")


def visible_panel(page: Page) -> str:
    panel = page.locator(".didrah-assistant-shell-panel")
    panel.wait_for(state="visible")
    return panel.get_attribute("data-assistant-mode") or ""


def panel_bounds(page: Page) -> dict[str, float]:
    return page.evaluate("""() => {
      const rect = document.querySelector('.didrah-assistant-shell-panel').getBoundingClientRect();
      return {left: rect.left, top: rect.top, right: rect.right, bottom: rect.bottom,
        width: rect.width, height: rect.height, viewportWidth: innerWidth, viewportHeight: innerHeight};
    }""")


def assert_panel_within_viewport(page: Page) -> None:
    bounds = panel_bounds(page)
    require(bounds["left"] >= -1 and bounds["top"] >= -1, f"Panel escaped top/left viewport bounds: {bounds}")
    require(bounds["right"] <= bounds["viewportWidth"] + 1, f"Panel escaped right viewport bound: {bounds}")
    require(bounds["bottom"] <= bounds["viewportHeight"] + 1, f"Panel escaped bottom viewport bound: {bounds}")
    overflow = page.evaluate("document.documentElement.scrollWidth > document.documentElement.clientWidth")
    require(not overflow, "Assistant layout introduced horizontal page overflow")


def run_browser_review() -> None:
    with sync_playwright() as playwright:
        browser = playwright.chromium.launch(headless=True)
        context: BrowserContext | None = None
        trace_path = ARTIFACTS / "assistant-ui-trace.zip"
        try:
            context = browser.new_context(
                viewport={"width": 1920, "height": 1080},
                locale="fa-IR",
                timezone_id="Asia/Tehran",
            )
            context.tracing.start(screenshots=True, snapshots=True, sources=True)
            try:
                _run_assistant_scenario(context)
            except BaseException:
                try:
                    context.tracing.stop(path=str(trace_path))
                except Exception:
                    pass
                raise
            else:
                context.tracing.stop(path=str(trace_path))
        finally:
            if context is not None:
                try:
                    context.close()
                except Exception:
                    pass
            try:
                browser.close()
            except Exception:
                pass


def _run_assistant_scenario(context: BrowserContext) -> None:
    console_errors: list[str] = []
    page_errors: list[str] = []
    page = context.new_page()
    page.on("console", lambda message: console_errors.append(message.text) if message.type == "error" else None)
    page.on("pageerror", lambda error: page_errors.append(str(error)))
    context.route("**/api/account/**", mock_api)

    # A host route and its query stay intact when the global panel opens and changes presentation.
    host_url = ORIGIN + "/?view=worklist&fixture=keep"
    page.goto(host_url, wait_until="domcontentloaded")
    page.get_by_role("navigation", name="ناوبری اصلی").wait_for(state="visible")
    nav = page.get_by_role("navigation", name="ناوبری اصلی").locator(".didrah-primary-nav-select")
    labels = [label.strip() for label in nav.all_text_contents()]
    require(labels == ["خانه", "داشبورد مدیریتی", "اتاق کنترل گردش کار", "گزارش‌ها"],
            f"Unexpected primary navigation order: {labels}")
    require("دستیار هوشمند" not in labels and "راه‌اندازی اولیه" not in labels and "ایجاد حساب مدیران" not in labels,
            "Assistant/setup/account routes must not appear in the primary navigation")
    require(page.get_by_role("button", name="باز کردن دستیار هوشمند دیدراه").count() == 1,
            "Closed Assistant persona is missing")
    require(page.get_by_text("گزارش صبحگاهی").count() == 0,
            "Morning Brief must not appear in the redesigned Assistant entry")
    require(page.evaluate("document.documentElement.dir") == "rtl", "Product page must be RTL")
    capture(page, "closed-1920x1080.png")

    # A permitted account can still open administrator account creation from Settings.
    page.get_by_role("button", name="تنظیمات").click()
    page.get_by_role("menuitem", name="ایجاد حساب مدیران").wait_for(state="visible")
    page.keyboard.press("Escape")
    page.get_by_role("button", name="تنظیمات").click()
    page.keyboard.press("Escape")

    # The persona intentionally keeps animating, so Playwright's stability wait never settles.
    page.get_by_role("button", name="باز کردن دستیار هوشمند دیدراه").click(force=True)
    mode = visible_panel(page)
    require(page.url == host_url, "Opening Assistant changed the host route query")
    require(mode == "docked", f"Expected the initial wide-screen panel to be pinned, got {mode}")
    require(page.get_by_role("button", name="برداشتن پین").get_attribute("aria-pressed") == "true",
            "New Assistant panel must open pinned")
    require(page.locator(".didrah-application-content").evaluate("element => element.clientWidth") >= 600,
            "Pinned panel compressed the primary page below 600px")
    document_reference = page.locator(".didrah-assistant-document-reference")
    require(document_reference.count() == 1 and not document_reference.evaluate("element => element.open"),
            "The report-version picker must remain a collapsed document-analysis prerequisite")
    capture(page, "pinned-1920x1080.png")
    # The conversation instance and the host URL survive an in-app page change.
    composer = page.get_by_role("textbox", name="متن پیام")
    composer.fill("پیش‌نویس باید با تغییر صفحه باقی بماند")
    page.get_by_role("button", name="داشبورد مدیریتی").click()
    page.wait_for_url("**/dashboard")
    require(visible_panel(page) == "docked", "Assistant panel closed during page navigation")
    require(composer.input_value() == "پیش‌نویس باید با تغییر صفحه باقی بماند", "Draft was lost during page navigation")
    page.get_by_role("button", name="خانه").click()
    page.wait_for_url(ORIGIN + "/")
    require(page.url == ORIGIN + "/", "Returning to Home did not navigate to the expected host route")
    home_url = page.url

    # History opens inside the panel and selects the persisted authorized conversation.
    page.get_by_role("button", name="نمایش تاریخچهٔ گفت‌وگوها").click()
    history = page.locator("#didrah-assistant-history")
    history.wait_for(state="visible")
    require(page.evaluate("Boolean(document.activeElement?.closest('#didrah-assistant-history'))"),
            "Opening history did not move focus into the overlay")
    require(page.locator(".didrah-assistant-conversation").get_attribute("inert") is not None,
            "Conversation controls remained keyboard-accessible behind the history overlay")
    capture(page, "history-1920x1080.png")
    require(history.get_by_role("button", name="فروش این هفته را خلاصه کن").count() == 1,
            "Conversation history did not render the fixture conversation")
    history.get_by_role("button", name="فروش این هفته را خلاصه کن").click()
    page.get_by_text("این پاسخ آزمایشی فقط برای بررسی رابط کاربری است.").wait_for(state="visible")
    require(page.get_by_text("فروش این هفته را خلاصه کن").count() >= 1, "Selected conversation transcript is missing")
    history.wait_for(state="hidden")
    require(page.evaluate("document.activeElement.getAttribute('aria-label') === 'نمایش تاریخچهٔ گفت‌وگوها'"),
            "Selecting a conversation did not restore focus to the history control")
    composer.fill("پیش‌نویس هنگام بررسی نشست باقی می‌ماند")
    page.evaluate(
        "Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => 'hidden' });"
        "document.dispatchEvent(new Event('visibilitychange'))"
    )
    page.locator(".didrah-assistant-session-check").wait_for(state="visible")
    require(page.get_by_text("این پاسخ آزمایشی فقط برای بررسی رابط کاربری است.").count() == 0,
            "Assistant history remained visible while session revalidation was pending")
    page.evaluate(
        "Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => 'visible' });"
        "document.dispatchEvent(new Event('visibilitychange'))"
    )
    page.get_by_text("این پاسخ آزمایشی فقط برای بررسی رابط کاربری است.").wait_for(state="visible")
    require(composer.input_value() == "پیش‌نویس هنگام بررسی نشست باقی می‌ماند",
            "Session revalidation discarded the same-session draft")
    page.get_by_role("button", name="گفت‌وگوی جدید").click()
    require(composer.input_value() == "", "New conversation did not clear the prior draft")
    composer.fill("پرسش پذیرفته‌شده باید هنگام جابه‌جایی گفت‌وگو پیگیری شود")
    page.get_by_role("button", name="ارسال پیام").click()
    page.get_by_role("button", name="توقف تولید پاسخ").wait_for(state="visible")
    page.get_by_role("button", name="نمایش تاریخچهٔ گفت‌وگوها").click()
    history = page.locator("#didrah-assistant-history")
    history.get_by_role("button", name="کدام سفارش‌ها نیاز به پیگیری دارند؟").click()
    page.get_by_text("این پاسخ آزمایشی فقط برای بررسی رابط کاربری است.").wait_for(state="visible")
    composer.fill("تا پایان پاسخ قبلی غیرفعال می‌ماند")
    blocked_send = page.get_by_role("button", name="توقف تولید پاسخ")
    require(blocked_send.is_disabled(), "A different conversation bypassed the active-job submission limit")
    page.get_by_role("button", name="ارسال پیام").wait_for(state="visible", timeout=10000)
    require(not page.get_by_role("button", name="ارسال پیام").is_disabled(),
            "The Assistant did not resume sending after the background job settled")
    page.get_by_role("button", name="گفت‌وگوی جدید").click()
    composer.fill("پیش‌نویس باید بین حالت‌های پنل حفظ شود")

    # Unpinned mode remains draggable and usable without changing the route.
    page.get_by_role("button", name="برداشتن پین").click()
    require(visible_panel(page) == "floating", "Unpin did not move the Assistant into floating mode")
    require(page.url == home_url, "Changing Assistant presentation changed the current host route")
    require(composer.input_value() == "پیش‌نویس باید بین حالت‌های پنل حفظ شود", "Unpin lost the conversation draft")
    capture(page, "floating-1920x1080.png")
    header = page.locator(".didrah-assistant-panel-header")
    before_drag = panel_bounds(page)
    box = header.bounding_box()
    require(box is not None, "Floating Assistant header is not visible")
    page.mouse.move(box["x"] + box["width"] / 2, box["y"] + box["height"] / 2)
    page.mouse.down()
    page.mouse.move(box["x"] + box["width"] / 2 + 160, box["y"] + box["height"] / 2 + 80, steps=6)
    page.mouse.up()
    assert_panel_within_viewport(page)
    after_drag = panel_bounds(page)
    require(after_drag["left"] != before_drag["left"] or after_drag["top"] != before_drag["top"],
            "Floating Assistant did not move when dragged")
    separator = page.get_by_role("separator", name="تغییر اندازهٔ پنل دستیار")
    separator.focus()
    page.keyboard.press("ArrowRight")
    assert_panel_within_viewport(page)
    page.get_by_role("button", name="پین کردن پنل").click()
    require(visible_panel(page) == "docked", "Pin did not return the panel to the left dock")
    require(composer.input_value() == "پیش‌نویس باید بین حالت‌های پنل حفظ شود", "Pin lost the conversation draft")

    # Keyboard resize and explicit modal controls work, trap focus, and restore it.
    separator = page.get_by_role("separator", name="تغییر اندازهٔ پنل دستیار")
    width_before = int(separator.get_attribute("aria-valuenow") or "0")
    separator.focus()
    page.keyboard.press("ArrowRight")
    require(int(separator.get_attribute("aria-valuenow") or "0") == width_before + 16,
            "Keyboard resize did not update the Assistant width")
    page.get_by_role("button", name="بزرگ‌نمایی پنل").click()
    dialog = page.get_by_role("dialog", name="پنل گفت‌وگوی دستیار")
    dialog.wait_for(state="visible")
    require(dialog.get_attribute("aria-modal") == "true", "Maximized panel is not modal")
    require(page.evaluate("document.activeElement.getAttribute('aria-label')") == "بستن دستیار",
            "Modal opening did not move focus into the dialog")
    capture(page, "modal-1920x1080.png")
    page.get_by_role("button", name="نمایش تاریخچهٔ گفت‌وگوها").click()
    modal_history = page.locator("#didrah-assistant-history")
    modal_history.wait_for(state="visible")
    require(page.evaluate("Boolean(document.activeElement?.closest('#didrah-assistant-history'))"),
            "Modal history did not receive focus")
    page.keyboard.press("Escape")
    require(visible_panel(page) == "modal", "Escape from history closed the containing modal")
    require(page.evaluate("document.activeElement.getAttribute('aria-label') === 'نمایش تاریخچهٔ گفت‌وگوها'"),
            "Closing modal history did not restore focus to its trigger")
    for _ in range(12):
        page.keyboard.press("Tab")
        require(page.evaluate("document.querySelector('.didrah-assistant-shell-panel').contains(document.activeElement)"),
                "Tab escaped the modal focus trap")
    page.keyboard.press("Escape")
    require(visible_panel(page) == "docked", "Escape did not restore the previous pinned panel state")
    require(composer.input_value() == "پیش‌نویس باید بین حالت‌های پنل حفظ شود", "Modal exit lost the conversation draft")
    require(page.evaluate("document.activeElement.hasAttribute('data-assistant-maximize')"),
            "Closing modal did not restore focus to the maximize control")

    # Resizing across the configured threshold enters Modal; Home restores the prior state.
    separator = page.get_by_role("separator", name="تغییر اندازهٔ پنل دستیار")
    resize_box = separator.bounding_box()
    require(resize_box is not None, "Assistant resize handle is not visible")
    page.mouse.move(resize_box["x"] + resize_box["width"] / 2, resize_box["y"] + resize_box["height"] / 2)
    page.mouse.down()
    page.mouse.move(resize_box["x"] + resize_box["width"] / 2 + 1000, resize_box["y"] + resize_box["height"] / 2, steps=10)
    page.mouse.up()
    require(visible_panel(page) == "modal", "Crossing the resize threshold did not enter Modal")
    page.get_by_role("separator", name="تغییر اندازهٔ پنل دستیار").focus()
    page.keyboard.press("Home")
    require(visible_panel(page) == "docked", "Keyboard resize below the threshold did not restore the pinned panel")

    # The old Assistant URL acts as a capability-guarded compatibility route.
    page.goto(ORIGIN + "/assistant?conversation=conversation-1&scope=ORG&snapshot=snapshot-1",
              wait_until="domcontentloaded")
    page.wait_for_url(ORIGIN + "/")
    require(visible_panel(page) == "docked", "Legacy Assistant route did not open the shell panel")
    page.get_by_text("این پاسخ آزمایشی فقط برای بررسی رابط کاربری است.").wait_for(state="visible")

    # Check desktop review sizes, reduced motion, and both themes in the real Chromium layout engine.
    page.get_by_role("button", name="حالت روشن").click()
    require(page.locator("html").get_attribute("data-theme") == "light", "Light theme did not apply")
    capture(page, "pinned-light-1920x1080.png")
    page.get_by_role("button", name="حالت تیره").click()
    require(page.locator("html").get_attribute("data-theme") == "dark", "Dark theme did not apply")
    page.get_by_role("button", name="بستن دستیار").click()
    persona = page.get_by_role("button", name="باز کردن دستیار هوشمند دیدراه")
    page.emulate_media(reduced_motion="reduce")
    for activity in ("ready", "processing"):
        persona.evaluate("(element, value) => element.setAttribute('data-activity', value)", activity)
        animations = persona.evaluate("""element => [element, element.querySelector('.didrah-assistant-persona-cloud'),
          element.querySelector('.didrah-assistant-persona-eyes')].map(node => getComputedStyle(node).animationName)""")
        require(all(animation == "none" for animation in animations),
                f"Reduced motion did not disable {activity} persona animation: {animations}")
    page.emulate_media(reduced_motion="no-preference")
    persona.click(force=True)
    require(visible_panel(page) == "docked", "Assistant did not reopen after the reduced-motion check")

    for width, height in [(1920, 1080), (1440, 900), (1280, 720), (1024, 768)]:
        page.set_viewport_size({"width": width, "height": height})
        page.wait_for_timeout(150)
        mode = visible_panel(page)
        require(mode in ("docked", "floating"), f"Unexpected default panel mode at {width}x{height}: {mode}")
        assert_panel_within_viewport(page)
        if mode == "docked":
            content_width = page.locator(".didrah-application-content").evaluate("element => element.clientWidth")
            require(content_width >= 600, f"Docking compressed the page below 600px at {width}x{height}")
        capture(page, f"layout-{width}x{height}.png")

    # Capability denial must prevent both the persona entry and the legacy route from opening the Assistant.
    session_state["capabilities"] = ["home", "dashboard"]
    page.goto(ORIGIN + "/assistant?conversation=conversation-1", wait_until="domcontentloaded")
    page.get_by_text("دسترسی ممنوع", exact=True).wait_for(state="visible")
    require(page.get_by_role("button", name="باز کردن دستیار هوشمند دیدراه").count() == 0,
            "Assistant persona appeared without the Assistant capability")
    require(page.locator(".didrah-assistant-shell-panel").count() == 0,
            "Assistant panel mounted without the Assistant capability")

    if console_errors or page_errors:
        raise AssertionError(f"Browser console/page errors: {console_errors + page_errors}")

def main() -> int:
    server: subprocess.Popen[bytes] | None = None
    server_log = None
    try:
        if "ASSISTANT_UI_ORIGIN" not in os.environ:
            npm = "npm.cmd" if os.name == "nt" else "npm"
            server_log = (ARTIFACTS / "vite.log").open("wb")
            server = subprocess.Popen(
                [npm, "run", "dev", "--", "--host", "127.0.0.1", "--port", "4173", "--strictPort"],
                cwd=WEB_APP,
                stdout=server_log,
                stderr=subprocess.STDOUT,
            )
        wait_for_server(ORIGIN, server)
        run_browser_review()
        print(f"Assistant UI review passed; screenshots and trace: {ARTIFACTS}")
        return 0
    except Exception as error:
        print(f"Assistant UI review failed: {error}", file=sys.stderr)
        return 1
    finally:
        if server:
            server.terminate()
            try:
                server.wait(timeout=10)
            except subprocess.TimeoutExpired:
                server.kill()
        if server_log:
            server_log.close()


if __name__ == "__main__":
    raise SystemExit(main())
