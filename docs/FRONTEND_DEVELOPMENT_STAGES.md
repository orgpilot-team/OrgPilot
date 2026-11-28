# Frontend development stages

This roadmap records implementation progress, approval, and the next frontend gates. Use the Web Application architecture, chart contract, Design System policies, and decision register for accepted rules and unresolved decisions. Backend delivery has a separate plan. [Doc 09](Analytics/docs/09-web-application-components.md) · [Doc 17](Analytics/docs/17-chart-presentation-contract.md) · [Doc 18](Analytics/docs/18-ux-and-design-system.md) · [Doc 08](Analytics/docs/08-risks-and-open-issues.md#open-decisions) · [Backend development stages](DEVELOPMENT_STAGES.md)

## Current implementation

The Vite entry, application providers, shared Design System, and reusable visualizations are in place. The development-only Design System Lab at `/design-system` uses mock data. The application shows a placeholder outside the Lab. The product Application Shell, Home, Assistant, Dashboard, Workflow Control Room, and authenticated Backend integration are pending. [Frontend setup](../README.md#frontend-development-setup) · [Implementation status](Analytics/docs/09-web-application-components.md#current-implementation)

## Design System checkpoints

| Checkpoint | Commit | Status and evidence |
|---|---|---|
| Frontend foundation | `21e80382` | React and Vite scaffold and accepted frontend architecture. |
| Design System baseline | `0bcb1adb`, integrated in `e469db15` | The user approved the migrated Lab after manual visual and behavior review. The approved baseline includes shared tokens, both themes, Dastkhat, and the two luminous Classic sales chart variants. `e469db15` also includes the welcome profile and conversation history patterns. |
| Phase 2.2, reference components and primary navigation | `445a16b1` | The user approved the independent chat composer and its input controls, and the primary navigation appearance with its blue-to-violet selected row, after the Phase 2.1 audit. |
| Phase 2.3, Soft Glass controls | `6d47722b` | The user approved the covered buttons, fields, and Select dropdown in both themes on 2026-11-27. |
| Phase 2.4, selection and overlays | `9aefaea2` | Implementation complete. Provisional visual approval. |
| Phase 2.5, data display and feedback | `c790f4e1` | Implementation complete. Provisional visual approval. |
| Phase 2.6, typography | `b451f4ab` | Implementation complete. Provisional visual approval. |
| Phase 2.7, Light Mode | `fe2d5810` | Implementation complete. Provisional visual approval. |
| Phase 2.8, Lab navigation | `a9da2d74` | Implementation complete. Provisional visual approval. |
| Phase 2.4 through 2.8 consolidation | `d417b43d` | Type checking, production build, and Git diff whitespace checks were recorded as passing. Targeted desktop browser checks covered keyboard navigation, overlay focus return, table states, KPI precision, on-demand loading, saved theme selection, and a 1024 px viewport. |

The user explicitly approved local browser storage for the selected Dark or Light theme. The provisional visual approvals apply to the current Phase 2.4 through 2.8 implementation. Final Design System validation is pending. [Browser theme policy](Analytics/docs/18-ux-and-design-system.md#browser-theme-preference)

The earlier migration record covers both themes, a full Lab review at 1366 × 768 at 100% zoom, and five additional layout smoke checks. It records 28.85 trend and 28.58 branch redraws per second during entrance replay at the primary viewport, and no continuous redraws at idle. It also records the user's acceptance of small pixel differences in an earlier comparison at 1440 × 960. These historical results apply to that Lab checkpoint and its sample data. For the original scope and measurements, see Doc 18 in `d417b43d`, lines 243–260.

## Known issues and pending decisions

- **Workflow resizing.** The Lab specimen has a known resize issue. Evaluate it during Workflow technology review. The specimen uses React Flow. Production renderer selection is open.
- **Chart and dashboard performance.** The historical R5.4 Lab benchmark recorded approximately 500 application callbacks per second during motion and zero at idle. The callback count measures scheduling work separately from chart redraws. The page-wide listener count grew from 1,396 to 4,302 over ten mount and disposal cycles. The benchmark recorded release of all 70 tracked chart and Canvas references. Listener ownership and the cause of variable CPU and GPU readings remain open. Recheck applicable items with the full dashboard and representative data when the measurement profile is approved. The original observations are in Doc 18 in `d417b43d`, lines 283–291.
- **Production contracts.** Authentication, credential storage, the Access Projection Matrix, the Presentation OpenAPI schema and compatibility policy, validation failure isolation, and the initial chart policy remain open. Production chart mapping and API validation are pending. [Decision register](Analytics/docs/08-risks-and-open-issues.md#open-decisions) · [Chart contract](Analytics/docs/17-chart-presentation-contract.md)
- **DatePicker calendar contract.** Open. Confirm the product calendar, date input and display rules, and how selected dates map to the applicable Backend contract. The Lab specimen uses Ant Design DatePicker with Persian locale labels. [DatePicker specimen](../src/WebApp/src/app/design-system-lab/AntSpecimens.tsx)
- **Product design and quality.** Detailed designs for new component families, general motion presets, the desktop viewport matrix, and product-wide performance budgets remain open. Modern Mode and formal WCAG conformance are deferred. The earlier 30 FPS target for active 3D rendering is a proposal. Practical accessibility is required. [Design policies](Analytics/docs/18-ux-and-design-system.md) · [Quality attributes](Analytics/docs/07-quality-attributes.md)

## Delivery sequence and exit gates

PR #11 delivered the frontend foundation. GitHub records its merge to `main` at `450a70fcac17ed08cee2326ebb627af48f63faa2`. Stage 2 starts with the Application Shell. The implementation plan below is for review. The later product-page breakdown under Stage 2 and the detailed scope of subsequent stages are proposed. Start each stage after the applicable approval. [Frontend Foundation PR #11](https://github.com/orgpilot-team/OrgPilot/pull/11)

| Stage | Scope | Exit gate |
|---|---|---|
| 1. Frontend foundation pull request | Submit the approved Design System foundation and consolidated frontend documentation for review. | Review the diff against current main, record the validation status, and open the pull request. |
| 2. Application Shell and product pages | Build the Classic Mode Shell and Home placeholder first. Follow the product breakdown below for full Home development and the other product pages. Use isolated mock data where needed. Leave the final Workflow renderer and redesign for Stage 3. | Review navigation, feature ownership, and applicable loading, empty, forbidden, error, and unavailable states. |
| 3. Workflow technology evaluation and redesign | After frontend feature development, evaluate React Flow and a custom 2D option against the accepted Workflow scope, desktop resize, keyboard access, accessible alternatives, and rendering cost. Use mock data until the Backend contract is available. | The user approves the technology direction before redesign. Review the updated Workflow Control Room and Lab specimen, including the known resize issue. |
| 4. Final frontend validation | Review the Design System, Application Shell, and product pages, including the redesigned Workflow experience, in both themes. Check Persian RTL, keyboard access, focus, desktop resizing, component states, and applicable renderer behavior. | Record the targeted technical evidence and obtain final user visual approval. [Acceptance checklist](../.agents/skills/didrah-component-workflow/references/component-checklist.md) |
| 5. Backend integration | Connect the approved session and scoped API paths as Backend capabilities become available. Generate applicable wire types, validate responses, and map authorized charts. | Verify contract compatibility, authorized states and actions, scope invalidation, and safe failure for each integrated path. |
| 6. Integration testing and optimization | Exercise complete Classic flows with representative data. Check scope transitions, chart failure isolation, keyboard access, desktop resizing, and renderer performance. | Pass the applicable quality gates. Record product-wide measurements against the approved profile and budgets when they are available. [Quality gates](Analytics/docs/07-quality-attributes.md) |

### Application Shell and Routing

AS-01 is complete. AS-02 records the approved decisions and the proposed file and implementation plan. Review every subphase and obtain explicit approval before starting the next one. The Shell work ends at AS-08. It includes the Home placeholder and the approved top-level route entries. Assistant, Dashboard, and Workflow Control Room content, feature-specific child routes, and Conversation History redesign belong to later work. [Approved routing](Analytics/docs/09-web-application-components.md#approved-application-shell-routing) · [Approved Shell design](Analytics/docs/18-ux-and-design-system.md#approved-application-shell-design)

#### File ownership and change plan

Source paths below are relative to `src/WebApp/src/` unless stated otherwise. Keep the feature-based structure and use only the files that the approved work requires (AS-D12). Colocate CSS and component types with their owners. Add no speculative services, factories, repositories, generic utilities, hooks, interfaces, adapters, or state-management layers.

| Path | Change | Owner and reason |
|---|---|---|
| `shared/design-system/patterns/PrimaryNavigationMenu.tsx`, `shared/design-system/patterns/primary-navigation-menu.css` | Modified in AS-03 | Adopted the menu based on the Conversation History source. Keep the menu's typed inputs, states, and styling in the shared pattern. Keep route and capability decisions in the app. |
| `shared/design-system/patterns/NavigationHistorySidebar.tsx`, `shared/design-system/patterns/navigation-history-sidebar.css` | Modified in AS-03 | Mirrored the selected-row decoration to the right edge. |
| `app/design-system-lab/PrimaryNavigationSpecimen.tsx`, `app/design-system-lab/primary-navigation-specimen.css` | Modified in AS-03 | Show the shared menu in expanded and collapsed modes with a shared current item. Keep the Conversation History reference and fixture data in the Lab. |
| `main.tsx` | Modify | Keep Vite startup and the existing `app/AppProviders.tsx` composition. Replace the product placeholder at the entry with the router. Reuse the existing providers and theme storage. |
| `src/WebApp/package.json`, `src/WebApp/package-lock.json` (repository-relative) | Modify | Add the approved React Router dependency in AS-04. Record the resolved version in the lockfile. |
| `app/AppRouter.tsx` | Proposed new | Own the route tree, router integration, and route state mapping. The Vite entry owns browser startup. |
| `app/pages/RouteStates.tsx` | Proposed new | Keep application and route fallback views together, including Forbidden, Not Found, loading, and error. Reuse shared `PanelState` where it fits. Product features and shared UI do not own these route outcomes. |
| `app/shell/ApplicationShell.tsx`, `app/shell/application-shell.css` | Proposed new | Own the product layout, `Outlet`, sidebar state, and theme-control placement. The router owns matching. The shared menu owns its own appearance. |
| `features/home/HomePage.tsx` | Proposed new | Own the Home placeholder. A route-state file cannot establish the Home feature boundary. |
| `shared/session/PresentationContext.tsx` | Proposed new | Supply typed presentation capabilities to the Shell and route views. The session directory has no context implementation. Keep fixture data and Backend wire types outside this module. |
| `app/presentation-mocks.ts` | Proposed new | Isolate development scenario identities and capability fixtures from the shared context, the Lab, and production contracts. |

Use the existing deployment configuration for SPA history fallback if the host supports it. If a repository configuration change is necessary, identify the host and explain the required file at AS-04 review. The host setting is pending verification. [Deployment requirement](Analytics/docs/09-web-application-components.md#approved-application-shell-routing)

#### Subphase plan and review gates

| Subphase | Scope and file changes | Dependency | Acceptance and stopping point |
|---|---|---|---|
| AS-01 — Architecture & Decision Finalization | Complete. The project lead approved AS-D01 through AS-D14 and the product and UX decisions. AS-02 records them in the owning files. | Approved project scope. | Decisions approved. Proceed to AS-02 after review. |
| AS-02 — Documentation & Implementation Plan | Update Docs 09 and 18 and this roadmap. No new files. | AS-01 approval and PR #11 merged. | Review the decision record, proposed files, and boundaries. Stop for explicit approval of AS-03. |
| AS-03 — Primary Navigation Redesign | Adopted the Conversation History-based menu, mirrored the Conversation History selected-row decoration, and updated the Lab specimen. | AS-02 approval. | Provisional visual approval recorded. The Lab review scope includes both themes, the history reference, expanded and collapsed states, accessible tooltips, keyboard focus, and reduced motion. Product composition is AS-05. [Approval and validation](#as-03-approval-and-validation) |
| AS-04 — Routing Foundation | Change `main.tsx` and the npm manifest and lockfile. Add `AppRouter.tsx` and `RouteStates.tsx`. Set up lazy loading for route entries. Use temporary views until the feature owners supply content. | AS-03 approval. | Verify the four URLs, browser history and deep links, fallback states, and Lab isolation. Check that a temporary route view can load on demand. Validate feature-level loading isolation when the product feature entry points exist. Record the history fallback requirement and host verification status. Stop with routing in place before Shell layout work. |
| AS-05 — Application Shell | Integrate the shared menu and replace the temporary product layout in `AppRouter.tsx`. Add `ApplicationShell.tsx`, its CSS, and `HomePage.tsx`. | AS-04 approval. | Verify the right sidebar, route-derived active item, nested content, Home at `/`, theme control, collapse behavior, and feature-owned headers. Stop with the Shell and Home placeholder. |
| AS-06 — Mock Presentation Context | Update `AppRouter.tsx` and `ApplicationShell.tsx`. Add `PresentationContext.tsx` and `presentation-mocks.ts`. | AS-05 approval. | Exercise all three management scenarios. Verify that one set of capability requirements controls navigation visibility and direct-route Forbidden states. Stop with mock presentation checks. Production authentication and access policy remain deferred. |
| AS-07 — Validation | Run applicable checks below. No planned new files or source changes. Send findings that require fixes to the owning subphase for review. | AS-06 approval. | Record technical results and obtain project-lead visual approval at both primary viewports. Record outstanding or deferred checks. Stop at the validation gate. |
| AS-08 — Documentation & Pull Request | Update the roadmap and relevant owning docs with reviewed evidence and deviations. No planned new files. Prepare the PR for review and open it after authorization. | AS-07 approval. | Record the scope, diff, evidence, and remaining work. Stop at the Shell PR gate. Product-page work needs separate approval. |

#### AS-03 approval and validation

The project lead gave AS-03 provisional visual approval on 2026-11-28. AS-03 adopted the Conversation History-based `PrimaryNavigationMenu` at the permanent paths. It replaced the obsolete implementation and stylesheet and removed the temporary `PrimaryNavigationMenuV2.tsx` and `primary-navigation-menu-v2.css` files.

The Primary Navigation selected-row cutout faces left. The Conversation History selected-row cutout faces right. Further Conversation History refinements belong to Assistant development. [Approved Shell design](Analytics/docs/18-ux-and-design-system.md#approved-application-shell-design)

`npm run typecheck`, `npm run build`, and `git diff --check` passed for the adopted implementation.

#### Performance and validation

Use Classic Mode only. Exclude Three.js, 3D dependencies, and continuous decorative animation. Use lightweight CSS and finite transitions. Respect reduced motion. Preserve renderer and event-listener cleanup and the approved luminous chart redraw policy. Avoid unnecessary loading of inactive features. [Rendering and motion](Analytics/docs/18-ux-and-design-system.md#rendering-and-motion) · [Luminous chart motion](Analytics/docs/18-ux-and-design-system.md#luminous-chart-motion)

Codex runs necessary type checking, production builds, Git diff checks, and focused technical checks during implementation (AS-D14). The project lead performs manual visual validation at **1024 × 768** and **1366 × 768**. Additional Shell target viewports are **1440 × 900** and **1920 × 1080**. The product-wide desktop matrix remains open.

Review navigation and route history, Persian RTL, Dastkhat, both themes, saved theme preference, desktop resize, keyboard operation, visible focus, reduced motion, and applicable route states. Use the component checklist for affected shared UI. Automated screenshots, extensive Playwright suites, and CPU, GPU, memory, and rendering benchmarks require an explicit request. Record only completed checks as passed. [Component checklist](../.agents/skills/didrah-component-workflow/references/component-checklist.md)

### Product breakdown within Stage 2

1. **Application Shell.** Follow AS-01 through AS-08 above. Build the Home placeholder and connect the approved top-level routes.
2. **Conversational Assistant.** Compose conversation history, brief and answer cards, composer and uploads, job states, and confirmed manager action views.
3. **Role-Based Dashboard.** Compose brief, KPI, trend, and authorized drill-down views with the shared panels, charts, tables, and feedback states.
4. **Workflow Control Room.** Compose the Senior Manager page using mock executive workflow state for WF1–WF3, SLA, bottlenecks, escalations, pending decisions, and authorized drill-downs. Select the renderer and redesign the Workflow experience in Stage 3.

**Home.** Develop the full Home feature separately after Application Shell completion. Its detailed scope and schedule need later approval. [Home ownership](Analytics/docs/09-web-application-components.md#home)

Extend the approved panels, navigation, form controls, KPI and insight patterns, tables, and feedback only where the product pages need them.

## Backend delivery dependencies

| Frontend capability | Required Backend delivery or decision |
|---|---|
| Role-scoped shell and all production pages | Accepted authentication and credential storage approach, trusted session context, and Access Projection Matrix. [Security and trust](Analytics/docs/04-security-and-trust.md) |
| Dashboard and Workflow | Versioned KPI and snapshot results for the Dashboard. Backend-provided executive workflow state and drill-downs for the Workflow Control Room. Authorized delivery through Report and Dashboard API. The Backend intake and workflow stages supply upstream results. [Backend stages](DEVELOPMENT_STAGES.md) · [Backend API](Analytics/docs/10-backend-api-components.md) |
| Assistant | Authorized report and question delivery, upload and command handlers, and persisted job and review states. Keep Agent Runtime access behind the Backend API. [Runtime flows](Analytics/docs/05-runtime-flows.md) · [Backend API](Analytics/docs/10-backend-api-components.md) |
| Production charts | Approved versioned OpenAPI artifact and compatibility policy, authorized `ChartSpec` delivery, and the allowlist, limits, numeric display, and validation rules in Doc 17. [Presentation contract](Analytics/docs/17-chart-presentation-contract.md) |

Record stage completion with its checkpoint and evidence after its exit gate passes. Keep new decisions in their owning architecture documents and decision register. Documentation changes remain uncommitted until manual user review and approval.
