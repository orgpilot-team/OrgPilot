# Frontend development stages

This roadmap records implementation progress, approval, and the next frontend gates. Use the Web Application architecture, chart contract, Design System policies, and decision register for accepted rules and unresolved decisions. Backend delivery has a separate plan. [Doc 09](Analytics/docs/09-web-application-components.md) · [Doc 17](Analytics/docs/17-chart-presentation-contract.md) · [Doc 18](Analytics/docs/18-ux-and-design-system.md) · [Doc 08](Analytics/docs/08-risks-and-open-issues.md#open-decisions) · [Backend development stages](BACKEND_DEVELOPMENT_STAGES.md)

## Current implementation

The Classic Mode Application Shell and shared Design System are in place. The Conversational Assistant presentation is complete and visually approved through CA-07.2. It uses static fixtures and local interactions. Production Assistant integration remains open. Home, Dashboard, and Workflow Control Room still have placeholder views. Management Dashboard visual development is the next focus. [Assistant status and resume point](#conversational-assistant-delivery-sequence) · [Frontend setup](../README.md#frontend-development-setup)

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
| 4. Final frontend validation | Review the Design System, Application Shell, and product pages, including the redesigned Workflow experience, in both themes. Check Persian RTL, keyboard access, focus, desktop resizing, component states, and applicable renderer behavior. Review the production bundle warning from AS-05. | Record the targeted technical evidence and obtain final user visual approval. [Acceptance checklist](../.agents/skills/didrah-component-workflow/references/component-checklist.md) · [AS-05 build result](#as-05-approval-and-validation) |
| 5. Backend integration | Connect the approved session and scoped API paths as Backend capabilities become available. Generate applicable wire types, validate responses, and map authorized charts. | Verify contract compatibility, authorized states and actions, scope invalidation, and safe failure for each integrated path. |
| 6. Integration testing and optimization | Exercise complete Classic flows with representative data. Check scope transitions, chart failure isolation, keyboard access, desktop resizing, and renderer performance. | Pass the applicable quality gates. Record product-wide measurements against the approved profile and budgets when they are available. [Quality gates](Analytics/docs/07-quality-attributes.md) |

### Application Shell and Routing

Application Shell and Routing implementation and validation are complete. The project lead gave final visual approval for AS-07 and AS-07-R2 on 2026-11-29. AS-07-R1 corrected the route-loading failure. AS-07-R2 removed Primary Navigation tooltips. AS-08 is complete. PR #13 delivered the Application Shell and CA-01 to `main` at `fb49b5e4`. [AS-07 validation](#as-07-integrated-validation) · [AS-07-R1 recovery](#as-07-r1-route-module-failure-recovery) · [AS-07-R2 validation](#as-07-r2-tooltip-removal)

The Shell owns the Home route entry and the top-level product routes. The Assistant feature owns Conversation History and its other page content. [Approved routing](Analytics/docs/09-web-application-components.md#approved-application-shell-routing) · [Approved Shell design](Analytics/docs/18-ux-and-design-system.md#approved-application-shell-design)

#### File ownership and change plan

Source paths below are relative to `src/WebApp/src/` unless stated otherwise. Keep the feature-based structure and use only the files that the approved work requires (AS-D12). Colocate CSS and component types with their owners. Add no speculative services, factories, repositories, generic utilities, hooks, interfaces, adapters, or state-management layers.

| Path | Change | Owner and reason |
|---|---|---|
| `shared/design-system/patterns/PrimaryNavigationMenu.tsx`, `shared/design-system/patterns/primary-navigation-menu.css` | Modified in AS-03 | Adopted the menu based on the Conversation History source. Keep the menu's typed inputs, states, and styling in the shared pattern. Keep route and capability decisions in the app. |
| `shared/design-system/patterns/NavigationHistorySidebar.tsx`, `shared/design-system/patterns/navigation-history-sidebar.css` | Modified in AS-03 | Mirrored the selected-row decoration to the right edge. |
| `app/design-system-lab/PrimaryNavigationSpecimen.tsx`, `app/design-system-lab/primary-navigation-specimen.css` | Modified in AS-03 | Show the shared menu in expanded and collapsed modes with a shared current item. Keep the Conversation History reference and fixture data in the Lab. |
| `main.tsx` | Modified in AS-04 | Mounts the router inside the existing `AppProviders`. |
| `src/WebApp/package.json`, `src/WebApp/package-lock.json` (repository-relative) | Modified in AS-04 | Pin the approved React Router dependency. |
| `app/AppRouter.tsx` | Added in AS-04. Modified in AS-05, AS-06, and AS-07-R1. | Owns the route tree, capability requirements, and route loading and error handling. |
| `app/pages/RouteStates.tsx` | Added in AS-04. Modified in AS-05. | Originally held the temporary product views. It still owns the Dashboard and Workflow Control Room placeholders and the Not Found view. |
| `app/shell/ApplicationShell.tsx`, `app/shell/application-shell.css` | Added in AS-05. AS-06 modified `ApplicationShell.tsx`. | Own the product layout, `Outlet`, and Primary Navigation composition. The Shell filters the menu by visible route paths. |
| `features/home/HomePage.tsx` | Added in AS-05. | Owns the independent Persian Home placeholder. |
| `shared/session/PresentationContext.tsx` | Added in AS-06. | Supplies typed presentation capabilities from the app. |
| `app/presentation-mocks.ts` | Added in AS-06. | Keeps the three mock profiles and development-only selection in one app module. |

#### Subphase plan and review gates

| Subphase | Scope and file changes | Dependency | Acceptance and stopping point |
|---|---|---|---|
| AS-01 — Architecture & Decision Finalization | Complete. The project lead approved AS-D01 through AS-D14 and the product and UX decisions. AS-02 records them in the owning files. | Approved project scope. | Decisions approved. Proceed to AS-02 after review. |
| AS-02 — Documentation & Implementation Plan | Update Docs 09 and 18 and this roadmap. No new files. | AS-01 approval and PR #11 merged. | Review the decision record, proposed files, and boundaries. Stop for explicit approval of AS-03. |
| AS-03 — Primary Navigation Redesign | Adopted the Conversation History-based menu, mirrored the Conversation History selected-row decoration, and updated the Lab specimen. | AS-02 approval. | Provisional visual approval recorded. The original Lab review scope included both themes, the history reference, expanded and collapsed states, accessible tooltips, keyboard focus, and reduced motion. Product composition is AS-05. [Approval and validation](#as-03-approval-and-validation) |
| AS-04 — Routing Foundation | Delivered the router, temporary product layout and route views, and on-demand route loading. | AS-03 approval. | Complete. Deployment-host fallback and feature-level loading isolation remain deferred. [Validation and limits](#as-04-validation-and-limits) |
| AS-05 — Application Shell | Integrated the shared menu and replaced the temporary product layout. Added the Shell, its stylesheet, and the Home feature entry. | AS-04 approval. | Complete. Technical checks passed and the project lead gave visual approval. [Approval and validation](#as-05-approval-and-validation) |
| AS-06 — Mock Presentation Context | Added the typed context, three isolated mock profiles, capability-based navigation, and route guards. | AS-05 approval. | Complete. Technical checks and project-lead manual review passed. [Approval and validation](#as-06-approval-and-validation) |
| AS-07 — Validation | Reviewed the integrated Shell against AS-D01 through AS-D14. | AS-06 approval. | Complete. The project lead gave final visual approval. [Integrated validation](#as-07-integrated-validation) |
| AS-07-R1 — Route Module Failure Recovery | Corrected the route-loading failure in `AppRouter.tsx`. | AS-07 technical finding. | Complete. Focused technical checks passed. [Recovery validation](#as-07-r1-route-module-failure-recovery) |
| AS-07-R2 — Primary Navigation Tooltip Removal | Removed Primary Navigation tooltips in expanded and collapsed modes. | Project-lead approval of the revised AS-D04. | Complete. Technical validation passed and the project lead gave final visual approval. [Tooltip removal and validation](#as-07-r2-tooltip-removal) |
| AS-08 — Documentation & Pull Request | Consolidated documentation and delivered the Application Shell and CA-01. | Final AS-07 approval. | Complete. PR #13 merged into `main` at `fb49b5e4`. |

#### AS-03 approval and validation

The project lead gave AS-03 provisional visual approval on 2026-11-28. AS-03 adopted the Conversation History-based `PrimaryNavigationMenu` at the permanent paths. It replaced the obsolete implementation and stylesheet and removed the temporary `PrimaryNavigationMenuV2.tsx` and `primary-navigation-menu-v2.css` files.

`npm run typecheck`, `npm run build`, and `git diff --check` passed for the adopted implementation.

#### AS-04 validation and limits

Commit `f011caa4` delivered React Router `7.18.7`, the temporary product layout, and the lazy placeholder views. The placeholders shared one chunk. Validate feature-level loading isolation when the real feature entry points are available.

`npm run typecheck`, `npm run build`, and `git diff --check` passed. Vite reported its chunk-size warning. Focused router checks covered route matching, Back and Forward history events, loading status, and synthetic 403 and 500 responses. The production build excluded the Lab route and assets. Failed lazy module requests received separate browser checks in AS-07. [Integrated validation](#as-07-integrated-validation)

Vite development and production preview returned the SPA entry for direct requests to the client routes and an unknown nested path. The checked-in deployment configuration had no WebApp host. Deployed history fallback remains unverified. Once the host is identified, check whether its existing configuration meets the routing requirement. [Deployment requirement](Analytics/docs/09-web-application-components.md#approved-application-shell-routing)

#### AS-05 approval and validation

The project lead gave AS-05 visual approval on 2026-11-28 after the surface correction. AS-05 replaced the temporary product layout with the Classic Mode Shell, integrated Primary Navigation, and moved the Home placeholder into its feature. [Approved Shell design](Analytics/docs/18-ux-and-design-system.md#approved-application-shell-design)

`npm run typecheck`, `npm run build`, and `git diff --check` passed. Focused browser checks passed for the four product routes, direct links, Back and Forward, keyboard operation and tooltips, saved theme, collapse reset, Persian RTL, Dastkhat, reduced motion, Not Found, and Lab isolation. Surface checks confirmed separate adjacent colors, the cutout mask, and no overflow in both themes and sidebar states at 1024 × 768 and 1366 × 768.

The production build passed with a Vite warning. The main JavaScript bundle was 636 kB after minification, above the 500 kB warning threshold. Review this warning during Final Frontend Validation in Stage 4.

#### AS-06 approval and validation

The project lead completed manual review and approved AS-06 on 2026-11-28. All three mock profiles can open Home, Assistant, and Dashboard. Only Senior Manager can open Workflow Control. The Team Manager mock represents the Team Supervisor scenario. [Capability architecture](Analytics/docs/09-web-application-components.md#capability-based-presentation)

For local review, set `VITE_DIDRAH_MOCK_PROFILE` to `senior-manager`, `unit-manager`, or `team-manager` before running `npm run dev`. Restart Vite after a profile change. Senior Manager is the default. The current production build also uses the Senior Manager mock. The app keeps the mock data in a separate module and stores no profile in the browser. [Mock source](../src/WebApp/src/app/presentation-mocks.ts)

`npm run typecheck`, `npm run build`, and `git diff --check` passed. Focused Chrome checks passed for all three profiles and the production preview. The checks covered menu visibility, active items, direct URLs, reload, Forbidden, Not Found, and Lab isolation. They also confirmed Back and Forward, Persian RTL, keyboard operation, visible focus, saved theme, and sidebar collapse. The main build bundle was 636.83 kB after minification. Vite reported the existing size warning.

#### AS-07 integrated validation

The read-only review at `01f011d9` compared the branch with `450a70fc` and reviewed all 19 changed files. AS-D01 through AS-D13 passed the decision review. At the time of that review, AS-D14 still required project-lead visual approval. Type checking, the production build, and both working-tree and branch diff whitespace checks passed. The review found no dependency direction violations or obsolete navigation files.

Chromium checks passed at 1024 × 768, 1366 × 768, 1440 × 900, and 1920 × 1080 in both themes and sidebar states. They checked layout overflow, surface separation, the selected-row cutout, Persian RTL, and Dastkhat. Production `/design-system` showed Not Found, and the build contained no Lab chunk. The review reused prior navigation and mock profile evidence. [AS-05 evidence](#as-05-approval-and-validation) · [AS-06 evidence](#as-06-approval-and-validation)

The original AS-07 review recommended against proceeding to AS-08. Failed production module requests left empty Shell content on Home and Assistant, and left a blank page for an unknown URL. The configured error view did not appear. Direct URLs and client-side navigation both reproduced the failure. The review also found that the roadmap still showed AS-04 as planned and omitted its fallback validation limits. [Corrected AS-04 record](#as-04-validation-and-limits)

The project lead gave final visual approval for AS-07 on 2026-11-29. This closed the AS-D14 visual review for the Application Shell.

#### AS-07-R1 route module failure recovery

With React Router `7.18.7`, a rejected `lazy.Component` import did not reach the error boundary for these routes because they had no loader. The boundary on the product layout would also have replaced the Shell if it had received the child error. Commit `9e521f18` changed `AppRouter.tsx` to use route-level `lazy` functions. It made loading and error views available independently of those lazy modules. Product route errors now use the Shell outlet. Failures outside the Shell use the app-level boundary. The Persian error view has a keyboard-operable button that reloads the current URL once per activation. [App router](../src/WebApp/src/app/AppRouter.tsx)

Production checks passed for blocked modules on Home, Assistant, and an unknown path, each by direct URL and client-side navigation. All six cases showed the error view and recovered after a keyboard retry when the asset became available. The Shell and navigation remained available for product failures. A persistent failure returned to the error view and allowed navigation to another product route. Loading, normal routes, all three mock profiles, Forbidden, Not Found, and isolated Lab failure handling also passed. Type checking, the production build, and `git diff --check` passed. The existing chunk-size warning remained.

A manual reload resets sidebar collapse state. The router can still load the module for a denied route before it shows Forbidden. Review of that behavior, deployed SPA history fallback, trusted Backend session integration, and full feature development remain deferred. Stage 4 owns the bundle-size review.

#### AS-07-R2 tooltip removal

**AS-D04.** Omit custom and native browser tooltips from Primary Navigation items in both sidebar modes. Keep accessible names, keyboard operation, visible focus, and the current-item indicator in both modes. This decision supersedes the tooltip requirement that applied during AS-03 and AS-05. [Doc 18 design rule](Analytics/docs/18-ux-and-design-system.md#approved-application-shell-design)

AS-07-R2 removed tooltip rendering, state, and event handlers from `PrimaryNavigationMenu.tsx`. The navigation buttons use their text labels for accessible names. The collapsed mode hides those labels visually. [Primary Navigation source](../src/WebApp/src/shared/design-system/patterns/PrimaryNavigationMenu.tsx)

`npm run typecheck`, `npm run build`, and `git diff --check` passed. Chromium checks passed in both sidebar modes at 1024 × 768 in Light Mode and 1366 × 768 in Dark Mode. The checks confirmed the absence of native title attributes and tooltips on hover and focus. The checks also confirmed accessible names, keyboard activation, visible focus, hover styling, and current-item styling. The existing Vite chunk-size warning remains. The project lead gave final visual approval for AS-07-R2 on 2026-11-29.

#### Performance and validation

Use Classic Mode only. Exclude Three.js, 3D dependencies, and continuous decorative animation. Use lightweight CSS and finite transitions. Respect reduced motion. Preserve renderer and event-listener cleanup and the approved luminous chart redraw policy. Avoid unnecessary loading of inactive features. [Rendering and motion](Analytics/docs/18-ux-and-design-system.md#rendering-and-motion) · [Luminous chart motion](Analytics/docs/18-ux-and-design-system.md#luminous-chart-motion)

Codex runs necessary type checking, production builds, Git diff checks, and focused technical checks during implementation (AS-D14). The project lead performs manual visual validation at **1024 × 768** and **1366 × 768**. Additional Shell target viewports are **1440 × 900** and **1920 × 1080**. The product-wide desktop matrix remains open.

Review navigation and route history, Persian RTL, Dastkhat, both themes, saved theme preference, desktop resize, keyboard operation, visible focus, reduced motion, and applicable route states. Use the component checklist for affected shared UI. Automated screenshots, extensive Playwright suites, and CPU, GPU, memory, and rendering benchmarks require an explicit request. Record only completed checks as passed. [Component checklist](../.agents/skills/didrah-component-workflow/references/component-checklist.md)

### Product breakdown within Stage 2

1. **Application Shell and Routing.** Implementation and validation are complete through AS-07-R2. [Shell status](#application-shell-and-routing)
2. **Conversational Assistant.** Presentation complete and visually approved through CA-07.2. Production integration is deferred. [Assistant delivery sequence](#conversational-assistant-delivery-sequence)
3. **Role-Based Dashboard (Management Dashboard).** Next visual development focus at `/dashboard`. MD-D01 is approved. MD-01 discovery remains open. Resume at MD-D02 after project-lead review. [Dashboard architecture](Analytics/docs/09-web-application-components.md#role-based-dashboard-ui) · [Functional specification and decision register](MANAGEMENT_DASHBOARD.md#14-decision-register)
4. **Workflow Control Room.** Compose the Senior Manager page using mock executive workflow state for WF1–WF3, SLA, bottlenecks, escalations, pending decisions, and authorized drill-downs. Select the renderer and redesign the Workflow experience in Stage 3.

**Home.** Develop the full Home feature separately after Application Shell completion. Its detailed scope and schedule need later approval. [Home ownership](Analytics/docs/09-web-application-components.md#home)

Extend the approved panels, navigation, form controls, KPI and insight patterns, tables, and feedback only where the product pages need them.

### Conversational Assistant CA-01

**CA-01 — Requirements and UX Decisions is complete.** The project lead approved CA-D01 through CA-D09. The approvals define product behavior and the initial presentation scope. [Assistant architecture](Analytics/docs/09-web-application-components.md#conversational-assistant-ui) · [Assistant UX](Analytics/docs/18-ux-and-design-system.md#conversational-assistant-design)

#### CA-D01 — Hybrid Entry

Use the approved Hybrid Entry with Morning Brief access. The relationship between the Morning Brief and Home remains open. [Entry UX](Analytics/docs/18-ux-and-design-system.md#entry-and-history)

#### CA-D02 — Conversation Lifecycle

The approved lifecycle covers selection by query string, conversation creation after acceptance, and independent drafts. [Conversation lifecycle](Analytics/docs/09-web-application-components.md#assistant-conversations)

#### CA-D03 — Conversation History

Use predefined titles and support conversation removal in mock data. Production deletion and retention remain open. Defer Settings content, pinning, and archiving. [Approved history controls](Analytics/docs/18-ux-and-design-system.md#entry-and-history) · [Record protection](Analytics/docs/09-web-application-components.md#assistant-conversations)

#### CA-D04 — Document Upload

Use Markdown and CSV as initial local attachment examples in the approved single-composer flow. [Composer UX](Analytics/docs/18-ux-and-design-system.md#composer-and-execution-feedback) · [Approved interaction and open production rules in ISSUE-V3-12](Analytics/docs/08-risks-and-open-issues.md#combined-text-and-document-request-orchestration)

#### CA-D05 — Concurrent Requests and Execution States

The approved interaction allows one active submission per manager. The visual preview leaves submission disabled. Production concurrency and recovery rules remain open. [Approved interaction and open production policy in ISSUE-V3-13](Analytics/docs/08-risks-and-open-issues.md#issue-v3-13) · [Execution recovery](Analytics/docs/09-web-application-components.md#assistant-execution)

#### CA-D06 — Evidence Presentation

Use progressive disclosure for authorized evidence. [Evidence UX](Analytics/docs/18-ux-and-design-system.md#evidence-and-decision-review)

#### CA-D07 — Decision Confirmation

Review the active Decision Card in the integrated Composer and require final confirmation in a modal dialog. [Decision UX](Analytics/docs/18-ux-and-design-system.md#evidence-and-decision-review) · [Decision authority](Analytics/docs/10-backend-api-components.md#decision-and-follow-up)

#### CA-D08 — Role-Based Fixtures

Reuse the three existing Shell mock profiles for Assistant presentation review. [Role-based presentation](Analytics/docs/09-web-application-components.md#assistant-role-based-presentation)

#### CA-D09 — Responsive Layout

Review the adaptive Assistant layout at 1024 × 768, 1366 × 768, 1440 × 900, and 1920 × 1080. The approved layout keeps both sidebars expanded. [Assistant desktop layout](Analytics/docs/18-ux-and-design-system.md#assistant-desktop-layout)

#### Conversational Assistant delivery sequence

CA-01 through CA-07 are complete and visually approved by the project lead within the frontend presentation scope. CA-07 includes the shared component and its Assistant integration. Production readiness requires CA-08 and CA-09. [Assistant architecture](Analytics/docs/09-web-application-components.md#conversational-assistant-ui) · [Assistant design](Analytics/docs/18-ux-and-design-system.md#conversational-assistant-design)

| Stage | Status and delivered scope |
|---|---|
| CA-01 — Requirements and UX Decisions | Complete. The project lead approved CA-D01 through CA-D09. |
| CA-02 — Simplified Feature Architecture | Complete. One lazy-loaded feature, native React state, typed presentation inputs, small static fixtures, and the existing Shell mock profiles. Backend simulation was removed from the plan. |
| CA-03 — Page Layout and Hybrid Entry | Visually approved. Delivered the three-panel page, suggested questions, and Morning Brief entry. Refinements aligned the panels, placed theme controls in the Welcome Profile Card, and refined surfaces, shadows, and history grouping. |
| CA-04 — Conversation History and Chat Composer | Visually approved. Delivered URL selection, search, local rename and removal, independent in-memory drafts, and file selection, drop, and removal. Settings is deferred. |
| CA-05 — Conversation Transcript and Morning Brief | Visually approved. Delivered structured Persian messages, timestamps, response copying, and Morning Brief findings, pending decisions, follow-up items, and limitations. |
| CA-06 — Rich Responses, Evidence and Charts | Visually approved. Delivered analytical tables, approved charts, and evidence disclosure. Refinements established a persistent header with a tapered neon divider, responsive content widths, shared scrollbars, and a canonical expandable Alert for limitations and other feedback. |
| CA-07.1 — Shared Decision Card and DecisionComposer | Visually approved in the Design System Lab. Delivered the shared card and connected Composer, including the thin internal neon separator and the decision reference for revision. |
| CA-07.2 — Assistant Integration | Visually approved. Delivered local proposal review, confirmation, rejection, and revision previews above the Composer. The revision preview preserves the draft and file attachments. |
| CA-08 — Backend Integration | Open and deferred. Resume incrementally when the applicable Backend and OpenAPI contracts receive joint approval. |
| CA-09 — Integrated Validation | Open and deferred. Validate authorized reads, submissions, decision outcomes, and recovery with the integrated Backend. |
| CA-10 — Final Review and Pull Request | Open. Requires the integrated validation results and project-lead authorization. |

**Recorded validation.** Type checking, the production build, and Git diff whitespace checks passed for CA-07.2. Focused browser checks covered both themes, Persian RTL, four Assistant desktop sizes, keyboard review and revision, draft and file retention, independent scrolling, and the approved connected geometry without page overflow. The existing Vite chart asset size warning remains for Stage 4 review. These checks used static presentation data.

**Current limits.** Submission is disabled. History changes, draft attachments, and decision outcomes are local previews. Production sessions, conversation persistence, uploads and parsing, agent execution, and decision recording remain open. Settings, pinning, archiving, and the Morning Brief relationship with Home remain deferred. [Backend dependencies](#backend-delivery-dependencies)

**Next focus and resume point.** Begin Management Dashboard visual design after approval. Resume Assistant work at CA-08 when the relevant contracts are approved.

## Management Center and Dynamic Dashboard

Add Organization Management and KPI Management behind the authorized Senior Manager capability. Deliver the manual submission flow and show validation and activation states. The MVP has no separate approval step. Defer Assistant proposals and delegation of configuration authority.

Reuse the three Dashboard compositions with selection by Managed Scope Type. Show newly registered, authorized KPIs in a dedicated section. Offer visualizations supported by the shared chart contract. [ADR-0030](Analytics/adrs/0030-configure-organization-kpis-and-management-access.md)

## Backend delivery dependencies

| Frontend capability | Required Backend delivery or decision |
|---|---|
| Role-scoped shell and all production pages | Accepted authentication and credential storage approach, trusted session context, and Access Projection Matrix. [Security and trust](Analytics/docs/04-security-and-trust.md) |
| Dashboard and Workflow | Versioned KPI and snapshot results for the Dashboard. Backend-provided executive workflow state and drill-downs for the Workflow Control Room. Authorized delivery through Report and Dashboard API. The Backend intake and workflow stages supply upstream results. [Backend stages](BACKEND_DEVELOPMENT_STAGES.md) · [Backend API](Analytics/docs/10-backend-api-components.md) |
| Assistant | Approved conversation, message, and title contracts. Authorized Morning Brief, answer, and evidence delivery. Approved upload and parsing contracts, job status, and recovery. Scope-authorized decision proposals, versioned review commands, duplicate command protection, authoritative confirmation and rejection outcomes, and delivery of revised proposals. Keep Agent Runtime access behind the Backend API. [Runtime flows](Analytics/docs/05-runtime-flows.md) · [Backend API](Analytics/docs/10-backend-api-components.md) · [ISSUE-V3-12](Analytics/docs/08-risks-and-open-issues.md#combined-text-and-document-request-orchestration) · [ISSUE-V3-13](Analytics/docs/08-risks-and-open-issues.md#issue-v3-13) |
| Production charts | Approved versioned OpenAPI artifact and compatibility policy, authorized `ChartSpec` delivery, and the allowlist, limits, numeric display, and validation rules in Doc 17. [Presentation contract](Analytics/docs/17-chart-presentation-contract.md) |

## Post-delivery frontend follow-up

- [ ] After [Backend Stage 8](BACKEND_DEVELOPMENT_STAGES.md#8-full-replay-acceptance-and-evaluation-deployment) and all frontend stages are complete, review the product request flows for report priorities, organization changes, and KPI warning thresholds. Determine who may submit and who may approve each request, and whether approval must come from another person. Reflect the approved workflow in the Web Application and enforce the final permissions in the Backend API. [Current evaluation grants](verification/durable-replay-design.md#provisional-command-grants)

Record stage completion with its checkpoint and evidence after its exit gate passes. Keep new decisions in their owning architecture documents and decision register. Documentation changes remain uncommitted until manual user review and approval.
