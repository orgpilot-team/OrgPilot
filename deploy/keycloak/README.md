# DIDRAH login theme

The native Keycloak login theme inherits `keycloak.v2` and does not replace authentication forms or FreeMarker templates. The WebApp starts its existing OIDC challenge automatically on HTTP 401; a tab-local guard prevents an unsuccessful callback from repeatedly triggering navigation. HTTP 403 and service errors retain their existing states.

## Deployment

From the repository root with the existing product-login configuration:

```sh
docker compose --profile product-login up -d --build identity-provider web-app
```

The identity image is built from the pinned Keycloak version. The build copies the licensed local Dastkhat font and generates CSS from the WebApp's existing semantic tokens, typography, spacing and Soft Glass variables. No runtime package download is introduced.

Fresh realms imported from `orgpilot-realm.json` select the `didrah` login theme and Persian. **Existing realms are not overwritten by startup import.** Using a suitably authorized Keycloak administrator, set Realm settings > Themes > Login theme to `didrah`, and Realm settings > Localization to enabled with Persian (`fa`) as default and supported locale. If the web client overrides the login theme, remove the override or select `didrah`. Preserve the existing realm, users, clients and identity database volume; do not delete or re-import it to activate a theme.

Dark is the default. The theme and WebApp both use the same light/dark preference key. They share the preference automatically when the gateway serves both under the same origin. On separate origins (the development ports), preferences are independent. No credentials, tokens or account data are stored by the theme.

## Review gate

Open the WebApp while signed out. It should immediately navigate to Keycloak and display a Persian RTL form. Review dark/light, keyboard focus, password visibility, invalid login, first sign-in password change, successful sign-in, logout, expired login and a failed OIDC callback. Verify an authenticated session enters the application without another login prompt. Verify a session-service outage or forbidden response does not initiate a login redirect. Existing realm activation and actual browser visual/functional review are required before acceptance. Untranslated messages for unconfigured or uncommon Keycloak flows may fall back to English; review additional messages when enabling those flows.
