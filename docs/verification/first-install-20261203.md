# First-install Backend verification — 2026-12-03

## Scope and result

The project lead approved delivery of the Backend first-install work package separately from the independent authenticated Web deployment and Web setup form. The verified source checkpoint is [`3e354932`](https://github.com/orgpilot-team/OrgPilot/commit/3e35493217099c47a401cc4dda5821bfad868442). The evaluation scope of Stage 5 retains its earlier evidence. This record supports PR review of the implemented Backend scope; it is not complete Production, full evaluation, or Web certification.

| Check | Result and evidence |
|---|---|
| Product integration | Passed: [run 47096281598 / integration](https://github.com/orgpilot-team/OrgPilot/actions/runs/47096281598/job/144218229116). Disposable Compose image builds, PostgreSQL migrations, readiness, identity and command regressions, provider recovery, configuration authority and restricted grants. |
| Authenticated first-install HTTP | Passed: [run 47096281598 / bootstrap-http](https://github.com/orgpilot-team/OrgPilot/actions/runs/47096281598/job/144218229594). Real Keycloak login and Backend cookie session on loopback; a separate fresh product installation. |
| Web API account contract | Passed: [run 47096281507](https://github.com/orgpilot-team/OrgPilot/actions/runs/47096281507). Existing account Session contract remains unchanged. |
| Local HTTPS gateway | Failed: [run 47096281598 / preview-gateway](https://github.com/orgpilot-team/OrgPilot/actions/runs/47096281598/job/144218229522). OIDC pushed authorization challenge and administrator redirect passed; browser check then returned a generic Error. Exact cause unconfirmed; Node/Playwright CA trust is a hypothesis only. |
| External protected preview | Failed: [run 47084696732](https://github.com/orgpilot-team/OrgPilot/actions/runs/47084696732). Authentication challenge not verified, so no public link was published. |

## Verified acceptance behavior

- One durable reservation wins concurrent reservation attempts; mismatched confirmation, issuer and binding are rejected. The initial candidate is deterministic and effective at the first valid product ordinal after completion; named evaluation Replay excludes it.
- Deliberately lost successful Keycloak creation and enable responses recover the exact account. One creation and one enable were observed. Incomplete installation has neither effective organization nor manager authority. Completed retries remain idempotent and a new operation is rejected.
- The deployment administrator is distinct from the manager. Real HTTP tests reject anonymous, missing-antiforgery, unconfirmed, conflicting and ordinary-manager bootstrap requests. The confirmed operation and exact retry return 204. Separate manager sign-in and configuration-access succeed without any analytical projection; evidence remains unavailable.
- The Configuration Service accepts a trusted Senior Manager organization revision in the targeted harness, preserves D+1 and rejects the old manager after the effective replacement. Unknown business ordinal fails closed once later revisions exist. Authorization cannot widen actor, kind or root.
- Aggregate database checks find exactly one completed installation, organization candidate, approval and binding, expected audited attempts and no fabricated projection. Runtime privilege checks restrict bootstrap, audit, configuration and identity tables; API audit is append-only. The payload contract does not persist the temporary password.

## Focused architecture and implementation review

The accepted [ADR-0030 amendment](../Analytics/adrs/0030-configure-organization-kpis-and-management-access.md#first-install-bootstrap-amendment-2026-12-03) is the governing decision. The reviewed implementation preserves the existing module boundaries: ProductLogin authenticates and validates antiforgery; FirstInstallAuthorization verifies the deployment marker; FirstInstallProvisioning coordinates the existing provider; FirstInstallStore owns the serialized local transaction and reuses Configuration validation; AccessPolicy resolves the manager assignment from approved product configuration separately from evidence. Replay remains separate, and the Web Session contract is unchanged. The database and provider are independently persistent; recovery does not require a distributed transaction. No new architecture decision or dependency is introduced by this record.

Focused static review and executable evidence support the delivered behavior. A comprehensive independent architecture/skill conformance certification has not been run; the PR is the review gate under [coding conventions](../CODING_CONVENTIONS.md#completion-criteria). No broader acceptance is asserted from the passing tests alone.

## Remaining limits and decisions

- The project lead deferred both preview failures for local diagnosis. Keep existing failure results and security checks; do not disable certificate validation, force success, or publish an unprotected tunnel.
- Complete authenticated Web deployment, production TLS, durable session keys, final read matrix/Session contract, product calendar and configurable hierarchy, native product KPI execution, broader scoped Assistant command policy and fixture-independent Replay remain open under their owning decisions. The new capability probe is only for the verified initial organization when no trusted calendar exists. Management Center command HTTP delivery and Web bootstrap UI remain separate.
- Existing installed Keycloak realms require explicit operator-managed profile updates. Cross-process restart at every interruption boundary, incompatible populated-install fixture, explicit analytical-reset regression and independent comprehensive audit-content inspection were not separately demonstrated by this run. The tested lost-response, persisted-state, duplicate-operation and no-projection checks must not be described as exhaustive recovery or Production certification.
- No pgAdmin ERD reconciliation is required for completion under the updated repository policy; migrations and actual database grants remain the verification source.

The next development stage can be prepared after review of this scoped delivery; any remaining acceptance gap stays recorded rather than being marked passed.

## Subsequent local HTTPS verification — 2026-12-08

The earlier local HTTPS failure was resolved at `47d505e`. [Final preview-gateway job](https://github.com/orgpilot-team/OrgPilot/actions/runs/48064156702/job/147469668172) passed the Node API TLS trust probe, real administrator login and redirect, authenticated Backend session, antiforgery rejection and unbound evidence denial. The temporary CA is supplied through `NODE_EXTRA_CA_CERTS`; certificate verification remains enabled. [Bootstrap HTTP](https://github.com/orgpilot-team/OrgPilot/actions/runs/48064156702/job/147469668806) and [Product integration](https://github.com/orgpilot-team/OrgPilot/actions/runs/48064156702/job/147469668800) also passed. This supersedes the earlier local failure as current status, not its historical evidence. External protected preview and full production deployment remain unverified.
