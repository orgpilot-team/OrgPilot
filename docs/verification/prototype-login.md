# Prototype login and account administration

The optional prototype login stack runs Keycloak with its own PostgreSQL database and credentials. OrgPilot uses OpenID Connect Authorization Code with PKCE and a two-hour, HttpOnly session cookie. The Backend holds the client secrets, validates the identity response, and checks the account binding for each evidence read. Keycloak manages passwords. The authenticated HTTP client obtains an antiforgery token for account creation and logout. [ASP.NET Core OpenID Connect](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-oidc-web-authentication?view=aspnetcore-10.0)

## Start the local prototype

1. Set the optional identity variables listed in [the environment example](../../.env.example). Give the first account administrator a distinct username, email address, and temporary password of at least 12 characters. Set independent secrets for the identity database, web client, and provisioning client.
2. Start the standalone identity stack using the command below. The realm import creates the first OrgPilot account administrator on the first start of the identity database. Change the temporary password at first sign-in. Existing realms retain their users on subsequent starts. [Keycloak realm import](https://www.keycloak.org/server/importExport)
3. Run the normal Backend and Worker migrations on the separate OrgPilot database. Apply the [scoped reader provisioning script](../../deploy/postgresql/scoped-evidence-reader.sql) there and produce a Worker projection. Account creation and evidence use the unique latest cutoff. If several projections share the latest cutoff, select an unambiguous evaluation database before using the HTTP prototype.
4. Start the Backend on `http://localhost:5080` with its existing API database and archive settings and the login settings below. If you change the Backend origin, set `ORGPILOT_API_ORIGIN` to the same origin when importing a fresh realm so that Keycloak registers the matching callbacks.
5. Begin sign-in at `GET /api/account/login`. After the provider authenticates the user and the user changes the temporary password, the redirect returns to `GET /api/account/session`. Use a separate cookie jar for each user. The Web Application account interface is outside this backend stage.

```powershell
docker compose --env-file .env -f deploy/compose.product-login.yaml up -d
```

| Backend environment setting | Local value or source |
|---|---|
| `ProductLogin__Enabled` | `true` |
| `ProductLogin__Issuer` | `http://localhost:8081/realms/orgpilot` using `ORGPILOT_IDENTITY_PORT` |
| `ProductLogin__ClientId` | `orgpilot-web` |
| `ProductLogin__ClientSecret` | Same secret as `ORGPILOT_OIDC_CLIENT_SECRET` |
| `ProductLogin__ProvisioningClientId` | `orgpilot-provision` |
| `ProductLogin__ProvisioningClientSecret` | Same secret as `ORGPILOT_OIDC_PROVISION_SECRET` |

The provisioning client and the first account administrator have different roles. The bootstrap administrator's verified role grants account administration only. Manager evidence always requires a persisted manager binding and the scoped policy. The API uses its ordinary DB role to insert the unique issuer and subject binding. It has no update, delete, or schema-owner privileges for the binding table.

PostgreSQL database `orgpilot_identity` holds Keycloak's account and credential tables in the `public` schema. The separate OrgPilot database holds the account-to-manager link in `identity_access.manager_bindings`.

The identity database has no published host port. To inspect account names and status in the local Docker Desktop stack, query it through the database service. On another Docker installation, use the context where you started the identity stack.

```powershell
docker --context desktop-linux compose --env-file .env -f deploy/compose.product-login.yaml exec identity-database psql -U orgpilot_identity -d orgpilot_identity -c "SELECT username, enabled FROM public.user_entity ORDER BY username;"
```

## Web Application in Compose

The default `web-app` service serves the Web Application on `http://localhost:5081` and forwards the account requests and OIDC callbacks on that origin. The default Compose Backend starts with product login disabled. The host-based prototype above continues to use its existing API origin and the standalone identity stack.

An authenticated Compose setup needs an issuer reachable by the Backend process and by the browser. The prototype issuer on the host's loopback is not reachable at that same address from the Backend container. Before enabling login behind the Web proxy, register the browser-facing Web origin for the identity provider's sign-in and sign-out callbacks and set `ProductLogin__FrontendOrigin` to that origin. For a fresh prototype realm, `ORGPILOT_API_ORIGIN` controls the registered callback origin. The Web host's local form-action policy allows the Keycloak origin configured by `ORGPILOT_IDENTITY_PORT`. [Deployment boundaries](../Analytics/docs/06-deployment-and-operations.md#network-and-security-boundaries)

## Exercise the HTTP contract

| Request | Result |
|---|---|
| `GET /api/account/session` | Returns the current manager binding, account administration capability, antiforgery token, page access state, page capabilities, and Dashboard context when available. |
| `GET /api/account/managers` | Lists managers for the account administrator. |
| `POST /api/account/managers` | An account administrator supplies `username`, `temporaryPassword`, and `managerId` as JSON with the `X-OrgPilot-Antiforgery` header. Success returns `204`. The new user must change the temporary password at sign-in. |
| `GET /api/account/evidence` | Applies the scoped policy to the signed-in manager using `resource`, `purpose`, `scopeId`, and optional `measure`. With `expectedSnapshotId`, returns `409` if the latest projection does not match the requested view's context. |
| `POST /api/account/logout` | Requires the antiforgery header, clears the Backend cookie, and redirects to the provider's logout flow. The session endpoint then returns `401`. |

The Backend first creates the identity-provider account disabled, saves its binding in OrgPilot, and then enables the account. A retry with the same linked manager can finish activation. A failure before the binding commits leaves the newly created account disabled. An operator can remove that unfinished account through the identity provider's management tooling and retry creation. The app refuses to attach an existing unlinked account or change an existing binding. [Keycloak Admin REST API](https://www.keycloak.org/docs-api/26.8.0/rest-api/index.html)

## Product page access

The top-level `capabilities` array is the sole source of page access capabilities. Authorized managers receive `home`, `dashboard`, and `assistant`. An authorized organization manager also receives `workflow-control` when the existing policy grants `MonitorWorkflows` for their scope. The Backend applies the relevant policy again on each operation. Account administration uses the separate `canManageAccounts` field. [Access Projection Matrix](../Analytics/docs/04-security-and-trust.md#access-projection-matrix)

The top-level `pageAccess` state is `authorized`, `forbidden`, or `unavailable`. An unbound account or a manager without an authorized assignment receives `forbidden`. A mapped manager receives `unavailable` when the Backend cannot select a unique latest projection, including before the first projection exists. Both states return an empty `capabilities` array and `dashboard: null`. A request without an authenticated session returns `401`.

## Dashboard session context

The Backend resolves the manager's role in the latest unique projection and applies the temporarily approved KPI read scope to the organization hierarchy. The `dashboard` object supplies the role, `managedScopeType`, assigned scope, visible scope IDs and their visible parents, and the snapshot, organization and policy versions. The temporary analytical mock checks the top-level `dashboard` capability and the authorized organization scope from this context. [Dashboard requirements](../MANAGEMENT_DASHBOARD.md#1-scope-access-and-retrieval)

A prototype client can use the returned snapshot ID as `expectedSnapshotId` on a read. A conflict means the client must refresh its session context before using a new projection. The Backend selects the latest projection and checks authorization for every read. The snapshot expectation is a consistency check. The production session contract, historical Dashboard reads, and the versioned Dashboard API remain open. [Browser scope rules](../Analytics/docs/04-security-and-trust.md#browser-session-and-scope-isolation) · [Stage 7 API scope](../BACKEND_DEVELOPMENT_STAGES.md#7-backend-presentation-and-product-api-contracts)

Production HTTPS, data-protection key persistence, account administration beyond the initial role, and integration of the product dashboard with live evidence require their respective deployment or product decisions. The localhost Compose stack is a development configuration. Google federation can be added through the identity provider in a later step.

## Verification on 2026-11-30

- The .NET solution build passed. Seven identity-mapping checks and four account-provisioning checks passed. The latter exercise the provider adapter with simulated responses for account preparation, activation, conflicts, and insecure provider settings.
- The end-to-end HTTP client run passed all 22 assertions against the actual Backend and Keycloak on isolated PostgreSQL databases. Fresh migrations, the expected Keycloak and OrgPilot schemas, and a single persisted manager binding were also verified. The run did not require the Web Application.
- The first administrator changed the temporary password, received an HttpOnly session, and created the warehouse manager account with a valid antiforgery token. An anonymous request and a request missing the token were rejected. Retrying the same association succeeded and changing the association returned a conflict. The administrator had no manager evidence.
- The new manager changed the temporary password and received only their team's evidence. Organization evidence and account administration were denied. Logout cleared both sessions, and the next login required credentials.
- The regular local development database was also migrated. The account binding table and limited evidence reader role were verified. The local Backend passed its database readiness check on port 5080, redirected to the actual Keycloak login form, and returned 401 for an anonymous session check. The dedicated local identity stack has the enabled bootstrap administrator and its separate provisioning service account.
- The Worker published one development evidence projection with 11 managers from a stored day-91 snapshot with 55 passing parity receipts. The development binding table was empty after setup. It receives its first row when an administrator creates a manager account through the API.

## Dashboard context verification

- All 12 identity checks passed. They verify the visible hierarchy for each management level and denial for missing assignments and unknown policies.
- The isolated HTTP run signed in through Keycloak and verified the supervisor context. After a new projection reassigned the supervisor, their existing session reported the new team. The old snapshot expectation returned `409`, the old team was refused, and the new team was readable. The unbound bootstrap administrator received account administration capability without a Dashboard context.

The implementation follows the repository's architecture, ASP.NET Core, EF Core, Microsoft.Extensions, and C# skills. The provider, Backend session, and manager policy have separate responsibilities. The Docker Compose configuration keeps the identity database private. The controller API, test-audit, model runtime, and artifact skills do not apply to this slice.
