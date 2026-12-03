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
