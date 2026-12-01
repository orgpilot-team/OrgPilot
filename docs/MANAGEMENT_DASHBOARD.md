# DIDRAH Management Dashboard functional specification

## 1. Purpose and document authority

The Management Dashboard helps managers review business performance, compare authorized KPI results, and examine the evidence behind changes. It also presents authorized signals and follow-up information when the applicable capabilities are approved.

This is a living specification under active development. An approved decision applies within its stated scope. Open sections require project-lead review. MD-01 discovery is open.

| Owner | Responsibility |
|---|---|
| Project lead | Own product scope, functional decisions, and acceptance. |
| Frontend developer | Own the manager experience, page composition, presentation, and interactions. |
| Backend developer | Own authoritative data delivery, authorization, and integration feasibility. |
| Frontend and Backend developers | Jointly maintain the functional requirements and acceptance criteria that apply to both. |

Use the owning sources for architecture, access, KPI semantics, chart semantics, wire contracts, and shared UX. Use the delivery records for stage status. [Documentation governance](AGENTS.md#ownership-inventory) · [Web Application architecture](Analytics/docs/09-web-application-components.md#role-based-dashboard-ui) · [Implementation Contract](Analytics/docs/15-implementation-contract.md) · [Domain model](Analytics/docs/16-domain-model.md)

## 2. Management roles and organizational context

The three management levels are Senior Manager, Unit Manager, and Team Supervisor. The Arka scenario starts with ten managers and adds an eleventh when Marketplace becomes active. Use these counts only as dataset context. Load the authorized hierarchy and its applicable version so the same feature can show changes to managers, units, and teams. [Dataset manager roster](arka_dataset/org/managers.csv) · [Marketplace replay evidence](verification/durable-replay-design.md#provisional-command-grants)

## 3. Approved Dashboard architecture

**MD-D01 — Hybrid Role-Based Dashboard.** Use one feature at `src/WebApp/src/features/dashboard/` and one primary product route, `/dashboard`. Use three independently maintainable compositions. They are Senior Manager Dashboard, Unit Manager Dashboard, and Team Supervisor Dashboard. Each owns its information hierarchy, layout, and interactions. Reuse common components and infrastructure. [Doc 09 architectural amendment](Analytics/docs/09-web-application-components.md#role-based-dashboard-ui)

Proposed minimum source structure for later implementation approval.

```text
features/dashboard/
  DashboardPage.tsx
  senior/
    SeniorDashboard.tsx
  unit/
    UnitDashboard.tsx
  team/
    TeamDashboard.tsx
```

| Input | Responsibility |
|---|---|
| Identity | Identifies the authenticated manager. |
| Management level | Determines which KPI definitions are visible within the manager's authorized scope. |
| Managed Scope Type | Selects one of the three Dashboard compositions through a configured mapping. |
| Scope | Defines the authorized organization and data boundaries. |
| Capabilities | Determine which presentation features and interactions are available. |

The Backend enforces authorization. The Frontend uses roles and capabilities for presentation. [Security and trust](Analytics/docs/04-security-and-trust.md) · [Capability-based presentation](Analytics/docs/09-web-application-components.md#capability-based-presentation)

Use the same composition for managers at the same level. For example, Sales, Operations, and Support Unit Managers use `UnitDashboard` with their own authorized data. KPIs, targets, trends, entities, breakdowns, and signals can differ with that data and approved requirements. An additional entity can use the existing composition when existing components support its requirements. New presentation requirements can require new components.

Do not implement separate Dashboards for individual managers, units, or teams. Do not add a generic Dashboard Builder, a dynamic widget engine, arbitrary server-defined layouts, or drag-and-drop configuration.

### Component ownership

Follow DOC-G04. Reuse existing components first. Add a new component directly in its owning module. The paths below are relative to `src/WebApp/`.

| Location | Use |
|---|---|
| `src/shared/design-system/` | Reusable UI patterns. |
| `src/shared/visualization/` | Reusable visualizations. |
| `src/features/dashboard/components/` | Components shared only within the Dashboard, when needed. |
| Role-specific Dashboard directories | Role-specific compositions and components. |

Add directories and abstractions only for a current requirement. Validate components in the product feature. Lab use is optional under DOC-G04. [Component workflow](../.agents/skills/didrah-component-workflow/SKILL.md#product-component-development) · [Lab rules](Analytics/docs/18-ux-and-design-system.md#design-system-lab)

## 4. Frontend and Backend responsibility boundaries

| Owner | Initial functional expectations |
|---|---|
| Backend | Supply trusted manager identity, role, authorized scope, and applicable capabilities. Supply the authorized organization hierarchy, authoritative KPI values and approved targets, approved historical results and comparisons, authorized trends and supported breakdowns, and applicable availability, freshness, snapshot, and version information. Supply authorized evidence and lineage, applicable signal state, priority and escalation context, and decision and follow-up information when approved. |
| Frontend | Own role-specific composition, information hierarchy, layout, typed presentation models, temporary filters and view state, visualization, and interactions. Render authorized data and show loading, unavailable, empty, error, and forbidden states as applicable. Clear scope-sensitive state under the security policy. Support accessible Persian RTL in both approved themes. |

The Backend must enforce access restrictions for every production read and interaction. Send only data that the manager is authorized to receive. Preserve accepted semantic definitions, security rules, and data integrity. The Frontend must not calculate authoritative KPI values, detect business signals, infer business causes, or enforce production authorization independently. These are capability expectations. The first-release API contract remains open. [Security and browser scope rules](Analytics/docs/04-security-and-trust.md#browser-session-and-scope-isolation) · [Backend delivery](Analytics/docs/10-backend-api-components.md#report-and-dashboard-api) · [Design System](Analytics/docs/18-ux-and-design-system.md)

## 5. Information architecture

Managers can review authorized performance, trends, signals, and supporting detail within their role composition. The opening view, content order, and role-specific information hierarchy remain open under MD-D02.

## 6. KPI selection and presentation requirements

Present authorized KPI values, approved targets, trends, and comparisons when supplied. Preserve the supplied meaning, unit, precision, and missing-data state under the owning contracts. The KPI shortlist and placement for each role remain open. [KPI authority](Analytics/docs/15-implementation-contract.md#1-kpi-numbers-and-sql-parity) · [Chart rendering boundary](Analytics/docs/17-chart-presentation-contract.md#6-web-rendering-boundary)

Show newly registered and authorized KPIs in a dedicated section. Offer the visualizations compatible with each authorized result under the shared chart contract. [Management access decision](Analytics/adrs/0030-configure-organization-kpis-and-management-access.md)

## 7. Time ranges, snapshots, and comparisons

Use Backend-supplied results and version information for historical views and comparisons. Preserve the distinction between an original report and a restatement. MD-D03 leaves the calendar, time controls, defaults, comparison choices, and snapshot and version selection open. [Daily data plane](Analytics/docs/03-data-and-processing.md#daily-data-plane) · [Report and Dashboard API](Analytics/docs/10-backend-api-components.md#report-and-dashboard-api)

## 8. Drill-down and evidence

Let managers inspect supported breakdowns and evidence within their authorized scope. Show individual workload detail only when the Backend permits access. MD-D04 leaves the supported paths, depth, and evidence presentation open. [Scoped queries](Analytics/docs/04-security-and-trust.md#business-data-query-path) · [Evidence Service](Analytics/docs/10-backend-api-components.md#evidence-service)

## 9. Visualization requirements

Use the accepted chart semantics and shared Design System. Preserve supplied values and lineage. Provide accessible alternatives as required by the owning policy. MD-D05 leaves the chart selection, placement, and interactions for each role open. [Chart presentation contract](Analytics/docs/17-chart-presentation-contract.md) · [Visualization design](Analytics/docs/18-ux-and-design-system.md#information-and-visualization-design)

## 10. Conversational Assistant integration

The Assistant is a separate feature. MD-D06 leaves Dashboard entry points, context handoff, and the scope of any shared interaction open. Apply the existing feature and security boundaries to any approved integration. [Feature boundaries](Analytics/docs/09-web-application-components.md#accepted-target-architecture) · [Assistant architecture](Analytics/docs/09-web-application-components.md#conversational-assistant-ui)

## 11. Decisions, actions, and follow-up

Show Backend-supplied decision, action, and follow-up state when the project approves the Dashboard scope and the required capabilities exist. Any approved decision review must follow the existing human confirmation and authorization rules. MD-D07 leaves the Dashboard review and action scope open. [Decision and Follow-Up](Analytics/docs/10-backend-api-components.md#decision-and-follow-up) · [Decision effect and success metrics](Analytics/docs/15-implementation-contract.md#10-decision-effect-and-success-metrics)

## 12. Backend integration requirements and dependencies

| Backend stage | Documented status and Dashboard dependency |
|---|---|
| [Stage 2 — Intake, snapshots, and KPIs](BACKEND_DEVELOPMENT_STAGES.md#2-intake-snapshots-and-kpis) | Complete. Provides internal snapshots, KPI results, and parity evidence. |
| [Stage 3 — Workflows, signals, and report evidence](BACKEND_DEVELOPMENT_STAGES.md#3-workflows-signals-and-report-evidence) | Complete. Provides internal workflow facts, signal states, and canonical report and evidence candidates. The candidates remain unpublished. |
| [Stage 4 — Durable execution and replay](BACKEND_DEVELOPMENT_STAGES.md#4-durable-execution-and-replay) | In progress. Durable replay and evaluation identity are implemented. Scripted grants are provisional. Production sessions and access projection are Stage 5 dependencies. [Verification record](verification/durable-replay-design.md) |
| [Stage 5 — Identity, authorization, and scoped evidence](BACKEND_DEVELOPMENT_STAGES.md#5-identity-authorization-and-scoped-evidence) | In progress. Production integration needs trusted sessions, the approved Access Projection Matrix, authorized queries, and scoped evidence. Authentication, credential storage, and matrix entries remain open. [Architecture decision register](Analytics/docs/08-risks-and-open-issues.md#open-decisions) |
| [Stage 6 — Bounded Agent Runtime, decisions, publication, and submission](BACKEND_DEVELOPMENT_STAGES.md#6-bounded-agent-runtime-decisions-publication-and-submission) | Planned. Validated publication, authorized Assistant results, decision review, and follow-up are dependencies where approved Dashboard functions use them. MD-D06 and MD-D07 determine the Dashboard scope. |
| [Stage 7 — Backend presentation and product API contracts](BACKEND_DEVELOPMENT_STAGES.md#7-backend-presentation-and-product-api-contracts) | Planned. Production integration needs authorized Dashboard reads, applicable chart delivery, versioned Backend OpenAPI, and the consumer handoff. The accepted chart semantics apply. The exact product wire schema, artifact path, version and compatibility policy, chart allowlist, limits, numeric display, and validation policy remain open. [Report and Dashboard API](Analytics/docs/10-backend-api-components.md#report-and-dashboard-api) · [OpenAPI and chart policy](Analytics/docs/17-chart-presentation-contract.md#11-openapi-wire-contract-and-typescript-generation) |

After the applicable design approval, use isolated fixtures and typed presentation models for initial visual development. This work can proceed before the production API is available. Use the approved contracts and scoped Backend responses for production integration. Internal stored results establish upstream readiness only. [Frontend integration and trust](Analytics/docs/09-web-application-components.md#backend-integration-and-trust)

### Questions for joint review

- Which trusted session context supplies the role, scope, capabilities, and changes that require Frontend state cleanup? Record the outcome in the Stage 5 access and session contracts.
- Which authorized datasets, comparison bases, calendar rules, snapshot versions, freshness states, drill dimensions, and evidence references support the approved views? Record the agreed delivery scope under Stage 7 and refer access questions to Stage 5.
- Which Dashboard visuals use the shared chart contract? Review the chart policy and versioned OpenAPI handoff with the owners of Doc 17 and Stage 7.
- Which Assistant handoffs and decision or follow-up functions need validated publication, evidence, or authorized interactions? Review the approved scope with the Stage 5–7 owners after MD-D06 and MD-D07 review.

## 13. Acceptance criteria

Apply these checks to the approved scope when development reaches the applicable review gate.

- `/dashboard` uses the applicable role composition. Managers at the same level use that composition with their own authorized data. A supported new entity works without a source change.
- The approved views present the supplied KPI, trend, comparison, and evidence values accurately. Verify the applicable loading, unavailable, empty, error, and forbidden states.
- Review the approved interactions in Persian RTL and both themes. Verify keyboard operation, visible focus, and accessible alternatives where required. [Accessibility and desktop scope](Analytics/docs/18-ux-and-design-system.md#accessibility-and-desktop-scope)
- Before production acceptance, verify authorized reads and interactions, scope changes and cleanup, and denial of cross-scope access. Verify that missing or unsupported data uses the applicable approved state. [Browser scope isolation](Analytics/docs/04-security-and-trust.md#browser-session-and-scope-isolation) · [Stage 7 exit gate](BACKEND_DEVELOPMENT_STAGES.md#7-backend-presentation-and-product-api-contracts)
- Keep MD-01 open while any of MD-D02 through MD-D07 remain open.

## 14. Decision register

| Decision | Status |
|---|---|
| MD-D01 — Hybrid Role-Based Dashboard | Approved |
| MD-D02 — Opening View and Information Architecture | Open |
| MD-D03 — Time Range, Calendar, Snapshot and Version | Open |
| MD-D04 — Drill-down Depth | Open |
| MD-D05 — Visualization Strategy | Open |
| MD-D06 — Assistant Integration | Open |
| MD-D07 — Decision and Action Review | Open |

Resume discovery at MD-D02 after project-lead review of DOC-G05. Review the open decisions individually. [Frontend development stages](FRONTEND_DEVELOPMENT_STAGES.md#product-breakdown-within-stage-2)
