# Web Application components and frontend architecture

## Scope and authority

The DIDRAH Web Application is one Persian RTL desktop application. Its management features share the Backend API and Design System. [Structurizr workspace](../workspace.dsl) · [ADR-0029](../adrs/0029-adopt-feature-based-web-application-and-progressive-presentation.md) · [ADR-0030](../adrs/0030-configure-organization-kpis-and-management-access.md)

This document owns the frontend architecture. Use the owning documents for security, quality gates, chart and wire contracts, design policies, and stage progress. [Doc 04](04-security-and-trust.md) · [Doc 07](07-quality-attributes.md) · [Doc 17](17-chart-presentation-contract.md) · [Doc 18](18-ux-and-design-system.md) · [Frontend roadmap](../../FRONTEND_DEVELOPMENT_STAGES.md)

## Accepted target architecture

React 19 and TypeScript supply the application runtime and types. Vite supplies development and build tooling. Ant Design supplies the UI foundation. Motion supplies purposeful transitions, ECharts renders charts, and React Flow is an option for suitable workflow views. CSS and SVG support custom 2D presentation. The Design System supplies the product visual identity across these technologies. [WebApp dependencies](../../../src/WebApp/package.json) · [ADR-0029](../adrs/0029-adopt-feature-based-web-application-and-progressive-presentation.md)

Each feature owns its pages, view models, feature-specific presentation behavior, and temporary view state. Features must not call each other, import each other's internal code, or share business state. Shared code must serve more than one real consumer or implement an accepted boundary. Put business rules and domain state in their accepted Backend, Worker, or Agent Runtime boundaries. Frontend aggregates, repositories, domain events, and business-rule engines are prohibited. [Domain model](16-domain-model.md)

Add dependencies only for a concrete requirement. Avoid frameworks that duplicate accepted UI, styling, state, or query-cache responsibilities.

The Web Application is for the development and demonstration profile. The graded batch run does not use it. [Deployment profiles](06-deployment-and-operations.md)

## Current implementation

The Vite entry mounts the router inside the shared application providers. Product routes use the Backend session in development and production. [App router](../../../src/WebApp/src/app/AppRouter.tsx) · [Application providers](../../../src/WebApp/src/app/AppProviders.tsx)

The Account Session parser accepts `organization`, `unit`, and `team` managed scope types and `seniorManager`, `unitManager`, and `teamSupervisor` roles. The Backend resolves them from approved assignments. The three Dashboard compositions use authenticated Backend readers in the product route; the development Analytical Mock API is an explicit opt-in development adapter. The current consumer still selects by `managedScopeType`; consumption of optional `presentationClassification` remains under Issue #30. [Session parser](../../../src/WebApp/src/shared/session/account-session.ts) · [Product Dashboard adapter](../../../src/WebApp/src/features/dashboard/analytics/dashboard-backend-api.ts) · [Backend policy](../../../src/BackendApi/Modules/IdentityAccess/Application/AccessPolicy.cs)

## Application Shell and shared ownership

