"""Capture the real native Keycloak login UI on an isolated CI installation.

Only screenshots of the page viewport, with no browser URL or credentials.
Do not enable traces, video, request logging, or production access.
"""
import base64
import hashlib
import os
from pathlib import Path
import secrets
from urllib.parse import urlencode

from playwright.sync_api import sync_playwright, expect


def capture(page, output, filename):
    # Never capture credential inputs populated with actual fixture values.
    page.evaluate("""async () => {
      for (const input of document.querySelectorAll('input')) {
        if (['text', 'password', 'email', 'tel'].includes(input.type)) input.value = '';
      }
      if (document.activeElement instanceof HTMLElement) document.activeElement.blur();
      await document.fonts.ready;
    }""")
    page.screenshot(path=str(output / filename), animations="disabled", caret="hide")
    print("Captured " + filename, flush=True)


def main():
    if os.environ.get("GITHUB_ACTIONS") != "true" or os.environ.get("RUNNER_ENVIRONMENT") != "github-hosted":
        raise RuntimeError("Use a disposable GitHub-hosted runner only.")
    output = Path(os.environ["LOGIN_SCREENSHOT_DIR"])
    output.mkdir(parents=True, exist_ok=True)
    issuer = "http://localhost:8081/realms/orgpilot"
    verifier = secrets.token_urlsafe(48)
    challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).decode().rstrip("=")
    params = {
        "client_id": "orgpilot-web",
        "redirect_uri": "http://localhost:5080/signin-oidc",
        "response_type": "code",
        "scope": "openid",
        "code_challenge": challenge,
        "code_challenge_method": "S256",
        "state": secrets.token_urlsafe(24),
        "ui_locales": "fa",
    }
    with sync_playwright() as playwright:
        browser = playwright.chromium.launch(args=["--no-proxy-server"])
        context = browser.new_context(viewport={"width": 1920, "height": 1080}, device_scale_factor=1,
                                      reduced_motion="reduce", locale="fa-IR")
        page = context.new_page()
        page.set_default_timeout(45_000)
        phase = "initial login"
        try:
            page.goto(issuer + "/protocol/openid-connect/auth?" + urlencode(params), wait_until="domcontentloaded")
            expect(page.locator("#username")).to_be_visible()
            expect(page.locator("html")).to_have_attribute("dir", "rtl")
            expect(page.locator("html")).to_have_attribute("data-theme", "dark")
            expect(page.locator("#kc-login")).to_have_value("ورود به دیدراه") if page.locator("#kc-login").evaluate("el => el.tagName") == "INPUT" else expect(page.locator("#kc-login")).to_have_text("ورود به دیدراه")
            if not page.evaluate("async () => (await document.fonts.load('400 15px Dastkhat')).length > 0"):
                raise AssertionError("Dastkhat font was not loaded")
            capture(page, output, "login-dark.png")
            phase = "light theme"
            switch = page.locator(".didrah-theme-switch")
            expect(switch.get_by_role("button")).to_have_count(2)
            expect(switch.locator("button > svg")).to_have_count(2)
            expect(switch.get_by_role("button", name="حالت تیره", exact=True)).to_have_attribute("aria-pressed", "true")
            switch.get_by_role("button", name="حالت روشن", exact=True).click()
            expect(switch.get_by_role("button", name="حالت روشن", exact=True)).to_have_attribute("aria-pressed", "true")
            expect(page.locator("html")).to_have_attribute("data-theme", "light")
            capture(page, output, "login-light.png")
            switch.get_by_role("button", name="حالت تیره", exact=True).click()
            phase = "invalid credentials"
            page.locator("#username").fill(os.environ["ORGPILOT_FIRST_ADMIN_USERNAME"])
            page.locator("#password").fill("invalid-" + secrets.token_hex(24))
            page.locator("#kc-login").click()
            expect(page.get_by_text("نام کاربری یا رمز عبور نادرست است.", exact=True).first).to_be_visible()
            capture(page, output, "login-error.png")
            phase = "required password change"
            page.locator("#username").fill(os.environ["ORGPILOT_FIRST_ADMIN_USERNAME"])
            page.locator("#password").fill(os.environ["ORGPILOT_FIRST_ADMIN_PASSWORD"])
            page.locator("#kc-login").click()
            expect(page.locator("#password-new")).to_be_visible()
            expect(page.locator("html")).to_have_attribute("dir", "rtl")
            capture(page, output, "change-password.png")
            # Stop before completing the required action: no OIDC code or callback is needed.
        except Exception:
            raise SystemExit("Visual review failed during: " + phase) from None
        finally:
            context.close()
            browser.close()


if __name__ == "__main__":
    main()
