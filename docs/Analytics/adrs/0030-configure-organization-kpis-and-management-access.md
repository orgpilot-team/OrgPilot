# 30. Configure organization, KPIs, and management access

Date: 2026-12-01

## Status

Accepted

## Context

Managers need scoped operational configuration. The authorized Senior Manager also needs a controlled way to manage the organization and KPI definitions. Manual entry, Assistant, and evaluation Replay use the same configuration domain.

## Decision

### Organization and Dashboard

- Preserve a versioned, single-root, single-parent hierarchy with variable depth. Model managers, staff assignments, units, teams, and revisions as configuration data. Use optimistic concurrency and preserve accepted future revisions. Apply the domain invariants and KPI rollup rules in [Doc 16](../docs/16-domain-model.md#organization-revisions).
- Keep one Management Dashboard at `/dashboard` with Senior, Unit, and Team compositions. Use dedicated presentation for additional KPIs. The [accepted amendment](#amendment-2026-12-02) governs composition selection. [Web Application architecture](../docs/09-web-application-components.md#role-based-dashboard-ui) · [Senior Dashboard content](../../FRONTEND_DEVELOPMENT_STAGES.md#md-d023--role-based-dashboard-content)
- Use one shared renderer-neutral visualization setting per additional KPI. The authorized Senior Manager manages it in Management Center. [Shared visualization configuration](../docs/17-chart-presentation-contract.md#shared-visualization-configuration)

### Centralized Management and Scoped Operational Configuration

- The authorized Senior Manager receives the complete Management Center in MVP. Advanced authority includes KPI creation, changes to definitions, SQL, ownership and shared visualization settings, disabling, changes to Target, Warn, critical thresholds and escalation rules or parameters, and organizational configuration. All changes require Backend authorization and validation.
- Assistant must support Target and Warn changes for authorized Senior Managers, Unit Managers, and Team Supervisors within their effective scopes. Unit authority can include an authorized subordinate team, as required by IN06. Team Supervisor authority is limited to the authorized team. Each manager may set their own report priorities. Preserve existing authorized operational commands, including signal closure and referral.
- Unit Managers and Team Supervisors receive no advanced Management Center capabilities in MVP. Advanced delegation and revocation are post-MVP. The Backend applies [Access Policy](../docs/04-security-and-trust.md#access-policy) to resources and operations.

### Management Center and configuration lifecycle

- Management Center is an independent Web Application C4 Level 3 component with KPI Management and Organization Management. Reuse the Shell, session and capability mechanisms, Design System, Backend API, Configuration Service, Semantic Registry, and their authorization and validation controls. [Management Center UI](../docs/09-web-application-components.md#management-center-ui)
- Manual, Assistant, and scripted Replay entry paths share the applicable Configuration Service operations. Interactive registration requires explicit confirmation of the exact proposal by the same authorized manager, followed by final revalidation. A second approver is not required in MVP. Apply the activation rules in the [configuration lifecycle](../docs/05-runtime-flows.md#configuration-lifecycle).
- Deliver structured manual forms first. Consider advanced Agentic KPI Configuration and Agentic Organization Configuration in the final development stages. Their MVP boundary remains open. Preserve the [ADR-0014](0014-organization-configuration-service.md) restriction on Agent involvement in organization changes until an explicit future amendment. Future authorized Agent proposals can reuse Decision Card review. Configuration owns proposals and registration, and the Agent cannot register or activate changes. Business Decision effect-follow-up does not apply by default.
- Register product KPIs using validated native PostgreSQL SQL. Preserve SQLite/PostgreSQL parity, eligibility, and the reference reporting contract for evaluation. Remove the universal baseline catalog dependency from product registration and execution. [Data processing boundaries](../docs/03-data-and-processing.md#product-kpi-registration) · [SQL visibility](../docs/04-security-and-trust.md#sql-visibility)

### Replay and trust

- Use the existing noninteractive evaluation input and output contracts with the hidden dataset. Replay must share applicable Configuration Service operations without fixture-specific authority dependencies. Verify command application independently of Worker success. [Replay identity](../docs/04-security-and-trust.md#evaluation-replay-identity) · [Issue #20](https://github.com/orgpilot-team/OrgPilot/issues/20)
- Enforce the untrusted-content boundary in Product and Replay. Keep Replay for evaluation through Demo Day and plan its removal from the production product afterward. [Prompt injection protection](../docs/04-security-and-trust.md#prompt-injection-protection) · [Deployment profiles](../docs/06-deployment-and-operations.md#evaluation-profile-one-image-one-command)

## Consequences

Configuration Service records the submitting manager, confirmation and policy outcome, and the applicable policy version. A future policy may require a distinct approver and record that approver. The MVP requires neither an approval queue nor a policy editor.

The existing Backend and Worker boundaries remain. The configuration flow changes neither the evaluation contracts nor reference parity requirements. The current Role-based Dashboard mock and fixture-specific Replay grants remain implementation records. See [Doc 09](../docs/09-web-application-components.md#current-implementation) and [Doc 04](../docs/04-security-and-trust.md#evaluation-replay-identity).

## Amendment (2026-12-02)

The project lead approved this amendment to the original selection by Managed Scope Type. The Backend determines the Dashboard presentation classification of the authenticated manager's assigned scope. The session supplies that classification to the Frontend. Keep the organizational level, manager role, and presentation classification separate. [Organization revisions](../docs/16-domain-model.md#organization-revisions) · [Issue #30](https://github.com/orgpilot-team/OrgPilot/issues/30)

| Managed scope classification | Dashboard composition |
|---|---|
| Organization root | Senior / Organization |
| Configured intermediate scope | Unit |
| Configured terminal scope | Team |

A configured intermediate scope can own subordinate scopes. It retains the Unit composition when it has no active or visible children. A Department or Division configured as intermediate uses Unit. A newly registered terminal scope uses Team. Use the configured classification. Do not infer it solely from a manager ID, level name, hierarchy depth, current child count, or the number or identity of applicable KPIs.

The classification controls presentation only. The Backend separately enforces identity, assigned scope, capabilities, and permissions. Use the existing compositions when new managers, entities, or level types are configured. [Security boundary](../docs/04-security-and-trust.md#access-policy) · [Web Application architecture](../docs/09-web-application-components.md#role-based-dashboard-ui)

Issue #30 tracks the implementation. The domain representation, exact Session fields, compatibility strategy, and required Backend changes remain open for joint agreement. [Open decisions](../docs/08-risks-and-open-issues.md#open-decisions)

## First-install bootstrap amendment (2026-12-03)

**Accepted by the project lead.** This amendment resolves the initial organization and first Senior Manager authority decision. It does not certify implementation or close the remaining product session, calendar, hierarchy, or evidence-publication decisions.

- The verified, deployment-provisioned Account Administrator has a narrowly scoped, one-time first-install capability to establish the initial organization and its first Senior Manager. Only an authenticated and explicitly confirmed Backend request with antiforgery protection can exercise it. No anonymous setup route, new permanent administrative role, or Agent/Replay authority is introduced.
- Configuration Service owns the initial validated, versioned organization (one root with its assigned Senior Manager). Authorization Service owns the bootstrap eligibility check and the ordinary manager authorization. The account-administration path owns creation and verified issuer/subject binding of a separate Senior Manager account. Reuse the existing identity provider and provisioning client; the provider owns credentials. Do not silently bind the Account Administrator to a manager or grant that principal management/evidence access.
- The initial product organization is established independently of evaluation data, scripted Replay, analytical inputs, the KPI catalog and analytical snapshots. Establish the initial revision immediately, as the sole exception to the D+1 rule in [ADR-0014](0014-organization-configuration-service.md); no previously effective organization revision may exist. All subsequent organization changes retain the accepted confirmation, revalidation, concurrency, and D+1 activation rules.
- Enforce one durable bootstrap reservation per product installation; reject an installation with an existing organization or incompatible pre-existing state. Serialize competing attempts and allow safe resumption of the same confirmed operation, not a second organization or a different Senior Manager. Completion must not be reset by service restarts, missing projections, or analytical resets.
- Preserve the existing disabled-account, verified binding, and enable sequence. Make local organization, binding and bootstrap lifecycle changes transactionally consistent. Recover provider/database interruption without allowing an unlinked, unrelated or ambiguous existing provider account to acquire authority. Store no temporary passwords in the product database or audit trail. Audit the verified administrator, organization and manager references, confirmation, operation identity and outcome.
- The bootstrap capability ends when initial provisioning completes. Subsequent organization configuration belongs to the authorized Senior Manager; normal account administration remains separate. Current product organization and verified identity binding establish configuration authority even before analytical data exists. Analytical reads, report delivery and evidence authorization retain their independent applicable snapshot, scope, purpose and current-policy requirements. Never fabricate a snapshot or reuse evaluation identities to grant access. Before completion, incomplete bootstrap state must not confer management authority.
- Preserve the existing evaluation profile, deterministic replay and historical evidence semantics. The approved Dashboard classification amendment remains in force. The exact product Session fields and compatibility strategy (Issue #30), business calendar and publication lifecycle (Issue #28), and native PostgreSQL KPI delivery remain separate implementation and decision work.

[Security boundary](../docs/04-security-and-trust.md#first-install-bootstrap-authority) · [Runtime flow](../docs/05-runtime-flows.md#first-install-bootstrap) · [Product setup](../../PRODUCT_SETUP.md#5-create-the-initial-organization-and-senior-manager) · [Delivery plan](../../BACKEND_DEVELOPMENT_STAGES.md#first-install-bootstrap-delivery)

## Stage 7 MVP amendment (2026-12-08)

**Accepted by the project lead — D06.** The MVP presents only the three existing management levels (Senior Manager / organization, Unit Manager / unit, Team Supervisor / team) and the three approved Dashboard compositions. Seed the three default level definitions as configuration, not a hardcoded maximum depth. Do not expose creation of additional level types or a new level editor in the MVP Web Application. Additional level-type creation and its UI are deferred to a later approved product increment; ordinary authorized organization operations retain their existing scope.

The Backend hierarchy must be extensible: store configurable level/type identity separately from manager role, assigned scope, presentation classification and capabilities; support parent-child relationships and recursive authorized traversal without assuming a three-node-depth tree. Preserve root/intermediate/terminal classification and the existing three compositions from the 2026-12-02 amendment. Additional levels can reuse a composition; an intermediate scope remains intermediate with no active children. Adding a level does not grant authority or require a new Dashboard layout. The MVP restriction must not be implemented as a permanent schema depth constraint or an implicit grant.

Frontend continues to render the existing three levels and compositions, consumes the Backend's trusted classification and follows authorized hierarchy recursively. No new level-type management UI is part of Stage 7. Future expansion requires a separately authorized UI and appropriate access/configuration policy, not a redesign of the hierarchy contract.

Issue #30 remains the implementation tracker. Exact additive Session fields, migrations, validation and compatibility tests must be designed in Stage 7; the architectural direction and MVP scope are now accepted. See [Doc 04](../docs/04-security-and-trust.md#browser-session-and-scope-isolation) and [Doc 09](../docs/09-web-application-components.md#role-based-dashboard-ui).

## Stage 7 operational access clarification (2026-12-09)

**Accepted by the project lead.** This table makes the existing scoped operational and advanced configuration decision explicit. It is a product permission matrix, not a change to the provisional evaluation Replay grants or to evidence-read projections.

| Operation | Senior Manager | Unit Manager | Team Supervisor |
|---|---|---|---|
| Personal report priority | Own report only | Own report only | Own report only |
| Target and Warn | Organization and its existing descendants | Assigned unit and authorized subordinate teams | Assigned team only |
| KPI definition and SQL | Authorized | Denied | Denied |
| Critical threshold and escalation rules | Authorized | Denied | Denied |
| Organization structure | Authorized | Denied | Denied |

A Target/Warn grant must never authorize replacement of arbitrary definition metadata, SQL, ownership, critical thresholds or escalation. The Backend binds the change to the exact registered KPI and its authorized entity, checks the current base version and preserves the applicable Semantic Registry eligibility requirements. The submitting manager confirms the exact proposal; revalidate identity, scope, base and payload before registering and auditing the immutable candidate. Activate analytical changes at D+1 using the trusted business calendar, without rewriting historical reports. Do not infer authority from a browser or model, and keep the trusted evaluation profile separate. The advanced Management Center and first-install boundaries remain unchanged.
