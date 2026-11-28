# Web Application components and frontend architecture

## Scope and authority

The DIDRAH Web Application is one Persian RTL desktop application. The current C4 model identifies three management interfaces. The application presents authorized data and sends manager requests to the Backend API. [Structurizr workspace](../workspace.dsl) · [ADR-0029](../adrs/0029-adopt-feature-based-web-application-and-progressive-presentation.md)

This document owns the frontend architecture. Use the owning documents for security, quality gates, chart and wire contracts, design policies, and stage progress. [Doc 04](04-security-and-trust.md) · [Doc 07](07-quality-attributes.md) · [Doc 17](17-chart-presentation-contract.md) · [Doc 18](18-ux-and-design-system.md) · [Frontend roadmap](../../FRONTEND_DEVELOPMENT_STAGES.md)

## Accepted target architecture

React 19 and TypeScript supply the application runtime and types. Vite supplies development and build tooling. Ant Design supplies the UI foundation. Motion supplies purposeful transitions, ECharts renders charts, and React Flow is an option for suitable workflow views. CSS and SVG support custom 2D presentation. The Design System supplies the product visual identity across these technologies. [WebApp dependencies](../../../src/WebApp/package.json) · [ADR-0029](../adrs/0029-adopt-feature-based-web-application-and-progressive-presentation.md)

Each feature owns its pages, view models, feature-specific presentation behavior, and temporary view state. Features must not call each other, import each other's internal code, or share business state. Shared code must serve more than one real consumer or implement an accepted boundary. Put business rules and domain state in their accepted Backend, Worker, or Agent Runtime boundaries. Frontend aggregates, repositories, domain events, and business-rule engines are prohibited. [Domain model](16-domain-model.md)

Add dependencies only for a concrete requirement. Avoid frameworks that duplicate accepted UI, styling, state, or query-cache responsibilities.

The Web Application is for the development and demonstration profile. The graded batch run does not use it. [Deployment profiles](06-deployment-and-operations.md)

## Current implementation