The Application Shell owns application composition, provider setup, routing, the shared layout, and primary navigation. Each feature owns its page header (AS-D07). Features own their presentation state and the effects of user actions. Reusable components receive typed inputs from their callers. The application layer supplies route state and capability decisions to navigation. [Application Shell](../../../src/WebApp/src/app/shell/ApplicationShell.tsx) · [Shell design](18-ux-and-design-system.md#approved-application-shell-design)

The Shell also owns the global Assistant panel's `closed`, `docked`, `floating`, and `modal` presentation state, width, position, and in-memory route context. Keep the Assistant feature mounted as a sibling of the route outlet after first open so navigation and presentation changes preserve the active conversation, draft, attachments, and observed job state. The Assistant feature continues to own conversation behavior, Backend requests, and sensitive-state invalidation. Do not persist conversation state in browser storage. The `/assistant` route is a capability-guarded compatibility entry; it transfers only the supported conversation context into the Shell and redirects to a safe in-app return route or Home. Opening the panel or changing its mode must leave the current host path and query untouched. [Panel state](../../../src/WebApp/src/app/shell/assistant-panel-context.tsx) · [Assistant design](18-ux-and-design-system.md#conversational-assistant-design)

| Owner | Responsibility |
|---|---|
| Shared Design System | Tokens, theme adapters, generic UI, Ant Design variants, and shared interaction styling. [Shared Design System](../../../src/WebApp/src/shared/design-system/) · [Doc 18](18-ux-and-design-system.md) |
| Shared visualization | Reusable charts, chart mapping and lifecycle, theme adapters, and reusable workflow presentation primitives. [Shared visualization](../../../src/WebApp/src/shared/visualization/) |
| Shared integration and utilities | Generated API types, response validation, HTTP transport and request cancellation, session lifecycle, scope-aware cache support, optional redacted telemetry, and focused technical utilities. |
| Design System Lab | Specimen composition, mock data, reference examples, review scenarios, and development and benchmark controls. Render the canonical shared components that product features use. [Lab design rules](18-ux-and-design-system.md#design-system-lab) |

The Design System must not define business rules, authorization, KPI meaning, workflow ownership, or decision rules.

Keep fixtures, transport, and feature business logic in their owning modules. Keep one canonical implementation for each reusable component. Shared modules must not import the Lab or contain feature-specific authorization logic. The Design System and Lab are internal modules within the same Web Application deployment. [Frontend rules](../../../src/WebApp/AGENTS.md)

### Approved Application Shell routing

Use React Router in Data Mode with `createBrowserRouter` (AS-D01). Nest the product routes under the shared Application Shell. Keep the Shell mounted across product routes and render the active feature in its `Outlet`. Use `/` as the Home index route without a redirect (AS-D02). [App router](../../../src/WebApp/src/app/AppRouter.tsx)

| Product route | Feature owner |
|---|---|
| `/` | Home |
| `/assistant` | Conversational Assistant |
| `/dashboard` | Role-Based Dashboard |
| `/workflow-control` | Workflow Control Room |
| `/management` | Management Center and scoped operational configuration |
| `/setup` | First-install organization and first Senior Manager (one-time administrator capability) |
| `/accounts` | Account provisioning (separate administrator capability) |

Derive the active navigation item from the matched route. Support browser Back, Forward, Refresh, and direct navigation. Provide application-level and route-level loading and error handling. Show a loading state during initial route resolution and pending navigation. Keep the Shell and primary navigation available if a product route module fails to load. Use a Persian error view that works when the route module is unavailable. Give the user a keyboard-operable recovery action. Reload only when the user requests it.

Use a Persian Forbidden state inside the Shell for a known route with denied access. Keep the requested URL and show no current menu item. Show Not Found outside the Shell for an unknown path (AS-D09). Load feature entries on demand where appropriate. Each feature owns its nested routes.

Keep the development-only `/design-system` Lab outside the product Shell and its access checks. Exclude the Lab from production routing and bundles. The Backend owns login/challenge and the authenticated route guard consumes the session. Setup and account administration use their separate capability checks. Configure the deployment host to serve the SPA entry for browser history requests to client routes, including unknown paths. Preserve normal handling of asset and API requests.

### Capability-based presentation

Use one source of route capability requirements to filter primary navigation and guard known product routes (AS-D10). `PresentationContext` supplies a typed, read-only list from the product session's page capabilities. Dashboard context supplies the managed scope and snapshot. The development analytical mock checks the same session page capabilities and the authorized Dashboard scope. Keep the shared context independent of analytical fixtures. [Context source](../../../src/WebApp/src/shared/session/PresentationContext.tsx) · [Prototype session contract](../../verification/prototype-login.md#product-page-access)

Page capabilities control browser presentation. The Backend authorizes each data read and operation with the applicable policy. [Backend integration and trust](#backend-integration-and-trust)

## Component map

| DSL identifier | Feature directory under `src` | Component | Primary users |
|---|---|---|---|
| `chatUi` | `features/assistant/` | [Conversational Assistant UI](#conversational-assistant-ui) | Senior Manager, Unit Manager, Team Supervisor |
| `dashboardUi` | `features/dashboard/` | [Role-Based Dashboard UI](#role-based-dashboard-ui) | Senior Manager, Unit Manager, Team Supervisor |
| `workflowUi` | `features/workflow-control/` | [Workflow Control Room UI](#workflow-control-room-ui) | Senior Manager |
| `managementCenterUi` | `features/management/` | [Management Center UI](#management-center-ui) | Authorized Senior Manager (advanced management); separately scoped operational configuration for authorized managers |

The table lists the approved C4 Level 3 components. Home is an approved frontend feature. Its separate C4 Level 3 component status remains open until the team defines its detailed responsibilities.

### Home

Home is an independent feature (AS-D13). Home presents daily priorities, signals, pending actions, operational follow-ups, and decision status summaries from authorized data. Related features can link to these summaries. [Feature delivery scope](../../FRONTEND_DEVELOPMENT_STAGES.md#product-breakdown-within-stage-2)

The decision worklist shows Senior Managers authorized cross-unit and organization-wide decisions, their linked tasks, responsible assignees, due times, prerequisites, progress, overdue work, history, and effect results when available. Senior Managers, Unit Managers, and Team Supervisors can see their own authorized assignments. The Backend supplies the scope, state, and command permissions. [Decision and follow-up policy](../adrs/0010-require-human-decision-control.md#decision-authority-and-execution-follow-up)

Senior Managers open the five monitoring sections at `/`. Home links to the existing authenticated operational worklist at `/?view=worklist` for decision commands and task execution reporting. Unit Managers and Team Supervisors continue to open the operational worklist at `/` until their Home integration. [Home integration checkpoint](../../FRONTEND_DEVELOPMENT_STAGES.md#home-integration-checkpoint)

In the approved product experience, Home is read-only. Keep the five approved Senior Home sections, including the decision worklist and action tracking. Build the health map from the hierarchy in the authorized Home health response. Check its Snapshot and managed scope against the session. My Decisions (تصمیم‌های من) belongs to Home and shows the authorized decisions that the Backend identifies as authored by the signed-in manager. Home will provide links to open the applicable operation in Assistant.

Use `isAuthor` for My Decisions across review and execution states. Use authorized decision and task projections. Display withheld content as withheld and keep missing evidence separate from empty results. Keep the shown signal rows and total lifecycle counts separate when the feed is bounded. Share the opt-in decision list across Decisions, Actions, and Impact. Use `homeImpact` for measurement state and load the selected assessment and authorized history in the Impact drawer. Bind the analytical list and detail requests to the current session Snapshot. Use the exact assessment Snapshot for its observations and aggregates. Render a trend only with returned dated observations. When the Backend supplies only comparable aggregates, use the approved aggregate comparison. [Home monitoring contracts](10-backend-api-components.md#home-monitoring-reads)

<a id="conversational-assistant-ui"></a>

### Conversational Assistant UI

Display briefs, bounded answers, and associated authorized charts. Collect scoped questions and uploads. Handle decision proposals, review and confirmation, and detailed decision-effect evaluation. Apply [SQL visibility](04-security-and-trust.md#sql-visibility) to analytical answers. Submit explicit, confirmed manager actions for `CloseSignal`, `ReferSignal`, `SetManagerPriority`, `ChangeKpiTarget`, and `ChangeKpiThreshold`. Display persisted job and review states or an explicit error. Use server-issued identifiers and idempotency data for repeated commands. Target and Warn changes and personal report Priority changes are required Assistant operations. The Backend applies [configuration authority](../adrs/0030-configure-organization-kpis-and-management-access.md#centralized-management-and-scoped-operational-configuration) and owns evidence access, job execution, validation, and publication. [Runtime flows](05-runtime-flows.md) · [Backend API](10-backend-api-components.md)

Assistant owns decision creation, review, approval, rejection, revision, execution planning, and action execution reporting. Keep decision and action worklists in Home. Associate a report proposal with a published report only when the Backend supplies the exact publication identity. [Backend decision read contract](10-backend-api-components.md#decision-and-follow-up)

Load the Assistant as one feature in the existing Shell. The feature owns the new-conversation entry, transcript, analytical response composition, history selection, drafts, attachments, and decision review. The Morning Brief and main report selector are not part of the chat entry; report-version selection remains available only as a limited prerequisite for validated document analysis. Use native React state and typed presentation models. Keep static fixtures in the feature and separate from renderers. Use them only for local presentation previews. The integrated feature consumes the authenticated Backend contract and persisted content; mock data is not production evidence. Keep job, API, and session simulations out of the Assistant. [Assistant entry](../../../src/WebApp/src/features/assistant/AssistantPage.tsx) · [Backend integration and trust](#backend-integration-and-trust)

#### Shared presentation components

| Component | Responsibility |
|---|---|
| `Alert` | Render semantic feedback and optional expandable details. The caller supplies the message and details. [Alert source](../../../src/WebApp/src/shared/design-system/patterns/Alert.tsx) |
| `DecisionCard` | Render the supplied proposal, review state, detail disclosure, and review dialogs. Report manager actions through callbacks. [DecisionCard source](../../../src/WebApp/src/shared/design-system/patterns/DecisionCard.tsx) |
| `DecisionComposer` | Compose the active card with the message editor, manage their visual connection, and focus the editor for revision. The caller owns the active proposal, draft, decision reference, and review outcome. [DecisionComposer source](../../../src/WebApp/src/shared/design-system/patterns/DecisionComposer.tsx) |
| `LuminousChatComposer` | Render text editing, file and context attachment controls, and submission controls. The caller supplies draft data and controls editing and submission availability independently. [LuminousChatComposer source](../../../src/WebApp/src/shared/design-system/patterns/LuminousChatComposer.tsx) |

Keep the revision reference in the conversation draft as a separate context item, with the decision title and version when supplied. Keep files in the file attachment list. The Backend owns the decision identity and version used for production review, recorded outcomes, and delivery of revised proposals. [Review interaction](18-ux-and-design-system.md#evidence-and-decision-review) · [Decision authority](10-backend-api-components.md#decision-and-follow-up)

#### Assistant conversations

Use the capability-guarded `/assistant?conversation=<id>` compatibility entry to open a selected conversation by its opaque identifier. Create a conversation after the first submission is accepted. The Backend issues production conversation identifiers and authorizes each conversation read. Keep host route and query state independent from Assistant selection and panel presentation. Persisted question history is manager-owned; rename/delete policy remains separate.

Keep a separate draft in memory for each conversation and for the new conversation entry. Keep drafts out of `localStorage`. Conversation removal must preserve Decision Records, Evidence, and organizational audit history. [Browser scope rules](04-security-and-trust.md#browser-session-and-scope-isolation)

#### Assistant execution

Recover the authorized active execution state when the manager returns or reconnects, subject to the Backend status contract. Keep Backend jobs independent of navigation, polling, and browser state cleanup. Show cancellation only if an approved Backend contract supports it. [Runtime flows](05-runtime-flows.md) · [Open execution decisions](08-risks-and-open-issues.md#issue-v3-13)

#### Assistant role-based presentation

Use one Assistant feature for all three manager roles. Adapt the content, suggested questions, history, evidence, and actions to the supplied identity, scope, and capabilities. Reuse the Shell mock context for local presentation. Production authorization uses the trusted session and existing Backend checks. Apply the session invalidation rules to Assistant state and discard responses from the previous identity or scope. [Capability-based presentation](#capability-based-presentation) · [Browser scope rules](04-security-and-trust.md#browser-session-and-scope-isolation)

<a id="role-based-dashboard-ui"></a>

### Role-Based Dashboard UI

**MD-D01 — Approved architecture.** Use one Management Dashboard feature at `/dashboard`. Select the Senior, Unit, or Team composition from the trusted Backend classification under the [ADR-0030 amendment](../adrs/0030-configure-organization-kpis-and-management-access.md#amendment-2026-12-02). If the classification is unknown or invalid, show an unavailable state and withhold data for the scope. Use Backend capabilities for navigation under the [security boundary](04-security-and-trust.md#access-policy). Stage 7 delivered `managedLevelId` and `presentationClassification` as optional Session fields. The current Frontend selects the composition from `managedScopeType`. Frontend use of `presentationClassification` and verification with live sessions remain open under [Issue #30](https://github.com/orgpilot-team/OrgPilot/issues/30). The [MVP scope](../adrs/0030-configure-organization-kpis-and-management-access.md#stage-7-mvp-amendment-2026-12-08) limits the Web Application to the three default levels and compositions. The level-type editor is outside this scope. The Backend authorizes recursive hierarchy navigation. [Stage 7 handoff](../../verification/stage-7-frontend-handoff.md#final-acceptance--2026-12-09)

Each composition owns its layout, orchestration, interactions, and feature-specific presentation. Reuse Dashboard components in the Dashboard feature, general UI in the shared Design System, and reusable charts and workflow visuals in shared visualization. Use the fixed compositions and approved chart capabilities. Do not add per-manager or per-entity compositions, arbitrary server-defined or model-generated layouts, a generic Dashboard builder, or a dynamic widget engine. [Shared ownership](#application-shell-and-shared-ownership) · [Frontend decisions and status](../../FRONTEND_DEVELOPMENT_STAGES.md#management-dashboard-md-01)

`DashboardPage` is the route-level composition boundary. It selects one of three independent compositions from `dashboard.managedScopeType`. In `senior/`, `OrganizationDashboard` owns the organization root read, reference-date selection, and refresh state. `SeniorDashboard` owns the approved performance panels, trend analysis, and Explorer composition. The Senior response model and its specific validators stay in `senior/`. `UnitDashboard` and `TeamDashboard` own their views in `unit/` and `team/` and use the shared scoped read model. [Route entry](../../../src/WebApp/src/features/dashboard/DashboardPage.tsx) · [Senior controller](../../../src/WebApp/src/features/dashboard/senior/OrganizationDashboard.tsx) · [Unit composition](../../../src/WebApp/src/features/dashboard/unit/UnitDashboard.tsx) · [Team composition](../../../src/WebApp/src/features/dashboard/team/TeamDashboard.tsx)

`dashboard/analytics/` owns analytical infrastructure shared within the Dashboard. `dashboard-analytics-model.ts` defines scope, snapshot, KPI result, and trend types. `dashboard-api-validation.ts` validates shared scope, snapshot, KPI, and trend data. `dashboard-format.ts` formats amounts, dates, and missing KPI labels. `dashboard-mock-contract.ts` declares the development endpoint and organization scope. These modules serve the separate composition models. [Dashboard analytics](../../../src/WebApp/src/features/dashboard/analytics/)

`scoped-dashboard-api.ts` in `analytics/` owns the Unit and Team root reader and the subordinate aggregate reader. `scoped-dashboard-model.ts` defines the scoped read results. `scoped-dashboard-read.ts` owns Unit and Team root request state, including date selection, refresh, request cancellation, stale-response rejection, and clearing state on access loss. [Scoped API](../../../src/WebApp/src/features/dashboard/analytics/scoped-dashboard-api.ts) · [Scoped read model](../../../src/WebApp/src/features/dashboard/analytics/scoped-dashboard-model.ts) · [Root read state](../../../src/WebApp/src/features/dashboard/scoped-dashboard-read.ts)

The Organizational Explorer owns the open branch and subordinate request state for Senior and Unit. It reads authorized aggregates on demand at the root snapshot and rejects inconsistent responses. Opening a descendant preserves the manager's composition and access. The Explorer follows the supplied hierarchy recursively. The development middleware limits Senior exploration to authorized direct units. It limits Unit exploration to authorized descendant scopes that are active on the reference date. The integrated product reader supplies authorized subordinate aggregates at the exact root pin; expanded recursive hierarchy and optional classification consumption remain subject to Issue #30. [Organizational Explorer](../../../src/WebApp/src/features/dashboard/OrganizationalExplorer.tsx) · [Scope and retrieval requirements](../../MANAGEMENT_DASHBOARD.md#1-scope-access-and-retrieval) · [Explorer interaction](18-ux-and-design-system.md#information-and-visualization-design)

`TeamWorkload` renders individual open-task counts as a horizontal chart and an accessible table from the Team root response. The development middleware supplies member identifiers and open-task counts only to the authorized direct supervisor of the assigned team. It checks the manager, organization version, policy version, and selected snapshot against the fixture. The Explorer serves aggregates. The integrated Team root reads the authorized Backend workload projection. The ordinary aggregate explorer never acquires the individual workload grant. [Team workload component](../../../src/WebApp/src/features/dashboard/team/TeamWorkload.tsx) · [Workload access policy](04-security-and-trust.md#access-projection-matrix) · [Issue #34](https://github.com/orgpilot-team/OrgPilot/issues/34)

`DashboardPage` imports `dashboard.css` for the shared Dashboard surface and page layout. Header, Explorer, and trend styles stay with their Dashboard components. Senior, Unit, and Team retain their own composition styles. [Shared stylesheet](../../../src/WebApp/src/features/dashboard/dashboard.css) · [Component styles](../../../src/WebApp/src/features/dashboard/components/)

`fixtures/mock-dashboard-analytics.ts` implements the authenticated development Analytical Mock API. Vite loads the middleware and its fixtures only for opt-in local development. The Dashboard route supplies the mock readers under the same development gate. The production build excludes the fixture payloads and endpoint. The product route uses the Backend-owned analytical delivery adapter; it does not fall back to mock data for failed or missing product evidence. [Vite configuration](../../../src/WebApp/vite.config.ts) · [Mock middleware](../../../src/WebApp/src/features/dashboard/fixtures/mock-dashboard-analytics.ts) · [Development coverage](../../FRONTEND_DEVELOPMENT_STAGES.md#authenticated-dashboard-development)

Present authorized KPI performance, targets, trends, comparisons, breakdowns, organizational exploration, and contextual KPI status. Show direct workload details only where the Backend permits them. Preserve page ownership under [MD-D07](../../FRONTEND_DEVELOPMENT_STAGES.md#md-d07--decisions--actions). Own temporary filters and view state. Use repeatable reads via Report and Dashboard API. Show explicit unavailable or forbidden states and apply scope invalidation. [Security and trust](04-security-and-trust.md) · [Backend API](10-backend-api-components.md)

Use the authorized KPI results and metadata for each manager. A composition can serve different KPI definitions, counts, units, targets, thresholds, breakdowns, and evidence. Use the Backend's authoritative values and business status. Do not substitute values for missing data. Render supported additional KPIs from active Backend definitions without a source change for each new identifier or manager. Render them separately from the specialized KPI groups and use the [shared visualization setting](17-chart-presentation-contract.md#shared-visualization-configuration). Follow the approved [Senior section order and design gate](../../FRONTEND_DEVELOPMENT_STAGES.md#md-d023--role-based-dashboard-content).

<a id="workflow-control-room-ui"></a>

### Workflow Control Room UI

Present evaluated aggregate workflow and stage data from the Report and Dashboard API. The MVP displays aggregate results and analytical breakdowns only. Record-level drill-down, its entry points, and its separate Backend projection and authorization are Post-MVP. Pin results and breakdowns to the same snapshot, effective configuration, and metric population. The Backend authorizes each read. The Backend and Worker own business evaluation. Follow the browser scope rules for denied access and scope changes. Core monitoring uses deterministic workflow and signal observations independently of Agent Runtime and report publication. [Backend API](10-backend-api-components.md#report-and-dashboard-api) · [Worker ownership](11-background-worker-components.md#workflow-engine) · [Browser scope rules](04-security-and-trust.md#browser-session-and-scope-isolation) · [Issue #46](https://github.com/orgpilot-team/OrgPilot/issues/46) · [Post-MVP supporting records](../../WORKFLOW_CONTROL_ROOM.md#post-mvp-supporting-records)

Use the existing Assistant feature for the optional handoff. The destination reauthorizes the transferred workflow, stage, and temporal context before using it. The manager submits the request explicitly. Keep optional handoff subject to its approved context contract. The aggregate product renderer is the accepted existing composition; record-level inspection and further renderer changes remain separate. [Functional requirements and dependencies](../../WORKFLOW_CONTROL_ROOM.md) · [Workflow interaction](18-ux-and-design-system.md#workflow-control-room-interaction)

<a id="management-center-ui"></a>

### Management Center UI

Management Center is an independent MVP feature. Advanced organization and KPI administration is restricted to the authorized Senior Manager. The same feature hosts separately authorized scoped personal priority and Target/Warn forms; it does not grant advanced management authority to other managers. Reuse the Shell, session and capability mechanisms, Design System, and Backend API. Send structured manual requests through the Backend. Show the exact proposal, applicable validation and preview, manager confirmation, effective date, and configuration status. Follow the [shared configuration lifecycle](05-runtime-flows.md#configuration-lifecycle).

- **KPI Management** uses structured forms to create, edit, or disable KPIs. It supports definitions, direct native PostgreSQL SQL entry, ownership and applicable scope, Target, Warn, critical thresholds, escalation rules, and compatible shared visualization settings. Formula Builders, Visual SQL Builders, generic expression engines, and executable visualization configuration are outside this feature.
- **Organization Management** shows and changes the versioned hierarchy through authorized structured operations. The current implementation uses structured manual forms and explicit candidate confirmation. Further visual refinements or alternative renderers require the applicable review; a drag-and-drop editor is not required. [ADR-0030](../adrs/0030-configure-organization-kpis-and-management-access.md) · [Frontend delivery](../../FRONTEND_DEVELOPMENT_STAGES.md#management-center-and-dynamic-dashboard)

## Backend integration and trust

The browser is untrusted. Each feature calls the Backend API over HTTPS/JSON. The Backend validates the session and authorizes each request. It owns role, resource, row, column, purpose, organization, and policy scope. The browser must not execute organizational decisions or submit unconfirmed manager actions. It must not accept executable HTML, chart options, callbacks, or formatter code from the Backend or model output. Hidden controls do not enforce access. The browser does not read PostgreSQL, protected archives, or input contracts directly. [Security and trust](04-security-and-trust.md)

Shared session infrastructure can manage the validated user context, login and logout presentation, expiration, and scope invalidation. Follow Doc 04 for cache isolation, stale requests, restricted storage, and safe content. The product routes use the Backend Account Session endpoint. The authenticated product analytical integration uses the Backend Account Session; final production session deployment remains open. [Security and trust](04-security-and-trust.md) · [Prototype login](../../verification/prototype-login.md)

Generate frontend wire types in one location from versioned Backend OpenAPI. Do not maintain a manual copy of Backend wire types. Keep contract types independent of renderers and UI libraries. Validate the response at runtime before it reaches scope-sensitive caches or renderers, under Doc 17. Product integration uses the approved versioned wire contract and authorization decisions; additional security-sensitive actions must wait for their own approved contracts. Use isolated mock data for early layout and UX work. Mock data must never grant access or define a production wire contract. [Chart presentation contract](17-chart-presentation-contract.md)

Optional browser telemetry is redacted. When export is active, it uses OTLP/HTTP to the OpenTelemetry Collector. The application remains usable when telemetry is disabled or unavailable. [Security and trust](04-security-and-trust.md) · [Structurizr workspace](../workspace.dsl)

## Visualization architecture

The Backend supplies validated content and authorized, renderer-neutral `ChartSpec` values in the Presentation response. The browser maps supported specifications to ECharts options. Chart capability is required, and individual responses can contain zero charts. Doc 17 governs value preservation, missing values, ordering, units, targets, evidence identity, approved numeric presentation, safe text, and failure isolation. The browser must not compute KPI or chart data, infer business causes, or detect signals. [Chart presentation contract](17-chart-presentation-contract.md)

The reusable sales charts take typed component inputs. Shared `ProductCharts` maps validated `ChartSpec` values for Assistant and additional KPI Dashboard charts, using the existing ChartHost and accessible evidence disclosure; no feature-specific chart engine is introduced. The chart host owns initialization, updates, resize, rendering failure isolation, and disposal. [Sales trend chart](../../../src/WebApp/src/shared/visualization/charts/SalesTrendChart.tsx) · [Branch sales chart](../../../src/WebApp/src/shared/visualization/charts/BranchSalesChart.tsx) · [ChartHost](../../../src/WebApp/src/shared/visualization/charts/ChartHost.tsx)

Workflow visuals and custom infographics present authorized facts. Layout and interaction can help the user interpret those facts. The visualization cannot change workflow ownership, escalation, evidence, or SLA meaning. [Visualization design policies](18-ux-and-design-system.md#information-and-visualization-design)

## Presentation modes

### Classic Mode

Classic Mode is the default, mandatory, and complete 2D product experience. It uses local build assets and has no Three.js or 3D asset dependency. [Motion and chart redraw policy](18-ux-and-design-system.md#luminous-chart-motion)

### Modern Mode

Modern Mode is deferred until Classic is functionally complete. It can add selected 3D views with lazy-loaded code and assets from the same Web deployment. Use the same features, Design System, API contracts, authorized state, and business behavior. Use 2D presentation where suitable and fall back to the complete Classic experience when 3D is unavailable or fails. Modern adds no deployment, service, route family, or authorization boundary. The renderer, browser and hardware profiles, asset choices, and activation policy remain deferred. [ADR-0029](../adrs/0029-adopt-feature-based-web-application-and-progressive-presentation.md)

## Target directory structure

Paths are relative to `src/WebApp`. Add code and subdirectories when their owners need them. Do not add generic `utils`, `hooks`, `types`, or `state` directories without a concrete owner and use. Keep tests near the code they verify, with end-to-end tests in `e2e/`. Use the repository conventions for naming. [Coding conventions](../../CODING_CONVENTIONS.md)

| Path | Owner or purpose |
|---|---|
| `src/main.tsx`, `src/app/` | Entry point, Application Shell, routes, providers, and configuration |
| `src/app/design-system-lab/` | Development-only Lab |
| `src/features/{home,assistant,dashboard,workflow-control,management,setup}/` | Product feature boundaries; setup also owns account provisioning |
| `src/features/dashboard/DashboardPage.tsx`, `src/features/dashboard/dashboard.css` | Dashboard route selection and shared page styles |
| `src/features/dashboard/{senior,unit,team}/` | Independent compositions, composition-specific state and styles, and Team Workload |
| `src/features/dashboard/analytics/`, `src/features/dashboard/scoped-dashboard-read.ts` | Shared Dashboard analytical models, scoped readers, validation, formatting, and Unit and Team root read state |
| `src/features/dashboard/components/`, `src/features/dashboard/OrganizationalExplorer.tsx` | Shared Dashboard components, component styles, and subordinate aggregate presentation |
| `src/features/dashboard/fixtures/` | Development-only analytical middleware, fixture readers, and data |
| `src/shared/design-system/` | Tokens, themes, shared styles, and UI patterns |
| `src/shared/visualization/{charts,workflow}/` | Chart and workflow presentation |
| `src/shared/api/` | Generated API client and types, HTTP transport, and response validation |
| `src/shared/session/`, `src/shared/observability/` | Session and scope lifecycle, and optional browser telemetry |
| `public/`, `e2e/` | Assets that need public URLs, and end-to-end tests when required |
