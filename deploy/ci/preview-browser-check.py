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
    try:
        # Navigate directly to the supported Backend OIDC entry point through the gateway.
        page.goto(origin + "/api/account/login", wait_until="domcontentloaded")
        page.locator("#username").fill(os.environ["ORGPILOT_FIRST_ADMIN_USERNAME"])
        page.locator("#password").fill(os.environ["ORGPILOT_FIRST_ADMIN_PASSWORD"])
        page.locator("#kc-login").click()
        page.locator("#password-new").fill(os.environ["PREVIEW_NEW_PASSWORD"])
        page.locator("#password-confirm").fill(os.environ["PREVIEW_NEW_PASSWORD"])
        page.locator('input[type="submit"], button[type="submit"]').first.click()
        page.wait_for_url(origin + "/dashboard", wait_until="domcontentloaded")
        require(page.url == origin + "/dashboard", "Real administrator returns to Web Dashboard origin")
        response = context.request.get(origin + "/api/account/session")
        require(response.status == 200, "Authenticated Backend session")
        session = response.json()
        require(session["canManageAccounts"] is True and session["managerId"] is None,
                "Account administrator is not a management identity")
        require(session["pageAccess"] == "forbidden" and session["capabilities"] == []
                and session["dashboard"] is None, "Unbound administrator has no dashboard or evidence grants")
        payload = {"username": "unused-manager", "temporaryPassword": secrets.token_hex(24),
                   "managerId": "nonexistent"}
        denied = context.request.post(origin + "/api/account/managers", data=payload)
        require(denied.status == 400, "Missing antiforgery token is rejected")
        absent = context.request.post(origin + "/api/account/managers", data=payload,
                                      headers={"X-OrgPilot-Antiforgery": session["antiforgeryToken"]})
        require(absent.status == 409, "Existing manager endpoint cannot bind without an authoritative projection")
        require(context.request.get(origin + "/api/account/evidence?resource=Metrics&purpose=MonitorPerformance"
                                    "&scopeId=ORG").status == 409,
                "No analytical snapshot is manufactured")
    except Exception as exc:
        # Playwright exceptions can include protocol URLs with authorization codes.
        # Report only the error category and fixed assertion labels.
        if isinstance(exc, AssertionError):
            raise SystemExit(str(exc)) from None
        raise SystemExit("Preview browser check failed: " + type(exc).__name__) from None
    finally:
        context.close()
        browser.close()