| Area | Available now |
|---|---|
| Application entry and providers | Vite entry, shared theme and Ant Design providers, and the app router. [Entry point](../../../src/WebApp/src/main.tsx) · [AppProviders](../../../src/WebApp/src/app/AppProviders.tsx) |
| Design System | Shared tokens, Dark and Light Mode, local Dastkhat typography, Ant Design styles, and reusable UI patterns. [Design policies and source links](18-ux-and-design-system.md) |
| Visualizations | Two reusable ECharts sales charts with Lab data and a React Flow specimen with a fixed workflow fixture. [Chart sources](../../../src/WebApp/src/shared/visualization/charts/) · [Workflow specimen](../../../src/WebApp/src/app/design-system-lab/WorkflowSpecimen.tsx) |
| Design System Lab | Development-only route at `/design-system`. It renders reusable components and supplies their specimens, mock data, and review controls. [Lab](../../../src/WebApp/src/app/design-system-lab/DesignSystemLab.tsx) |
| Product pages and integration | The Application Shell has four placeholder pages and uses mock presentation capabilities for navigation and route visibility. Authenticated Backend integration is pending. [Frontend source](../../../src/WebApp/src/) · [AS-06 approval and validation](../../FRONTEND_DEVELOPMENT_STAGES.md#as-06-approval-and-validation) |

## Application Shell and shared ownership

The Application Shell owns application composition, provider setup, routing, the shared layout, and primary navigation. It uses a mock presentation context during shell development. After production integration, it will present navigation from trusted Backend-supplied access context. Each feature owns its page header, page content, feature components, view models, and temporary presentation state. The Assistant owns conversation history, draft and attachment data, and the effects of conversation and composer actions. Reusable components receive typed inputs from their callers. The application layer supplies route state and capability decisions to navigation.

| Owner | Responsibility |
|---|---|
| Shared Design System | Tokens, theme adapters, generic UI, Ant Design variants, and shared interaction styling. [Shared Design System](../../../src/WebApp/src/shared/design-system/) · [Doc 18](18-ux-and-design-system.md) |
| Shared visualization | Reusable charts, chart mapping and lifecycle, theme adapters, and reusable workflow presentation primitives. [Shared visualization](../../../src/WebApp/src/shared/visualization/) |
| Shared integration and utilities | Generated API types, response validation, HTTP transport and request cancellation, session lifecycle, scope-aware cache support, optional redacted telemetry, and focused technical utilities. |
| Design System Lab | Specimen composition, mock data, reference examples, review scenarios, and development and benchmark controls. [Lab responsibilities](18-ux-and-design-system.md#design-system-lab) |

The Design System must not define business rules, authorization, KPI meaning, workflow ownership, or decision rules.

Keep mock data, transport, and feature business logic in their owning modules. Shared modules must not import the Lab or contain feature-specific authorization logic. The Design System and Lab are internal modules within the same Web Application deployment. [Frontend rules](../../../src/WebApp/AGENTS.md)

### Approved Application Shell routing

Use React Router in Data Mode with `createBrowserRouter` (AS-D01). Place the product routes under a shared nested Application Shell layout with an `Outlet`. Use `/` as the Home index route without a redirect (AS-D02).

| Product route | Feature owner | Application Shell stage scope |
|---|---|---|
| `/` | Home | Feature-owned placeholder only |
| `/assistant` | Conversational Assistant | Route entry and temporary application-owned state |
| `/dashboard` | Role-Based Dashboard | Route entry and temporary application-owned state |
| `/workflow-control` | Workflow Control Room | Route entry and temporary application-owned state |

Derive the active navigation item from the matched route. Preserve browser Back, Forward, Refresh, and direct navigation. Define an explicit Forbidden state for denied access to a known route and an explicit Not Found state for an unknown path (AS-D09). Provide application-level and route-level loading and error handling. Lazy-load feature entries where appropriate so inactive features do not load unnecessarily. Add feature-specific nested routes in their owning stages.

Keep the development-only `/design-system` Lab outside the product Shell and its access checks. Compose future Login and the Authentication Guard outside the Shell. Configure the deployment host to serve the SPA entry for browser history requests to client routes, including unknown product paths so the router can show Not Found. Preserve normal handling of asset and API requests.

### Mock presentation context

AS-06 implements the mock presentation context (AS-D10). The project lead approved AS-06 after manual review on 2026-11-28. `PresentationContext` supplies a typed, read-only list of capabilities from its caller. The app router uses one route table to filter navigation and guard known product routes. A missing capability hides the menu item. Direct access to that route shows Forbidden in the Shell and keeps the URL. An unknown path shows Not Found. [Context source](../../../src/WebApp/src/shared/session/PresentationContext.tsx) · [AS-06 approval and validation](../../FRONTEND_DEVELOPMENT_STAGES.md#as-06-approval-and-validation)

The app mock module defines Senior Manager, Unit Manager, and Team Manager. The Team Manager mock represents the Team Supervisor scenario. All three profiles have Home, Assistant, and Dashboard capabilities. Only Senior Manager has the Workflow Control capability. The Vite development server uses `VITE_DIDRAH_MOCK_PROFILE` to select a profile. The development default and the current production build both use the Senior Manager mock. [Mock source](../../../src/WebApp/src/app/presentation-mocks.ts)

Mock capabilities control only what the browser displays. The Backend API enforces access on each request. Backend integration must replace the mock capabilities with capabilities from the trusted Backend session. Authentication, credential storage, and the Access Projection Matrix remain deferred. [Security and trust](04-security-and-trust.md) · [Open decisions](08-risks-and-open-issues.md#open-decisions)

The router can load a matched route module before it checks the capability and shows Forbidden. Review of module loading for denied routes is deferred.

## Component map

| DSL identifier | Feature directory under `src` | Component | Primary users |
|---|---|---|---|
| `chatUi` | `features/assistant/` | [Conversational Assistant UI](#conversational-assistant-ui) | Senior Manager, Unit Manager, Team Supervisor |
| `dashboardUi` | `features/dashboard/` | [Role-Based Dashboard UI](#role-based-dashboard-ui) | Senior Manager, Unit Manager, Team Supervisor |
| `workflowUi` | `features/workflow-control/` | [Workflow Control Room UI](#workflow-control-room-ui) | Senior Manager |

The table lists the existing C4 components. Home is an approved frontend feature. Its separate C4 Level 3 component status remains open until the team defines its detailed responsibilities. The following product pages are planned.

### Home

Home will present a manager overview of decisions, actions, priorities, and outcomes. The Application Shell stage adds only its placeholder (AS-D13). Full Home development is separate product-page work after Application Shell completion. Its detailed scope and schedule need later approval. Home must use authorized data when available. It must not calculate authoritative business data or import other features' internal code. The Dashboard remains responsible for business performance, KPIs, trends, and authorized drill-downs.

<a id="conversational-assistant-ui"></a>

### Conversational Assistant UI

Display briefs, bounded answers, and associated authorized charts. Collect scoped questions and uploads. Submit explicit, confirmed manager actions for `CloseSignal`, `ReferSignal`, `SetManagerPriority`, `ChangeKpiTarget`, and `ChangeKpiThreshold`. Display persisted job and review states or an explicit error. Use server-issued identifiers and idempotency data for repeated commands. The Backend owns evidence access, job execution, validation, and publication. [Runtime flows](05-runtime-flows.md) · [Backend API](10-backend-api-components.md)

<a id="role-based-dashboard-ui"></a>

### Role-Based Dashboard UI

Request and present authorized KPIs, targets, trends, drill-downs, decisions, and open actions. Show direct workload details only where the Backend permits them. Own temporary filters and view state. Use repeatable reads via Report and Dashboard API. Show explicit unavailable or forbidden states and apply scope invalidation. [Security and trust](04-security-and-trust.md) · [Backend API](10-backend-api-components.md)

<a id="workflow-control-room-ui"></a>

### Workflow Control Room UI

Present Backend-supplied WF1–WF3 state, stage SLA, bottlenecks, escalations, and pending decisions for the Senior Manager. Use repeatable reads for authorized drill-downs. Show explicit unavailable or forbidden states and clear stale scoped data. Workflow reconstruction and calculations remain with the Backend and Worker. React Flow or custom 2D presentation can be used when suitable. The production renderer remains open. [Backend API](10-backend-api-components.md) · [Background Worker](11-background-worker-components.md) · [Open decisions](08-risks-and-open-issues.md#open-decisions)

## Backend integration and trust

The browser is untrusted. Each feature calls the Backend API over HTTPS/JSON. The Backend validates the session and authorizes each request. It owns role, resource, row, column, purpose, organization, and policy scope. The browser must not execute organizational decisions or submit unconfirmed manager actions. It must not accept executable HTML, chart options, callbacks, or formatter code from the Backend or model output. Hidden controls do not enforce access. The browser does not read PostgreSQL, protected archives, or input contracts directly. [Security and trust](04-security-and-trust.md)

Shared session infrastructure can manage the validated user context, login and logout presentation, expiration, and scope invalidation. Follow Doc 04 for cache isolation, stale requests, restricted storage, and safe content. Authentication product, protocol, and credential storage remain open. The Access Projection Matrix is required before production scoped integration. [Security and trust](04-security-and-trust.md) · [Open decisions](08-risks-and-open-issues.md#open-decisions)

Generate frontend wire types in one location from versioned Backend OpenAPI. Do not maintain a manual copy of Backend wire types. Keep contract types independent of renderers and UI libraries. Validate the response at runtime before it reaches scope-sensitive caches or renderers, under Doc 17. Production integration and security-sensitive actions wait for their approved contracts and decisions. Use isolated mock data for early layout and UX work. Mock data must never grant access or define a production wire contract. [Chart presentation contract](17-chart-presentation-contract.md)

Optional browser telemetry is redacted. When export is active, it uses OTLP/HTTP to the OpenTelemetry Collector. The application remains usable when telemetry is disabled or unavailable. [Security and trust](04-security-and-trust.md) · [Structurizr workspace](../workspace.dsl)

## Visualization architecture

The Backend supplies validated content and authorized, renderer-neutral `ChartSpec` values in the Presentation response. The browser maps supported specifications to ECharts options. Chart capability is required, and individual responses can contain zero charts. Doc 17 governs value preservation, missing values, ordering, units, targets, evidence identity, approved numeric presentation, safe text, and failure isolation. The browser must not compute KPI or chart data, infer business causes, or detect signals. [Chart presentation contract](17-chart-presentation-contract.md)

The reusable sales charts currently take typed component inputs. Production still needs the approved wire contract, generated types, runtime validation, and the authorized `ChartSpec` mapper. The chart host owns initialization, updates, resize, rendering failure isolation, and disposal. [Sales trend chart](../../../src/WebApp/src/shared/visualization/charts/SalesTrendChart.tsx) · [Branch sales chart](../../../src/WebApp/src/shared/visualization/charts/BranchSalesChart.tsx) · [ChartHost](../../../src/WebApp/src/shared/visualization/charts/ChartHost.tsx)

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
| `src/features/{home,assistant,dashboard,workflow-control}/` | Product feature boundaries. Add Home as a placeholder in the Application Shell stage. |
| `src/shared/design-system/` | Tokens, themes, shared styles, and UI patterns |
| `src/shared/visualization/{charts,workflow}/` | Chart and workflow presentation |
| `src/shared/api/` | Generated API client and types, HTTP transport, and response validation |
| `src/shared/session/`, `src/shared/observability/` | Session and scope lifecycle, and optional browser telemetry |
| `public/`, `e2e/` | Assets that need public URLs, and end-to-end tests when required |
