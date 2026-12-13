"""Browser acceptance for the isolated HTTPS preview gateway.

Do not capture screenshots, traces, headers, credentials, or raw provider errors.
The disposable administrator is deliberately unbound and has no evidence access.
"""
import os
import secrets

from playwright.sync_api import sync_playwright


def require(condition, label):
    if not condition:
        raise AssertionError(label)
    print("PASS " + label, flush=True)


origin = os.environ["PREVIEW_ORIGIN"]
with sync_playwright() as playwright:
    browser = playwright.chromium.launch(args=["--no-proxy-server"])
    context = browser.new_context()
    page = context.new_page()
    page.set_default_timeout(30_000)
    phase = "anonymous API TLS probe"
    try:
        require(context.request.get(origin + "/api/account/session").status == 401,
                "Playwright API client trusts the temporary CA and anonymous session is denied")
        product_paths = [
            "/api/account/reports",
            "/api/account/reports/version?versionRef=report-version/absent",
            "/api/account/dashboard/dates?from=2026-11-01&through=2026-11-30",
            "/api/account/dashboard/hierarchy",
            "/api/account/dashboard/catalog?scopeId=ORG",
            "/api/account/dashboard/scope?scopeId=ORG",
            "/api/account/dashboard/workload?scopeId=ORG",
            "/api/account/questions/history",
            "/api/account/dashboard/history?scopeId=ORG&measure=KPI&from=2026-11-29&through=2026-11-30",
            "/api/account/dashboard/comparison?scopeId=ORG&measure=KPI&from=2026-11-30&through=2026-11-30",
            "/api/account/dashboard/sales-target?scopeId=U_SAL",
            "/api/account/dashboard/workflows?scopeId=ORG",
            "/api/account/questions/absent",
            "/api/account/documents/absent",
            "/api/account/decisions",
        ]
        for route in product_paths:
            require(context.request.get(origin + route).status == 401,
                    "Anonymous product read denied: " + route)
        phase = "browser OIDC login"
        # Enter from the actual WebApp, not the backend challenge endpoint.
        page.goto(origin + "/", wait_until="domcontentloaded")
        page.locator("#username").wait_for(state="visible")
        require("/realms/orgpilot/" in page.url, "Signed-out WebApp opens Keycloak directly")
        html = page.locator("html")
        require((html.get_attribute("lang") or "").startswith("fa"), "Login language is Persian")
        require(html.get_attribute("dir") == "rtl", "Login direction is RTL")
        require(html.get_attribute("data-theme") == "dark", "Login defaults to DIDRAH dark theme")
        require(page.evaluate("getComputedStyle(document.body).fontFamily.includes('Dastkhat')"),
                "Login uses the shared local typography")
        require(page.evaluate("async () => (await document.fonts.load('400 15px Dastkhat')).length > 0"),
                "Dastkhat font loads from the identity theme")
        theme = page.locator(".didrah-theme-switch")
        theme.get_by_role("button", name="حالت روشن", exact=True).click()
        require(html.get_attribute("data-theme") == "light", "Light mode is available")
        theme.get_by_role("button", name="حالت تیره", exact=True).click()
        require(html.get_attribute("data-theme") == "dark", "Dark mode can be restored")
        phase = "localized invalid login"
        page.locator("#username").fill(os.environ["ORGPILOT_FIRST_ADMIN_USERNAME"])
        page.locator("#password").fill("invalid-" + secrets.token_hex(16))
        page.locator("#kc-login").click()
        page.get_by_text("نام کاربری یا رمز عبور نادرست است.", exact=True).first.wait_for(state="visible")
        require(context.request.get(origin + "/api/account/session").status == 401,
                "Invalid login does not create a product session")
        require(html.get_attribute("data-theme") == "dark", "Theme survives a failed credential submission")
        phase = "valid login and required password change"
        page.locator("#username").fill(os.environ["ORGPILOT_FIRST_ADMIN_USERNAME"])
        page.locator("#password").fill(os.environ["ORGPILOT_FIRST_ADMIN_PASSWORD"])
        page.locator("#kc-login").click()
        page.locator("#password-new").wait_for(state="visible")
        require(html.get_attribute("dir") == "rtl", "Required password-change page remains RTL")
        page.locator("#password-new").fill(os.environ["PREVIEW_NEW_PASSWORD"])
        page.locator("#password-confirm").fill(os.environ["PREVIEW_NEW_PASSWORD"])
        page.locator('input[type="submit"], button[type="submit"]').first.click()
        page.wait_for_url(origin + "/dashboard", wait_until="domcontentloaded")
        require(page.url == origin + "/dashboard", "Real administrator returns to Web Dashboard origin")
        phase = "authenticated session API"
        response = context.request.get(origin + "/api/account/session")
        require(response.status == 200, "Authenticated Backend session")
        session = response.json()
        require(session["canManageAccounts"] is True and session["managerId"] is None,
                "Account administrator is not a management identity")
        require(session["pageAccess"] == "forbidden" and session["capabilities"] == []
                and session["dashboard"] is None, "Unbound administrator has no dashboard or evidence grants")
        phase = "unbound account administrator product denial"
        for route in product_paths:
            denied_response = context.request.get(origin + route, max_redirects=0)
            require(denied_response.status == 403,
                    f"Unbound account administrator cannot read manager product data: {route} "
                    f"(expected 403, received {denied_response.status})")
        phase = "first-install route without analytical permissions"
        setup = context.request.get(origin + "/api/account/first-install")
        require(setup.status == 200 and setup.json()["state"] == "available",
                "An eligible administrator may inspect initial setup without a snapshot")
        page.goto(origin + "/setup", wait_until="domcontentloaded")
        page.get_by_role("heading", name="راه‌اندازی اولیهٔ سازمان").wait_for(state="visible")
        require(True, "Actual setup route renders before any analytical projection")
        question = {"questionId": "preview-denied-question", "conversationId": "preview-denied-session",
                    "text": "شاخص را نمایش بده", "scopeId": "ORG", "resource": "metrics",
                    "mode": "registered", "measure": "KPI"}
        require(context.request.post(origin + "/api/account/questions", data=question,
                                      headers={"X-OrgPilot-Antiforgery": session["antiforgeryToken"]}).status == 403,
                "An authenticated unbound account cannot submit a question even with a valid CSRF token")
        payload = {"username": "unused-manager", "temporaryPassword": secrets.token_hex(24),
                   "managerId": "nonexistent"}
        phase = "missing antiforgery token"
        denied = context.request.post(origin + "/api/account/managers", data=payload)
        require(denied.status == 400, "Missing antiforgery token is rejected")
        phase = "authorized account mutation without projection"
        absent = context.request.post(origin + "/api/account/managers", data=payload,
                                      headers={"X-OrgPilot-Antiforgery": session["antiforgeryToken"]})
        require(absent.status == 409, "Existing manager endpoint cannot bind without an authoritative projection")
        phase = "analytical evidence denial"
        require(context.request.get(origin + "/api/account/evidence?resource=Metrics&purpose=MonitorPerformance"
                                    "&scopeId=ORG").status == 409,
                "No analytical snapshot is manufactured")
    except Exception as exc:
        # Playwright exceptions can include protocol URLs with authorization codes.
        # Report only the error category and fixed assertion labels.
        if isinstance(exc, AssertionError):
            raise SystemExit(str(exc)) from None
        # Emit a fixed phase and allowlisted category only; never the raw exception.
        categories = {
            "SELF_SIGNED_CERT_IN_CHAIN": "untrusted certificate chain",
            "DEPTH_ZERO_SELF_SIGNED_CERT": "untrusted self-signed certificate",
            "UNABLE_TO_VERIFY_LEAF_SIGNATURE": "unverified leaf certificate",
            "UNABLE_TO_GET_ISSUER_CERT_LOCALLY": "untrusted issuer",
            "self signed certificate": "untrusted certificate chain",
            "unable to verify the first certificate": "unverified leaf certificate",
            "ERR_CERT_AUTHORITY_INVALID": "untrusted browser certificate",
            "ERR_TLS_CERT_ALTNAME_INVALID": "certificate hostname mismatch",
            "ECONNREFUSED": "connection refused",
            "ENOTFOUND": "DNS lookup failed",
            "ETIMEDOUT": "connection timeout",
        }
        category = next((label for code, label in categories.items() if code in str(exc)),
                        type(exc).__name__)
        raise SystemExit("Preview browser check failed at " + phase + ": " + category) from None
    finally:
        context.close()
        browser.close()
