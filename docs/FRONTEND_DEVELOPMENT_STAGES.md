# Frontend development stages

This roadmap records implementation progress, approval, and the next frontend gates. Use the Web Application architecture, chart contract, Design System policies, and decision register for accepted rules and unresolved decisions. Backend delivery has a separate plan. [Doc 09](Analytics/docs/09-web-application-components.md) · [Doc 17](Analytics/docs/17-chart-presentation-contract.md) · [Doc 18](Analytics/docs/18-ux-and-design-system.md) · [Doc 08](Analytics/docs/08-risks-and-open-issues.md#open-decisions) · [Backend development stages](BACKEND_DEVELOPMENT_STAGES.md)

## Current implementation

**Current checkpoint (2026-12-11):** The Classic Application Shell and shared Design System retain their earlier approvals. [PR #53](https://github.com/orgpilot-team/OrgPilot/pull/53) connects the Senior, Unit and Team Dashboards, Workflow Control Room, Assistant, Home decision worklist, Management Center, setup and account provisioning to the authenticated Backend APIs. The tested implementation `de66b248cb2aa63d3a9c71b5239cf299fa255299` passed both product integration and both web-contract workflows: 12/12 independent browser groups in each product run and 28/28 tests in each contract run. This is model-independent technical acceptance of tested scenarios, not final visual approval, production deployment, or full Stage 8 evaluation. Development fixtures remain development-only; the current Dashboard consumer still selects the three default compositions using `managedScopeType`, not the optional `presentationClassification`. [Integration evidence](verification/product-frontend-wiring.md#final-integrated-technical-acceptance--2026-12-11) · [Current delivery/resume matrix](#integrated-product-checkpoint--2026-12-11) · [Earlier fixture approvals](#dashboard-delivery-and-approval-record-2026-12-03)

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
- **Chart and dashboard performance. Investigated — No Blocking Leak Detected.**
  - **Historical R5.4 Lab benchmark.** The page-wide listener count increased from 1,396 to 4,302 over ten mount and disposal cycles. The benchmark recorded the release of all 70 tracked chart and Canvas references. It measured approximately 500 application callbacks per second during motion and zero at idle. The callback count measures scheduling work separately from chart redraws. CPU and GPU readings varied. The original observations are in Doc 18 in `d417b43d`, lines 283–291.
  - **Investigation on 2026-11-30.** DIDRAH Chart Lifecycle Investigation tested commit `e470773a1b6a28b622c00d323cfae45954b52326` in headless Edge with fixture data. Temporary Ant Design Wave effects account for most of the historical listener increase. The final page-wide count followed a 1.2-second wait. Wave effects can take up to five seconds to clear. The benchmark did not separate these effects from chart-owned resources. The exact ownership of every historical listener remains unverified.
  - **Lifecycle results.** The 10-cycle and 30-cycle mount and unmount checks passed in Vite development mode and production preview. For the luminous chart pair, the settled browser listener counts returned to 307 in development and 302 in production. Chart-owned listeners and observers cleared. Chart instances were disposed. Animation callbacks stopped after motion ended or the charts unmounted during replay. No unbounded chart-owned resource growth was detected. ZRender 6.1.0 retained one detached display Canvas at baseline and after cycle 30. This bounded retention is accepted for the tested version. No shared chart lifecycle fix is required before Dashboard development.
  - **Future benchmark procedure.** Use equivalent warmed baselines. Prefer direct fixture-state controls or controls without Wave effects for isolated chart measurements. Wait for temporary UI animations and cleanup to finish. Measure chart-owned resources separately from page-wide browser counters. Report active resources separately from cumulative registrations. Test real-button interactions separately as UI lifecycle checks. Accept documented, stable global resources. Preserve the approved 30 FPS redraw budget per chart during motion for the luminous Sales Trend and Branch Sales variants. [Luminous chart motion](Analytics/docs/18-ux-and-design-system.md#luminous-chart-motion)
  - **Pending validation.** Use the delivered Dashboard compositions for representative lifecycle checks. Full Dashboard performance, GPU memory, exceptional disposal failures, and long-running behavior still need validation. The fixture tests did not measure GPU or Canvas backing-store memory. [Progressive & Alive Dashboard](#progressive--alive-dashboard)
- **Session lifecycle.** Defer the separation of Dashboard snapshot invalidation from product-wide session invalidation. The current Shell key includes Dashboard snapshot metadata. Source inspection found that a snapshot-only refresh can remount the protected outlet and discard an Assistant draft. Browser reproduction is pending. Resolve this separately before adding live Assistant state. [Issue #37](https://github.com/orgpilot-team/OrgPilot/issues/37)
- **Production contracts.** Stage 7 approved and delivered the Backend-owned OpenAPI/TypeScript contract, semantic chart policy, validation and failure-isolation rules, and scoped session boundary. The product consumer and representative HTTPS flows pass integration. Final production read-policy, deployment/CSP, issue #28 publication visibility and issue #30 classification/expanded hierarchy remain open. [Decision register](Analytics/docs/08-risks-and-open-issues.md#open-decisions) · [Chart contract](Analytics/docs/17-chart-presentation-contract.md) · [Integration evidence](verification/product-frontend-wiring.md#final-integrated-technical-acceptance--2026-12-11)
- **DatePicker calendar contract.** Open. Confirm the product calendar, date input and display rules, and how selected dates map to the applicable Backend contract. The Lab specimen uses Ant Design DatePicker with Persian locale labels. [DatePicker specimen](../src/WebApp/src/app/design-system-lab/AntSpecimens.tsx)
- **Product design and quality.** Detailed designs for new component families, general motion presets, the desktop viewport matrix, and product-wide performance budgets remain open. Modern Mode and formal WCAG conformance are deferred. The earlier 30 FPS target for active 3D rendering is a proposal. Practical accessibility is required. [Design policies](Analytics/docs/18-ux-and-design-system.md) · [Quality attributes](Analytics/docs/07-quality-attributes.md)

## Delivery sequence and exit gates

PR #11 delivered the frontend foundation. GitHub records its merge to `main` at `450a70fcac17ed08cee2326ebb627af48f63faa2`. Stage 2 starts with the Application Shell. The implementation plan below is for review. The later product-page breakdown under Stage 2 and the detailed scope of subsequent stages are proposed. Start each stage after the applicable approval. [Frontend Foundation PR #11](https://github.com/orgpilot-team/OrgPilot/pull/11)

| Stage | Scope | Exit gate |
|---|---|---|
| 1. Frontend foundation pull request | Submit the approved Design System foundation and consolidated frontend documentation for review. | Review the diff against current main, record the validation status, and open the pull request. |
| 2. Application Shell and product pages | Build the Classic Mode Shell and Home placeholder first. Follow the product breakdown below for full Home development and the other product pages. Use isolated mock data where needed. Follow the [Workflow delivery sequence](#workflow-control-room-wc-03) for Workflow preparation and design. | Review navigation, feature ownership, and applicable loading, empty, forbidden, error, and unavailable states. |
| 3. Workflow technology evaluation and delivery | Evaluate renderer candidates after the project lead confirms the Workflow design requirements. Check desktop resizing, keyboard operation, accessible alternatives, and rendering cost. Use dataset-driven fixtures until the required Backend contract is available. | Obtain project-lead approval of the technology direction before implementation. Review the Workflow Control Room, including desktop resizing. Review the Lab specimen if the design review requires it. |
| 4. Final frontend validation | Review the Design System, Application Shell, and product pages, including the redesigned Workflow experience, in both themes. Check Persian RTL, keyboard access, focus, desktop resizing, component states, and applicable renderer behavior. Review the production bundle warning from AS-05. | Record the targeted technical evidence and obtain final user visual approval. [Acceptance checklist](../.agents/skills/didrah-component-workflow/references/component-checklist.md) · [AS-05 build result](#as-05-approval-and-validation) |
| 5. Backend integration | Connect the approved session and scoped API paths as Backend capabilities become available. Integrate the [first-install setup flow](#first-install-organization-setup). Generate applicable wire types, validate responses, and map authorized charts. | Verify contract compatibility, authorized states and actions, scope invalidation, and safe failure for each integrated path. |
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
| `app/pages/RouteStates.tsx` | Added in AS-04. Modified in AS-05. | Originally held the temporary product views. It now owns the Workflow Control Room placeholder and the Not Found view. |
| `app/shell/ApplicationShell.tsx`, `app/shell/application-shell.css` | Added in AS-05. AS-06 modified `ApplicationShell.tsx`. | Own the product layout, `Outlet`, and Primary Navigation composition. The Shell filters the menu by visible route paths. |
| `features/home/HomePage.tsx` | Added in AS-05. | Owns the independent Persian Home placeholder. |
| `shared/session/PresentationContext.tsx` | Added in AS-06. | Supplies typed presentation capabilities from the app. |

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

This checkpoint used mock profiles. The current product routes use real Backend sessions. [Local Dashboard setup](#authenticated-dashboard-development)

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
2. **Conversational Assistant.** Presentation approved through CA-07.2; CA-08 integration and the tested CA-09 model-independent flows pass. CA-10 and remaining acceptance gates stay open. [Assistant delivery sequence](#conversational-assistant-delivery-sequence)
3. **Role-Based Dashboard (Management Dashboard).** The three default compositions and Team Workload retain fixture-scope approval; authenticated reads, historical selection, authorized unit navigation, KPI evidence and additional KPI line/bar rendering pass representative integration. Expanded scope/ranges and visual gates remain open. [Delivery and approval record](#dashboard-delivery-and-approval-record-2026-12-03) · [Dashboard coordination](MANAGEMENT_DASHBOARD.md)
4. **Workflow Control Room.** Accepted MVP aggregate composition is connected to the authorized Backend read. All twelve stage tabs and both historical revisions pass integrated browser acceptance. Record-level inspection is Post-MVP. [Workflow scope](#workflow-control-room-wc-03) · [Shared requirements](WORKFLOW_CONTROL_ROOM.md)
5. **First-install organization setup.** The authenticated form and confirmation/recovery client are implemented; separate HTTP bootstrap acceptance and account provisioning in the real browser pass. Complete empty-install browser and manual visual coverage remain open. [First-install delivery](#first-install-organization-setup)

**Home.** See the [Home integration checkpoint](#home-integration-checkpoint) for the approved Senior Home presentation and the temporary authenticated worklist.

Extend the approved panels, navigation, form controls, KPI and insight patterns, tables, and feedback only where the product pages need them.

#### Home integration checkpoint

The project lead gave visual approval to the Senior Manager Home with test data in `bbe252fc` (HM-S01 through HM-S05). It contains the Organizational Health Map, Priorities & Signals, Decision Worklist, Action Tracking, and Decision Impact. Unit Home and Team Home remain placeholders in the source tree. [Senior Home composition](../src/WebApp/src/features/home/senior/OrganizationHome.tsx)

HM-INT-02 temporarily keeps the authenticated operational worklist at `/` for authorized managers. The PR #53 acceptance record covers the M01 and M02 decision handoff, denial for the unassigned M07 account and for execution by non-assignees, second-precision execution, and the persisted measurement anchor. The combined branch still requires HM-INT-03 acceptance. [PR #53 integration evidence](verification/product-frontend-wiring.md#final-integrated-technical-acceptance--2026-12-11)

The approved Home design keeps the five sections and places decision monitoring, action tracking, and My Decisions (تصمیم‌های من) in Home. Operational interactions, including action execution reporting, belong to Assistant. Home will link to the applicable Assistant operation. [Home and Assistant responsibilities](Analytics/docs/09-web-application-components.md#home)

HM-INT-05.2 Backend contract readiness is complete. The worklist supplies Backend authorship, the source report ID, and the adoption decision ID. HM-INT-05.2-R01 adds the exact version reference for an eligible proposal when the manager can read the publication and the stored option provenance matches the accepted proposal. Legacy publications and unselected options have a null version reference. The Home and Assistant integration stages remain pending. [Backend decision read contract](Analytics/docs/10-backend-api-components.md#decision-and-follow-up)

HM-INT-05.2 verification on 2026-12-12 used the repository Docker build stages. The decision review and wire checks passed 25 assertions. The isolated PostgreSQL evidence checks passed 265 assertions, including adoption retry with a synthetic accepted proposal. OpenAPI regeneration and drift checks, 29 WebApp contract tests, and TypeScript compilation passed.

HM-INT-05.2-R01 verification used the repository Docker SDK and an isolated PostgreSQL fixture. The evidence suite passed 274 assertions. It exercised rendering, publication, persistence, and the actual proposal read. Two accepted blocks contained identical options. Only the selected block received the exact published version reference. The suite also verified legacy reads, authorization, restatement isolation, publication retries, adoption, and the formal brief schema. The report Writer checks, 25 decision and wire assertions, the OpenAPI drift check, and 29 Web contract tests passed.

HM-INT-06.2 and HM-INT-06.3 supply the Backend read contracts for the five approved Senior Home sections. HM-INT-06.4 includes the list, detail, history, and chart integration planned for HM-INT-06.5. Senior Managers see the read-only Home at `/`. Its decision worklist links to the authenticated operational worklist at `/?view=worklist`. Unit Managers and Team Supervisors continue to use that operational worklist at `/` until HM-INT-07. [Home architecture](Analytics/docs/09-web-application-components.md#home) · [Verification and field mappings](verification/home-backend-contracts-20261212.md)

On 2026-12-12, TypeScript, the WebApp build, and 40 focused tests passed. The existing Senior Manager session showed the authorized Health hierarchy, the unavailable Signals state, and the empty Decision, Action, and Impact states. The operational link opened the existing worklist, and its return link opened Home. Six unauthenticated API requests returned HTTP 401. Populated drawers, charts, and the Unit Manager and Team Supervisor sessions remain for live review. The focused tests cover the mappings, withheld content, and chart data selection. [Home integration tests](../src/WebApp/scripts/tests/home-integration.test.mjs)

For HM-INT-06.4-R01, the project lead confirmed successful application of both Worker migrations and a healthy Backend API after rebuilding and restarting the development stack. In the authenticated Senior Home, the lead saw all 11 active nodes, comprising the organization, three units, and seven teams. The Marketplace team appeared under Sales as recorded in the effective organization of the current Snapshot. The map displayed Persian organizational names, health scores and classifications, and KPI warning and critical counts. The Signals panel displayed two escalated signals from stored Backend evidence. The worklist link opened `/?view=worklist`. [Backend verification](verification/home-backend-contracts-20261212.md#hm-int-064-r01-verification)

The project lead approved opening the HM-INT-06 pull request with follow-up work pending. This work includes Senior Home UI and interaction refinements, interactive Signal cards and the Signal Detail Drawer, Signal handoff to Assistant, Assistant decision and action operations, and the Unit Manager and Team Supervisor Home pages. Keep the temporary operational worklist until Assistant supports equivalent operations. Live acceptance is pending for populated decision drawers, action details, impact charts, additional manager-role sessions, and direct Senior Manager team-level BI denial. The isolated Backend checks cover authorization separately. [Assistant operations, Issue #57](https://github.com/orgpilot-team/OrgPilot/issues/57) · [Home health access](Analytics/docs/04-security-and-trust.md#access-projection-matrix)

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

Use authenticated Backend sessions for product route review. The Assistant product route shows an unavailable state while Assistant delivery is pending. [Role-based presentation](Analytics/docs/09-web-application-components.md#assistant-role-based-presentation)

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
| CA-08 — Backend Integration | Implemented and technically verified in the tested scope: authenticated published reports, scoped question/history and document jobs, explicit review/adoption and decision worklist handoff. No paid provider used. |
| CA-09 — Integrated Validation | Representative real HTTPS browser/API and deterministic completion paths pass. Full model, broader recovery/concurrency, rename/delete policy and manual integrated visual review remain open. |
| CA-10 — Final Review and Pull Request | Draft PR #53 records technical evidence; final visual approval and review remain open. No merge authorization. |

**Recorded validation.** Type checking, the production build, and Git diff whitespace checks passed for CA-07.2. Focused browser checks covered both themes, Persian RTL, four Assistant desktop sizes, keyboard review and revision, draft and file retention, independent scrolling, and the approved connected geometry without page overflow. The existing Vite chart asset size warning remains for Stage 4 review. These checks used static presentation data.

**Current limits.** Disabled submission and local-only history described the CA-07.2 fixture checkpoint. Real scoped admission, persisted question history, authorized report and document completion/revision and explicit decision handoff are now implemented and tested with deterministic model simulation. Production rename/delete and mixed text/attachment or concurrency policy refinements remain open; Settings, pinning and archiving are deferred. [Backend dependencies](#backend-delivery-dependencies) · [Integration evidence](verification/product-frontend-wiring.md#final-integrated-technical-acceptance--2026-12-11)

**Assistant resume point.** Review CA-10 and remaining CA-09 gates; do not repeat already verified CA-08 wiring or infer full live-model acceptance.

#### CA-10-R1 — Global Assistant panel redesign checkpoint (2026-12-15)

The 2026-12-15 Assistant UI/UX redesign implements a Shell-owned global persona entry with closed, docked, floating, and modal states. It removes Morning Brief, places conversation history inside the panel, preserves drafts and panel state during host-route navigation, retains `/assistant` as a capability-guarded compatibility route, and limits report-version selection to document analysis. This presentation supersedes the earlier CA-D01, CA-D03, and CA-D09 decisions for Assistant entry, history placement, and layout; the verified CA-08 Backend integration remains unchanged. Current interaction and ownership rules are in [Doc 09](Analytics/docs/09-web-application-components.md#conversational-assistant-ui) and [Doc 18](Analytics/docs/18-ux-and-design-system.md#current-assistant-panel-redesign--2026-12-15).

Type checking, the production build, four focused Assistant and product integration checks, and Git whitespace validation passed. Live Chromium review covered the closed, docked, floating, modal, and history states, draft retention, resizing and focus behavior, and the 1920 × 1080, 1440 × 900, 1280 × 720, and 1024 × 768 layouts. The path-filtered workflow adds repeatable Playwright checks and saves screenshots and a trace as run artifacts; the Python Playwright harness could not be run locally because Playwright was unavailable in the environment, and the workflow has not yet run. Final project-lead visual approval remains open.

### Management Dashboard MD-01

**MD-D01 is approved.** Use one Dashboard feature at `/dashboard` with Senior, Unit, and Team compositions. Select the composition from the trusted Backend classification under Doc 09. Reuse components and develop new components in their owning modules. The Lab is optional. [Dashboard architecture](Analytics/docs/09-web-application-components.md#role-based-dashboard-ui) · [Direct component workflow](../.agents/skills/didrah-component-workflow/SKILL.md#product-component-development)

**MD-01 discovery is complete.** MD-D02 records the information architecture. MD-D03 through MD-D07 record the remaining approved product decisions. The three Dashboard compositions and Team Workload have project-lead manual acceptance for the development-fixture scope. Backend contract approval, production integration, and deferred functionality remain open. [Delivery and approval record](#dashboard-delivery-and-approval-record-2026-12-03) [Dashboard migration checkpoint](#senior-dashboard-migration-checkpoint) · [Dashboard coordination](MANAGEMENT_DASHBOARD.md)

| Decision | Status |
|---|---|
| MD-D01 — Hybrid Role-Based Dashboard | Approved |
| MD-D02.1 — KPI Access and Coverage Discovery | Completed |
| MD-D02.2 — Information Hierarchy | Approved |
| MD-D02.3-A — Senior Dashboard | Approved |
| MD-D02.3-B — Unit Dashboard | Approved |
| MD-D02.3-C — Team Dashboard | Approved |
| MD-D02.4 — KPI Selection and Organization | Approved |
| MD-D02.5 — Dashboard Personalization | Approved |
| Progressive & Alive Dashboard | Approved UX principle |
| MD-D02 — Information Architecture | Completed |
| MD-D03 — Time Ranges & Snapshots | Approved |
| MD-D03.1 — Historical Dashboard Navigation | Approved |
| MD-D03.2 — Time Range Selection | Approved |
| MD-D03.3 — Snapshot Versioning | Approved |
| MD-D03.4 — Period Comparison | Approved |
| MD-D04 — Drill-down & Evidence | Approved |
| MD-D05 — Visualization Strategy | Approved |
| MD-D06 — Assistant Integration | Approved |
| MD-D07 — Decisions & Actions | Approved |

#### MD-D02.1 — KPI Access and Coverage Discovery

The dataset has 55 unique registered KPI definitions and three organizational units. Before Marketplace activation, the dataset has 10 active managers, six active teams, and 52 applicable definitions. After activation, it has 11 active managers, seven active teams, and 55 applicable definitions. Registered breakdowns give 70 distinct KPI series after activation.

| Manager | Scope | Direct KPIs | Subordinate KPIs | Total |
|---|---|---:|---:|---:|
| M01 | Organization | 9 | 46 | 55 |
| M02 | Sales | 4 | 12 | 16 |
| M03 | Operations | 2 | 12 | 14 |
| M04 | Support | 4 | 12 | 16 |
| M05 | Enterprise Sales | 5 | 0 | 5 |
| M06 | Digital Marketing | 4 | 0 | 4 |
| M07 | Warehouse | 7 | 0 | 7 |
| M08 | Shipping | 5 | 0 | 5 |
| M09 | Response | 7 | 0 | 7 |
| M10 | Complaints and Returns | 5 | 0 | 5 |
| M11 | Marketplace | 3 | 0 | 3 |

The table shows dataset-defined visibility after activation. Use these counts as discovery evidence. Read applicable managers, units, teams, definitions, and breakdowns from authorized data during implementation. Production grants require trusted sessions, the approved Access Projection Matrix, and authorized API delivery. [KPI dictionary](arka_dataset/config/kpi_dictionary.csv) · [Dataset access matrix](arka_dataset/org/access_matrix.csv) · [Managers](arka_dataset/org/managers.csv) · [Units](arka_dataset/org/units.csv) · [Teams](arka_dataset/org/teams.csv) · [Marketplace activation evidence](verification/durable-replay-design.md#provisional-command-grants) · [Production access rules](MANAGEMENT_DASHBOARD.md#1-scope-access-and-retrieval)

#### MD-D02.2 — Information Hierarchy

Use Progressive Disclosure. Give priority to direct KPIs on entry. Follow the Explorer interaction rules for authorized subordinate layers and the empty state. [Explorer interaction](Analytics/docs/18-ux-and-design-system.md#information-and-visualization-design) · [Scope and retrieval](MANAGEMENT_DASHBOARD.md#1-scope-access-and-retrieval)

#### MD-D02.3 — Role-Based Dashboard Content

| Product page | Responsibility |
|---|---|
| Home | Daily management priorities, signals and alerts, pending actions, operational follow-ups, and decision status summaries. |
| Management Dashboard | KPI values and targets, historical trends, period comparisons, authorized breakdowns, organizational performance exploration, and contextual KPI status and data quality. |
| Workflow Control Room | Cross-unit workflows, workflow-level SLA KPIs, stages and dependencies, bottlenecks, and stage ownership. |
| AI Assistant | Morning briefs, conversational analysis, evidence-based explanations, decision proposals and confirmation, and detailed decision-effect evaluation. |
| Management Center | Authorized advanced configuration. |

Link to related information where it helps managers continue their work. Keep complete capabilities in their owning pages. [Decisions and actions placement](#md-d07--decisions--actions) · [Doc 18 visualization rules](Analytics/docs/18-ux-and-design-system.md#information-and-visualization-design)

**MD-D02.3-A — Senior Dashboard.** Use Financial and Commercial Performance, Operations and Customer Experience, KPI Trend Analysis, Additional KPIs when applicable, and Organizational Explorer, in that order. The six direct non-workflow organization KPIs are `K_ORG_NET_REV`, `K_ORG_REV_MTD_ATTAIN`, `K_ORG_ORDERS`, `K_ORG_ONTIME`, `K_ORG_CSAT`, and `K_ORG_FRT_MED`. The workflow KPIs `K_WF1_SLA`, `K_WF2_SLA`, and `K_WF3_SLA_7D` belong in Workflow Control Room and are outside the Dashboard opening view. Render authorized, active, directly applicable additional KPIs in their own section. Hide it when none apply. Distinguish unavailable data, disabled definitions, and denied access. Use progressive disclosure where needed. Keep new KPIs out of specialized groups and trend selectors unless a design decision approves the change. The approved section order controls placement. Additional KPI visuals and detailed Unit and Team visuals require separate approval. The discovery table shows 46 subordinate definitions after Marketplace activation. The Backend authorizes access to them. Keep incompatible measures distinct. Exclude a combined organizational health score.

**MD-D02.3-B — Unit Dashboard.** Use Unit Performance, Performance Analysis, and Organizational Explorer. The Explorer supports authorized child types, including Teams, and an empty intermediate scope. Sales, Operations, and Support use the same composition with their authorized data. See the discovery table for their direct and subordinate KPI coverage. Support the monthly revenue target, month-to-date net revenue, and prorated attainment for Sales under Q03. The Backend must provide this additional measure under an agreed delivery contract. Keep this measure separate from the registered KPI definitions. Unit managers require an approved authorization rule to see individual employee data. [Explorer interaction](Analytics/docs/18-ux-and-design-system.md#information-and-visualization-design) · [Q03 delivery and data responsibilities](MANAGEMENT_DASHBOARD.md#2-data-and-responsibilities)

**MD-D02.3-C — Team Dashboard.** Use Team Performance and Performance Analysis. Cover all applicable direct team KPIs. Provide trends, comparisons, and registered breakdowns where available. Keep exploration within the team. Standalone task lists, decision-management panels, and workflow controls are outside this composition. Preserve the existing individual workload requirement subject to the approved Backend projection for the direct supervisor. Employee ranking and unrestricted individual data access are outside scope. [Individual workload boundary](MANAGEMENT_DASHBOARD.md#1-scope-access-and-retrieval)

#### MD-D02.4 — KPI Selection and Organization

During UI/UX design, the development team will set KPI prominence by business importance and organizational scope. Managers who use the same composition can receive different authorized KPI sets. Cover all applicable direct KPIs in the Dashboard structure. The approved specialized visuals can combine related KPIs. Render additional KPIs independently. A standalone card for each KPI is optional. AI prioritization, automatic layouts, and personalized widget ranking are outside scope. [Data and responsibilities](MANAGEMENT_DASHBOARD.md#2-data-and-responsibilities)

The current catalog has 42 target-based, 10 historical-baseline-based, and three informational definitions. Four definitions support breakdowns by sales channel, product category, city, or ticket category. A breakdown is independent of the KPI evaluation category. Review visualization choices and visual hierarchy in MD-D05 and UI/UX design. [KPI dictionary](arka_dataset/config/kpi_dictionary.csv)

#### MD-D02.5 — Dashboard Personalization

The MVP uses the existing Dark and Light themes, authorized data filters, time-range selection, KPI selection and exploration, and interactive charts and details. MD-D03 determines the time-range rules. The product controls the structure. Drag-and-drop layout changes, adding or removing widgets, resizing or reordering widgets, custom Dashboards, per-manager layout storage, and AI-generated personalization are outside the MVP. [Theme policy](Analytics/docs/18-ux-and-design-system.md#browser-theme-preference)

#### Progressive & Alive Dashboard

- **Data loading.** Load direct KPI data and authorized navigation metadata for the active scope. Load subordinate analytical data when its layer opens. Group requests by scope and keep the initial load within the active scope. [Scope retrieval requirements](MANAGEMENT_DASHBOARD.md#1-scope-access-and-retrieval)
- **Chart lifecycle.** Show KPI summaries when active-scope data is available. Initialize each chart when its container first enters the viewport. Start its entrance animation at first visibility. Play it once per mount. Keep the chart instance during ordinary scrolling. Dispose of the chart and its resources when its analytical layer unmounts. Stop unnecessary background rendering and correct existing lifecycle and resource cleanup defects when implementing this behavior.
- **Interaction and motion.** Use finite motion for chart entrance, layer transitions, and meaningful data changes. Keep DIDRAH's visual language, readability, accessibility, and reduced-motion behavior. Use actual, authorized business values in production. Leave charts idle between meaningful changes. [Rendering and motion](Analytics/docs/18-ux-and-design-system.md#rendering-and-motion) · [Accessibility](Analytics/docs/18-ux-and-design-system.md#accessibility-and-desktop-scope)
- **Implementation planning.** Use existing React, Motion, ECharts, Ant Design, and shared visualization components. Evaluate whether `ChartHost` can support this behavior directly or needs a lightweight wrapper. Exact durations, viewport thresholds, component interfaces, and additional dependencies need later review. Plan these details during UI/UX design and the applicable implementation stages. [Visualization architecture](Analytics/docs/09-web-application-components.md#visualization-architecture)

**Simple Implementation First — Measure — Then Optimize.** Give priority to KPI correctness, authorization and data isolation, data integrity, page responsibilities, UI/UX quality, accessibility, project acceptance requirements, and component and chart resource cleanup. Add caching, virtualization, generic visualization engines, or broader performance infrastructure only when a requirement or measurement justifies the work.

#### MD-D03 — Time Ranges & Snapshots

##### MD-D03.1 — Historical Dashboard Navigation

Open the latest valid and authorized Snapshot by default. Let the manager select one historical reference date for the whole Dashboard. Update KPI summaries, charts, and organizational navigation for that date. Keep the reference date during organizational drill-down.

Use the dates and historical hierarchy supplied by the Backend. Apply current effective access rules to all historical results. Show only entities active on the reference date and authorized under current policy. For example, Marketplace is absent from earlier organization views. Read available historical results without starting an Agent run or a full replay. Use the available dates for the active dataset. Do not use fixed dates from the development dataset. [Historical delivery requirements](MANAGEMENT_DASHBOARD.md#historical-reads-and-comparisons)

##### MD-D03.2 — Time Range Selection

Offer Last 7 days, Last 14 days, Last 30 days, All available history, and Custom date range. Use Last 30 days by default. End each relative range on the selected reference date. Limit custom ranges to available, authorized history up to that date.

Changing the analysis range updates chart history and period analysis. Keep Snapshot KPI values tied to the selected reference date. Keep each KPI's registered calculation window. Show missing or incomplete history. Keep the business reference date, data cutoff, revision date, report publication date, and analysis range distinct.

##### MD-D03.3 — Snapshot Versioning

Show the latest valid authorized data version for the selected reference date. When validated corrections are available, show the restated values. Identify the restatement from Backend metadata. Provide a short description of the correction when available. Keep previously published Morning Brief versions immutable under the existing retention, restatement, and audit rules. The MVP excludes manual revision selection, revision management, and side-by-side revision comparison. [Snapshot and restatement rules](Analytics/docs/03-data-and-processing.md#daily-data-plane)

##### MD-D03.4 — Period Comparison

| Comparison | Approved behavior |
|---|---|
| Previous Period | Compare with the immediately preceding period of the same duration. Let the manager enable or disable this comparison. Use it only when data coverage, KPI semantics, organization population, and calculation rules permit a valid comparison. |
| Target | Use approved targets and thresholds. Apply the KPI's measurement window and favorable direction. |
| Historical Baseline | Use the registered baseline method. Keep this comparison distinct from the previous-period comparison. |

Use Backend calculations for period results, comparisons, and business status. Preserve each KPI's registered aggregation rules. Show an explicit state when a result is unavailable or cannot be compared. The MVP excludes advanced comparison engines and comparisons across multiple arbitrary periods. [Comparison delivery](MANAGEMENT_DASHBOARD.md#historical-reads-and-comparisons)

#### MD-D04 — Drill-down & Evidence

- **Organizational drill-down.** Use Progressive Disclosure from Organization to Unit to Team. Keep the selected reference date, applicable analysis context, and authenticated role. Apply Backend scope restrictions to subordinate and individual data. [Progressive Disclosure](#md-d022--information-hierarchy)
- **Analytical drill-down.** Provide KPI details, historical trends, applicable comparisons, and registered breakdowns that the Backend authorizes for the KPI. Use the discovered dimensions and the registered definitions. [KPI selection and organization](#md-d024--kpi-selection-and-organization)
- **Evidence drill-down.** Show authorized calculation context, supporting counts and aggregates, data sources, evidence references, quality information, and applicable version and lineage details where available. Keep direct-supervisor workload access subject to the approved Backend projection. [Evidence delivery](MANAGEMENT_DASHBOARD.md#evidence-and-assistant-handoff)

Use the Dashboard to show what happened and where. Use the AI Assistant for deeper explanations and analysis of possible actions. Unrestricted raw records, arbitrary dimensions, a generic query builder, a general-purpose OLAP engine, employee ranking, and independent causal inference are outside Dashboard scope.

#### MD-D05 — Visualization Strategy

Apply the DIDRAH principles of Information Visualization, Visual Storytelling, and Actionable Dashboard. Use ECharts as the primary chart engine. Use Motion and ECharts for purposeful transitions. Reuse the existing Design System and visualization components. Use composite or custom visualizations when they make related KPIs easier to understand. One card or chart per KPI is optional. [DIDRAH visualization rules](Analytics/docs/18-ux-and-design-system.md#information-and-visualization-design)

Preserve numerical accuracy, labels, units, scales, comparison semantics, and readability. Provide accessible alternatives. Support Dark and Light themes, Persian RTL, and reduced motion. Follow Progressive & Alive Dashboard for viewport-triggered initialization and entrance, interaction-driven motion, idle behavior, and chart resource disposal. [Progressive & Alive Dashboard](#progressive--alive-dashboard) · [Chart presentation contract](Analytics/docs/17-chart-presentation-contract.md)

Set KPI prominence, chart types, visual combinations, layouts, and detailed interactions during UI/UX design. Use new visualization dependencies only when a demonstrated requirement justifies them. The Dashboard uses Classic Mode. Modern Mode and Three.js are outside this scope. [Classic Mode architecture](Analytics/docs/09-web-application-components.md#classic-mode)

#### MD-D06 — Assistant Integration

Let the manager select a KPI, chart, or analytical detail and choose an action such as **Analyze with AI Assistant**. Open the existing Assistant feature and transfer the relevant context automatically. The Assistant can prepare a suggested question. The manager can edit it and must submit it explicitly.

Include the applicable KPI, scope, historical reference date, analysis range, active filters, selected breakdown, comparison context, and evidence or result references. The Backend must validate the context and reauthorize access before it uses that context. Treat values from the browser as untrusted. The handoff mechanism remains open. Reuse the existing Assistant conversation and Agent Runtime. Keep the Dashboard free of embedded chat, automatic submissions, and independent causal inference. [Assistant architecture](Analytics/docs/09-web-application-components.md#conversational-assistant-ui) · [Handoff requirements](MANAGEMENT_DASHBOARD.md#evidence-and-assistant-handoff)

#### MD-D07 — Decisions & Actions

Home is the primary destination for open decisions, pending and overdue actions, operational follow-ups, and decision status summaries. The Dashboard presents performance, KPIs, trends, comparisons, and supporting information. Standalone decision and action management panels are outside Dashboard scope.

Use the approved Assistant handoff for deeper analysis and decision preparation. The Assistant handles proposals, manager review and confirmation, and decision-effect analysis. Workflow Control Room monitors cross-unit workflow stages, bottlenecks, dependencies, and workflow performance. [MD-D06](#md-d06--assistant-integration) · [Workflow Control Room architecture](Analytics/docs/09-web-application-components.md#workflow-control-room-ui)

The Project Lead confirmed these page responsibilities. They supersede the earlier placement in the project brief. Use contextual links and summaries without duplicating complete decision and action management. The detailed Home design remains deferred. [Doc 09 Dashboard requirements](Analytics/docs/09-web-application-components.md#role-based-dashboard-ui)

#### UI/UX design planning and visual approval

The project lead approved the delivered Senior, Unit, and Team compositions and Team Workload with isolated Arka fixtures. Obtain separate visual approval for additional KPI visuals and deferred refinements. Review each affected composition in Persian RTL and both themes. Check keyboard navigation, visible focus, reduced motion, and accessible chart alternatives. Verify that an authorized entity that fits an existing composition can appear without a source change. [Delivery and approval record](#dashboard-delivery-and-approval-record-2026-12-03) · [Frontend instructions](../src/WebApp/AGENTS.md) · [Dashboard coordination](MANAGEMENT_DASHBOARD.md#4-open-joint-decisions)

#### Senior Dashboard migration checkpoint

On 2026-12-01, the approved Senior concept and its Dark Mode appearance moved to `/dashboard`. That checkpoint used the existing Shell, navigation, theme, and mock profiles. The temporary prototype was removed after validation. [Dashboard feature](../src/WebApp/src/features/dashboard/) · [Current local setup](#authenticated-dashboard-development)

- The Senior view keeps its approved panels, KPI typography, attainment ring, delivery target marker, analytical controls, and Organizational Explorer. In Dark Mode, the canvas token gives the main surface `#050414`. The Dashboard revenue chart keeps its `#4169FF` stroke at `0.9px`, its `#7A7BFF` halo at `8px` source width, `9.5px` blur, and `0.2` opacity, and its approved gloss and area fill. The `0.75px` grid uses opacities `0.25` horizontal, `0.15` top, `0.22` vertical, and `0.22` right edge. [Dashboard chart](../src/WebApp/src/features/dashboard/components/KpiTrend.tsx) · [Shared renderer](../src/WebApp/src/shared/visualization/charts/LineChart.tsx) · [Shared chart options](../src/WebApp/src/shared/visualization/charts/line-chart-option.ts)
- The fixture contains 90 days of organization aggregates through `2026-10-20`. The extraction script regenerates it from the read-only Arka dataset. The view offers the 7-, 14-, and 30-day ranges and all fixture history. It shows missing values and omits comparisons when coverage differs or history is insufficient. [Runtime fixture](../src/WebApp/src/features/dashboard/fixtures/reference-data.json) · [Extraction script](../src/WebApp/scripts/extract-dashboard-reference.py)
- Chromium confirmed visual parity in both themes at 1024 × 768, 1366 × 768, 1440 × 900, and 1920 × 1080. Checks covered the six KPIs, Jalali labels and tooltips, range and comparison controls, evidence, keyboard and reduced motion, and chart disposal. Assistant and Lab chart output matched the baseline. Frontend typecheck, production build, and Git diff checks passed.
- At this historical checkpoint, final visual approval remained open. Unified Dashboard chart styling, Light Mode refinement, historical date selection and custom ranges, full drill-down, Assistant handoff, further chart lifecycle work, Unit and Team designs, and Backend integration were deferred. See the [subsequent delivery and approval record](#dashboard-delivery-and-approval-record-2026-12-03) for the updated scope.

#### Authenticated Dashboard development

Start the local Backend and Keycloak. Set `VITE_DIDRAH_MOCK_ANALYTICS=true` before starting `npm run dev` in `src/WebApp`. Sign in with an account that has the Backend Dashboard capability and manages a covered organization, unit, or team. The Dashboard labels the analytical data as a development sample. Restart Vite to change the setting. The default is off. With the setting off, the Dashboard shows the analytical unavailable state. The Design System Lab is still available in development. [Dashboard entry](../src/WebApp/src/features/dashboard/DashboardPage.tsx)

The development Analytical Mock API at `GET /__didrah-dev/senior-dashboard` serves the sample organization, three units, and seven teams. It checks the real session for each read. The fixtures cover six Senior KPIs, authorized Unit and Team aggregates, and individual workload for the authorized direct Team Supervisor. The analytical fixtures contain 90 days of history. The reference fixture supplies ten selectable dates, with scope dates limited by effective activation. The workload fixture contains 11 snapshot records, including a separate revision of a reference date. [Mock handler](../src/WebApp/src/features/dashboard/fixtures/mock-dashboard-analytics.ts) · [Senior fixture](../src/WebApp/src/features/dashboard/fixtures/reference-data.json) · [Scoped fixture](../src/WebApp/src/features/dashboard/fixtures/scoped-reference-data.json) · [Workload fixture](../src/WebApp/src/features/dashboard/fixtures/team-workload-reference-data.json)

The Dashboard opens the latest available fixture snapshot and supports historical reference-date selection. KPI summaries, trends, Explorer reads, and applicable Team Workload use the selected snapshot. Explorer reads require the root reference date and snapshot identity. Use `?didrahDevLateArrival=before` to open the fixture scenario before late data arrived. The 7-, 14-, and 30-day ranges and all available history change the analysis range independently of the selected reference date. [Time ranges and snapshots](#md-d03--time-ranges--snapshots) · [Dashboard architecture](Analytics/docs/09-web-application-components.md#role-based-dashboard-ui)

#### Senior-first development sequence

The project lead approved this sequence. Step 01 completed the limited baseline regression on 2026-12-02 at `3b80ddd1`, after PRs #25 and #29. Typecheck, production build, Session contract drift, the three real manager scenarios, and the Senior mock smoke checks passed. Authenticated production CSP and the isolated Organization-without-`MonitorWorkflows` case remain unverified. [Current implementation](Analytics/docs/09-web-application-components.md#current-implementation)

1. Audit the existing Senior Dashboard against MD-D01 through MD-D07. Keep the audit read-only.
2. Complete the remaining Senior functionality and approved UI/UX. Preserve the approved visual design.
3. Develop reusable components where actual requirements justify reuse. Use the existing component owners. Start with the simplest implementation. Measure before you optimize.
4. Extend the existing development-only Analytical Mock API in steps to support the required scenarios. Use real authentication and session checks.
5. Design and implement the Unit Dashboard with existing components.
6. Design and implement the Team Dashboard with existing components.
7. Validate all three compositions with varied organizational structures and KPI sets.
8. Integrate the approved Backend analytical contracts when they are available.

The development-fixture delivery and acceptance are recorded below. Step 8 is implemented for tested current and historical scalar reads and direct-scope navigation; review remaining comparison, breakdown, hierarchy and visual requirements separately. Keep existing approval gates. [Integrated checkpoint](#integrated-product-checkpoint--2026-12-11)

#### Dashboard delivery and approval record (2026-12-03)

[PR #35](https://github.com/orgpilot-team/OrgPilot/pull/35) records the project lead's manual acceptance of the Senior, Unit, and Team Dashboard compositions and Team Workload before the branch was squashed to `129c2a92`. This closes the visual approval gate for the delivered development-fixture scope, not the entire Stage 2 or production Dashboard integration. Separate approval remains required for deferred additional KPI visuals and future visual refinements.

The PR reports 45/45 JavaScript regression tests and 8/8 Python reference and parity tests passing, successful TypeScript typecheck and production build, byte-identical regeneration of all three fixtures, production mock/fixture exclusion, and Git diff checks. Q10 and Q11 passed the reported fixture checks. These are the PR author's recorded non-browser checks; no new browser or build validation is claimed by this documentation correction. The known Vite chunk-size warning remains.

The Frontend Architecture Audit and Workflow Control Room were outside PR #35. The project lead later accepted R1 at `e930d05a`, which corrected shared analytical and development mock ownership (F01, F09), and R2 at `482e6f2e`, which corrected shared Dashboard stylesheet ownership (F07). [Dashboard component ownership](Analytics/docs/09-web-application-components.md#role-based-dashboard-ui)

The 2026-12-03 fixture checkpoint left production integration open; the 2026-12-11 checkpoint supersedes that status for tested product paths. Defer custom ranges, extended comparisons, KPI breakdowns and evidence refinements under [Issue #31](https://github.com/orgpilot-team/OrgPilot/issues/31), KPI card and performance refinements under [Issue #32](https://github.com/orgpilot-team/OrgPilot/issues/32), and KPI-specific chart refinement under [Issue #33](https://github.com/orgpilot-team/OrgPilot/issues/33). [Integrated checkpoint](#integrated-product-checkpoint--2026-12-11)

#### Project Lead-confirmed evaluation contract

Carry the data semantics into later decisions. [Dashboard delivery requirements](MANAGEMENT_DASHBOARD.md#2-data-and-responsibilities)

- The Project Lead confirmed the existing dataset structure and input and output interface. Day 000 loads initial CRM data. The first 60 days establish history and baselines. The next 30 days are the noninteractive evaluation period. Official morning reports cover days 62–91. Morning report `R` uses data through `day_(R-1)`. Organization changes arrive through manager inputs. Reference KPI definitions and SQL use the existing dataset files. In the development fixture, M11 activates on day 75 and receives the first official report on morning 76. [Dataset chronology](arka_dataset/README_FA.md) · [Doc 15 §4](Analytics/docs/15-implementation-contract.md#4-docker-entrypoint-and-paths) · [ADR-0021](Analytics/adrs/0021-single-image-evaluation-entrypoint.md)
- The Project Lead confirmed a budget of USD 5 per evaluation day. [ADR-0025](Analytics/adrs/0025-implementation-contract-authority.md#decision) records the approved policy. [Doc 15 §3](Analytics/docs/15-implementation-contract.md#3-llm-provider-cost-and-secrets) · [ADR-0022](Analytics/adrs/0022-llm-provider-and-configuration.md) · [Backend cost requirement](BACKEND_DEVELOPMENT_STAGES.md#6-bounded-agent-runtime-decisions-publication-and-submission)

**Historical resume point: Dashboard Line Chart Style Unification.** The current Dashboard uses the shared `LineChart` renderer. KPI-specific chart refinement remains deferred. [Shared renderer](../src/WebApp/src/shared/visualization/charts/LineChart.tsx)

### Workflow Control Room WC-03

WC-01 requirements discovery and WC-02 product decisions have project-lead approval. The decisions below record the MVP scope at WC-03. At that stage, the authenticated `/workflow-control` route rendered a placeholder. WC-03 prepared the branch and defined the logical information architecture for review. See the [WC-06.2 checkpoint](#wc-062--investigation-and-analytical-rows) for the current aggregate implementation and the Post-MVP deferral of record-level drill-down. [Current route](../src/WebApp/src/app/AppRouter.tsx) · [Workflow component boundary](Analytics/docs/09-web-application-components.md#workflow-control-room-ui)

| Decision | Approved MVP requirement |
|---|---|
| WC-D01 — Independent monitoring | Monitor WF1–WF3 using deterministic workflow observations. Core monitoring operates independently of Agent Runtime, model availability, Insight Brief generation, and report publication. |
| WC-D02 — Information granularity | Limit access to authorized Senior Managers with Organization scope and `MonitorWorkflows`. Show workflow and stage aggregates, relevant units and teams, and effective stage ownership. |
| WC-D03 — Historical exploration | Open the latest valid authorized snapshot by default. Support selection of a historical observation date when the Backend contract permits it. Preserve each registered KPI measurement window. Defer advanced multi-period comparisons. |
| WC-D04 — Operational details | Present applicable and available workflow and stage SLA compliance, stage median duration and target, SLA deadline, completed and open counts, overdue and abandoned counts, bottleneck status and deterministic reasons, responsibility, and data quality. Distinguish slow duration, overdue open work, and completed-case SLA violations. Show unavailable data, zero population, and inapplicable measures as distinct states. |
| WC-D05 — Contextual escalation | Show authorized signals and escalations related to the selected workflow or stage. Follow [MD-D07](#md-d07--decisions--actions) for general notifications, pending decisions, and operational follow-up. |
| WC-D06 — Assistant handoff | Transfer the relevant authorized workflow, stage, and temporal context when the manager chooses to open Assistant. The destination reauthorizes that context. The manager explicitly submits any AI request. Production handoff depends on the Backend and Assistant contracts. |
| WC-D07 — Insight Brief boundary | Keep direct Insight Brief and AnalysisBlock consumption outside this MVP. Use Assistant and managerial reports for AI-generated causes, confidence, decision options, and decision cards. Workflow observations can supply evidence to report analysis. |
| WC-D08 — Ownership | Backend and Background Worker own reconstruction, KPI and SLA calculation, bottleneck detection, signal and escalation state, authorization, organizational responsibility, and snapshot consistency. Frontend owns presentation and interaction. Use dataset-driven fixtures for development until authorized product API contracts are available. |
| WC-D09 — Exclusions | Exclude workflow editing and automation, automatic business actions, employee monitoring and rankings, unrestricted case records, and full capabilities of other pages. Apply the exclusions in WC-D03 and WC-D07. |

Use the [registered stages and deadlines](arka_dataset/config/workflow_definitions.csv) and [KPI definitions](arka_dataset/config/kpi_dictionary.csv) as operational references. Follow the [accepted ownership rules](Analytics/docs/15-implementation-contract.md#8-workflow-stage-ownership). Use the [Workflow interaction rules](Analytics/docs/18-ux-and-design-system.md#workflow-control-room-interaction) and [page responsibilities](#md-d07--decisions--actions).

WC-04 compares distinct process-centered visual concepts before the project lead selects a design. Establish the visual requirements before evaluating renderer candidates. The WC-03 review covers the documentation changes and logical information architecture. The review precedes visual design.

**WC-03 Backend dependencies.** Use the Workflow Control Room specification and Issue #46 for the current production scope and dependency status. [Production dependencies](WORKFLOW_CONTROL_ROOM.md#6-production-dependencies-and-joint-acceptance) · [Issue #46](https://github.com/orgpilot-team/OrgPilot/issues/46) · [Historical Worker evidence](verification/stage3-20261128.md)

#### WC-06.2 — Investigation and analytical rows

Commit `7f21c918` established the development investigation view with the existing overview, reference-date selection, stage track, and stage evidence. R6.2 added the analytical rows. The production connection remains pending. [Investigation view](../src/WebApp/src/features/workflow-control/WorkflowInvestigation.tsx) · [Workflow Control Room specification](WORKFLOW_CONTROL_ROOM.md)

**Approved presentation for R5.** Replace the fixed small cards in the investigation with independent full-width analytical rows. Initially use one row per selected KPI or analytical metric. Defer metric grouping and consolidation to a later visual refinement. Keep the existing BI Dashboard KPI components. Apply Level 1 aggregate interactions and the existing accessibility rules for MVP. Defer Level 2 record interaction to Post-MVP. [Workflow interaction](Analytics/docs/18-ux-and-design-system.md#workflow-control-room-interaction) · [Accessibility](Analytics/docs/18-ux-and-design-system.md#accessibility-and-desktop-scope)

**Approved development boundary.** Use the existing development-only mock adapter and its nine snapshots across eight reference dates. Extend the existing offline Python fixture extractor only where the new interaction needs data. Prefer precomputed static JSON. Label dataset-derived observations and synthetic presentation scenarios separately. Remove personal customer and individual employee information from fixtures. Use the shared consumption contract and its population and snapshot consistency requirements. Exclude a temporary Backend, new database, parallel workflow engine, and duplicate production analytical pipeline. [Shared consumption contract](WORKFLOW_CONTROL_ROOM.md#5-shared-data-contract-and-drill-down) · [Mock adapter](../src/WebApp/src/features/workflow-control/fixtures/mock-workflow-control.ts) · [Offline extractor](../src/WebApp/scripts/extract-workflow-reference.py) · [Existing snapshots](../src/WebApp/src/features/workflow-control/fixtures/workflow-reference-data.json)

**R4.2 aggregate checkpoint.** The provisional Frontend consumption contract has one definition per metric in each response. Results refer to the Snapshot's populations and groups. Results carry their own evaluation and target deviation. Stages carry separate stage-wide or dimension-specific bottleneck observations. Use the existing authenticated Mock to read the nine aggregate snapshots across eight dates, including both day 66 versions. The offline extractor reads the registered KPI SQL. Its dataset observations preserve open evaluation policies. Its explicit synthetic scenario covers additional presentation states. The aggregate response advertises no record selections in R4.2. The contract defines `readRecords` and the supporting-record types for R4.3. [Consumption model](../src/WebApp/src/features/workflow-control/workflow-control-model.ts) · [Verified reference cases](WORKFLOW_CONTROL_ROOM.md#verified-reference-cases)

**R4.3 supporting-record checkpoint.** The offline extractor uses the same immutable Snapshot and aggregate group. It saves the records in a separate development-only file. Each record has an opaque reference scoped to its Snapshot and group. The records contain only the applicable coded outcomes, events, and business times. [Supporting-record fixture](../src/WebApp/src/features/workflow-control/fixtures/workflow-supporting-records.json)

| Stage | Group and pin | Implemented coverage |
|---|---|---|
| WF1.1 | Orders with a failed payment attempt, day 70 | All 14 orders in the `K_SAL_PAYFAIL` numerator, with observed outcome codes. |
| WF1.2 | Late picking completions, day 70 | All 333 late picks in the aggregate stage group. |
| WF2.3 | Complaints reopened on day 90 | Labeled sample of 1 of 2 complaints. The record includes the observed resolution and reopening. |
| WF3.2 | Abandoned leads at the day 90 cutoff | Labeled sample of 5 of 1,612 abandoned leads. Each record includes the first contact and the 14-day boundary. |

With the development analytics mock enabled, set `DIDRAH_DEV_WORKFLOW_RECORD_MANAGERS` on the Vite server to a comma-separated list of authenticated manager IDs for local testing. If the setting is empty, the mock denies all record reads. Each page requires a current organization-level Workflow session and a separate mock record grant. Only granted sessions see the record selections in the aggregate response. The mock grant applies to local fixtures only. Production authorization requires Backend approval under Issue #46.

The development `readRecords()` validates the complete selection against the matching aggregate group. Event and outcome filters use the codes approved for each fixture. The time filter includes the start and excludes the end. It uses failure, pick, reopening, or the abandonment boundary for the applicable group. Sort by this business time or by the opaque record reference. Late picks also support sorting by duration. Pages contain 50 records by default and up to 100. A signed cursor binds the next page to the current access context, Snapshot, selection, filters, sort, and page size. Cursors expire when the dev mock restarts. The returned total counts the filtered records in the authorized projection. For a demo sample, it counts the sample records. The projection coverage identifies the sample. [Mock adapter](../src/WebApp/src/features/workflow-control/fixtures/mock-workflow-control.ts) · [Record validation and pagination](../src/WebApp/src/features/workflow-control/fixtures/mock-workflow-records.ts)

Production aggregate reads need the Backend-owned versioned contract, effective lifecycle and rollup policy, and a publication boundary. Coordinate publication and current access with Issues #28 and #30. Defer separate supporting-record authorization and field projection to Post-MVP. [Production dependencies and joint acceptance](WORKFLOW_CONTROL_ROOM.md#6-production-dependencies-and-joint-acceptance) · [Issue #46](https://github.com/orgpilot-team/OrgPilot/issues/46)

| Work package | Status and scope |
|---|---|
| WC-06.2-R1 | Complete. Audited the investigation, fixture semantics, and production gaps. |
| WC-06.2-R2 | Complete. Identified the information requirements for all 12 stages and assessed the data independently. |
| WC-06.2-R3 | Approved. Recorded lifecycle boundaries, evaluation and severity rules, and the bottleneck outcomes. Production parameters, authorization, and contract details remain open. |
| WC-06.2-R4.1 | Approved with refinements. Use the proposed common consumption contract for development and coordinate the production contract with Backend. |
| WC-06.2-R4.2 | Implemented for development. Aggregate fixtures and validation cover the nine snapshots and 12 stages. Record types and the fixture plan are ready for review. |
| WC-06.2-R4.3 | Implemented for development. Four pinned record populations and the separately authorized mock record read are ready for review. |
| WC-06.2-R4.4 | Accepted for Frontend work. Production contract handoff remains open under Issue #46. |
| WC-06.2-R5 | The project lead approved the [row specimens](https://www.figma.com/design/jIZCX6ePeKGnEn3YfJBIOs?node-id=102-458) and [WF1.2 composition](https://www.figma.com/design/jIZCX6ePeKGnEn3YfJBIOs?node-id=108-458) as the structural baseline for R6.1. |
| WC-06.2-R6.1 | Shared rows and five presentation patterns implemented in the Design System Lab. The project lead reported that the components passed the initial manual visual review. Committed as `8378958a`. |
| WC-06.2-R6.2 | Visually accepted. Integrated the shared analytical rows into all 12 stages. Committed as `54050c88`. |
| WC-06.2-R6.2-R1 | Set primary measurements by stage priority. The stage cards show stage SLA and the supplied bottleneck assessment. The R6.2 visual acceptance covers this refinement. |
| WC-06.2-R6.3 | Deferred to Post-MVP. Includes the supporting-record entry point, Drawer, record tables, and separate production authorization. |

Review the **نمایش‌های تحلیلی** section at `/design-system#analytical-visualizations` in the local development Lab. The first collection uses verified day 70 aggregate values. Separate specimens show a target-only warning, zero, a duration over 24 hours, both category modes, and clearly labeled synthetic states. The Figma connector did not grant access during implementation. The Lab applies the specified refinements with the existing Design System. [Lab specimens](../src/WebApp/src/app/design-system-lab/AnalyticalSpecimens.tsx)

TypeScript, both client builds and 28 Node checks passed. The Python suite passed nine checks, and the fixture comparison found no differences. The production build excludes the Lab. The checks did not start a development server or verify appearance in a browser. [Analytical checks](../src/WebApp/scripts/tests/analytical-visualizations.test.mjs)

**R6.1-R1 refinement.** The project lead accepted the row structure. The Lab added labeled axes and markers, separate population and severity colors, and an ECharts waterfall for the day 70 workload. TypeScript, both client builds and 32 Node checks passed. The waterfall checks verified its geometry, resizing and disposal through the SVG renderer in both themes.

**R6.1-R2 refinement.** The Lab uses the shared ECharts host for all four chart patterns. It uses the Dashboard theme and tooltip. The waterfall shows brand totals, neutral changes, and whole Persian words at compact widths. The row presents historical readings and factual context. TypeScript, the production build, the offline Lab build, and 35 Node checks passed. The checks used both themes and the SVG renderer. The production assets exclude the Lab and Workflow fixtures. [Analytical checks](../src/WebApp/scripts/tests/analytical-visualizations.test.mjs)

**R6.1 pre-commit audit.** The comparison against `df0b1249` found equal chart options, formatted values, and static markup in 16 Dashboard and shared chart cases. Eleven of these cases produced equal SVG results at two sizes. The Dashboard production CSS kept the same selectors and declarations after the tooltip rules moved. TypeScript and both production builds passed. The audit ran 49 existing Node checks and the nine Team composition checks with an offline test loader. It did not repeat manual visual review or run a browser.

**R6.2 integration.** All 12 stages use the R4 results, populations, observation windows, and evaluations. The primary section shows direct official KPIs. The supplementary section shows stage measurements and contextual KPIs. It starts closed for each stage and Snapshot. Closing the section removes its charts. The payment and delivery rate comparisons keep their channel or city scopes. WF2.2 shows the warehouse inspection KPI as context because R4 does not confirm population and episode alignment. WF1.2 omits the duplicate operations median when its registered reading matches the warehouse median. The day 70 check kept the official 22:00 backlog of 148 separate from the closing workload of 188. [Stage presentation](../src/WebApp/src/features/workflow-control/WorkflowAnalyticalRows.tsx) · [Stage mapping](../src/WebApp/src/features/workflow-control/workflow-stage-analytics.ts)

**R6.2 checks.** TypeScript, the production build, and the offline development build passed. Forty Node checks passed in a repeat run that used an explicit list of tests that do not start a server. Three HTTP tests ran on temporary local ports in an earlier run because its filter did not exclude them. Nine Python checks passed. The fixture check compared the aggregate and record files with a fresh extraction. The production assets exclude the mock and its fixtures. An offline check used simulated DOM and renderer interfaces to exercise chart initialization, resize, update, and disposal in both themes. Browser appearance and input remain for manual acceptance. [Workflow presentation checks](../src/WebApp/scripts/tests/workflow-investigation.test.mjs)

**R6.2-R1 refinement.** Each stage starts with its approved primary measurements. The rows identify each measurement as an official KPI or a supplementary stage measure. Payment channels and delivery cities are available in the supplementary section. It also contains contextual KPIs, population details, flow balances, and lifecycle outcomes. Stage cards show the supplied daily stage SLA, applicable data limits, and bottleneck assessments. WF1.5 keeps its optional status and has no SLA. [Stage priority](../src/WebApp/src/features/workflow-control/workflow-primary-metrics.json) · [Stage cards](../src/WebApp/src/features/workflow-control/WorkflowStageTrack.tsx)

**R6.2-R1 checks.** The 12 investigation checks, 13 analytical visualization checks, TypeScript, and the production build passed. The checks verified the result mapping across all nine historical Snapshots and rendered all 12 stages for days 70 and 90. On day 70, picking took a median of 16.83 hours. Of 518 completions, 185 met SLA and 333 were late. The official backlog was 148 at the historical 22:00 observation. The closing workload was 188, with zero overdue at the exclusive midnight cutoff. Day 70 data is available on day 71. The checks did not start a development server or use a browser. [Workflow presentation checks](../src/WebApp/scripts/tests/workflow-investigation.test.mjs)

**R6.2-R3 evaluation alignment.** The offline extractor supplies the [approved stage severity and bottleneck evaluations](WORKFLOW_CONTROL_ROOM.md#3-severity-and-evaluation). It references the evaluated primary results, the stage median and closing overdue observations. The stage cards consume those evaluations. The existing feathered separator uses green for normal, yellow for warning, red for critical and the neutral color for unknown, undefined or inapplicable states. The SLA label, values and optional-stage format stay as in R6.2-R2. Production delivery and evaluation parity remain under [Issue #46](https://github.com/orgpilot-team/OrgPilot/issues/46).

**R6.2-R3 checks.** All aggregate metric results, definitions and populations matched the prior fixture across nine historical Snapshots. The checks confirmed the stage outcomes for days 70 and 90. WF1.2 on day 70 was critical and met the bottleneck rule through its median. WF3.2 on day 90 had 100% completed-case SLA and 113 confirmed overdue active leads. The 12 Python checks, 41 server-free Node checks, TypeScript and the production build passed. Both fixture files matched a fresh extraction. The production assets exclude the development fixture data.

**WC-06 final MVP scope.** The product and Lab analytical rows omit record-level entry points. The product summaries use «وضعیت:» for evaluated metrics. The MVP retains aggregate breakdowns, including channels, cities, and workload balances. Keep the existing R4.3 record contract, mock adapter, and fixtures for potential Post-MVP use. The Drawer, record tables, and their authorization requirements are part of the deferred scope. [Post-MVP supporting records](WORKFLOW_CONTROL_ROOM.md#post-mvp-supporting-records)

**Next checkpoint.** Review `/workflow-control` in Dark Mode and Light Mode. Check the aggregate breakdowns in the supplementary section and the «وضعیت:» labels. Confirm that the analytical rows have no record buttons. Wait for project lead approval before starting WC-07.

#### WC-07 — Local integration and PR readiness

**Accepted on 2026-12-10.** The project lead accepted the manual integration review on `integration/workflow-control-room`. The branch includes the Backend Stage 7 merge at `8c9e745c`. The local Backend image rebuilt successfully. The Backend, Worker, and Report Analysis migrations completed. Backend readiness returned HTTP 200. Authentication worked after the stale Keycloak loopback container was recreated.

- Management Dashboard, Workflow Control Room, and Assistant loaded in the authenticated local environment. Dashboard and Workflow use development mock data.
- Home loaded, but `GET /api/account/decisions` returned HTTP 403. The local database lacks an approved organization version and a completed First Install. This prerequisite also applies on `origin/main`. [First Install](PRODUCT_SETUP.md#5-create-the-initial-organization-and-senior-manager)
- The project lead accepted the known false positive in `production-dashboard.test.mjs` as a non-blocking limitation for this PR. The test flags the valid KPI identifier `K_SAL_PAYFAIL` in the Workflow production bundle. Reassess the test during post-Backend-integration cleanup. [Production bundle test](../src/WebApp/scripts/tests/production-dashboard.test.mjs)

At WC-07's earlier local checkpoint, production API connections remained open. Subsequent authenticated aggregate integration passes the 12-stage, original/restated history and cross-scope browser cases. Temporary development infrastructure cleanup and full system/visual acceptance remain separate. [Workflow dependencies](WORKFLOW_CONTROL_ROOM.md#6-production-dependencies-and-joint-acceptance)

## First-install organization setup

**Implemented — Frontend Stage 2 presentation and Stage 5 Backend integration; Stage 6 acceptance remains partial.** The `/setup` form uses the authoritative bootstrap guard, explicit confirmation and recoverable operation identity. The separate `/accounts` route uses the administrator capability for provisioning. The independent first-install HTTP and authenticated account-provisioning browser checks pass; these do not certify every empty-install Web form/recovery state or visual approval. Use the approved [ADR-0030](Analytics/adrs/0030-configure-organization-kpis-and-management-access.md#first-install-bootstrap-amendment-2026-12-03) and [Product Setup](PRODUCT_SETUP.md#5-create-the-initial-organization-and-senior-manager).

- Stage 2: Design the initial organization and separate first Senior Manager account form, explicit confirmation, validation, pending, success, failure, recoverable interruption and already-initialized states. Follow existing Design System and visual review gates; do not invent production API fields or permissions.
- Stage 5: Connect the reviewed form to the authenticated Backend setup contract, including antiforgery protection, authoritative eligibility and outcomes, and safe resumption of the same confirmed operation where supported. Never persist temporary passwords in browser storage or logs. Do not expose an anonymous setup path or grant management access to the Account Administrator. Disable the one-time setup capability after completion according to the Backend response.
- Stage 6: Verify the complete empty-install browser flow, including administrator sign-in, successful setup, interrupted-operation recovery, denied or repeated setup, and separate Senior Manager sign-in and authorized configuration before analytical snapshots exist. Keep the relevant Backend contract and browser deployment prerequisites explicit. Frontend delivery is not a condition of Backend Stage 5 completion.

## Published Morning Reports

The Classic shell places `/reports` between the Management Dashboard and Workflow Control Room. The page uses the authorized report directory and immutable version reads. The report's calendar day is the morning after its data cutoff. Report selection is independent of the Dashboard reference date. The Persian date picker shows the full month, starts on Saturday, and marks and enables dates with a published report. The header arrows skip dates without a report. The latest published edition opens first. The edition picker appears when a day has multiple versions. The report header shows the edition kind and publication time, with any restatement reason. The API does not provide a numeric edition ordinal. [Published version decision](Analytics/adrs/0003-preserve-published-report-versions.md) · [Chart presentation contract](Analytics/docs/17-chart-presentation-contract.md)

The report document reads the published Persian narrative, findings, indicators, probable causes and confidence, evidence, and data quality issues. It keeps the published chart beside the related finding when the measure, scope and dimension match. Independent chart failures leave report content and exact reported values available. The report directory and edition are re-read after the protected session resumes.

**Validation on 2026-12-14.** All 40 Web contract tests passed, including six report regressions. Type checking passed with the pinned Node type declarations supplied from the local cache, and Vite produced the production bundle. The isolated desktop browser check used controlled API responses to verify navigation, both Persian RTL themes, the monthly calendar and report-day markers, date selection across months, keyboard focus, edition selection, chart placement, session suspension and return, empty and access-denied states, and request failure. Two broader Dashboard tests also fail on the unchanged baseline. Manual product visual approval remains open.

A read-only check of the local Arka database found one published edition for 2026-10-21, with data through 2026-10-20. It came from `workflow-browser-acceptance`. The standard replay had completed baseline drops 0 through 60. The separate browser fixture recorded three runs and published the single report. [Fixture publisher](../src/SchedulerReplay/Acceptance/WorkflowBrowserFixtureChecks.cs#L204) · [Scheduler startup and replay](../src/SchedulerReplay/Program.cs#L34)

## Management Center and Dynamic Dashboard

**Implemented in the tested MVP scope.** `/management` contains advanced Organization and KPI Management behind the authorized Senior Manager configuration capability; scoped personal priority and Target/Warn forms use separate authorized operational commands. The integrated browser checks organization preview/cancellation, priority/threshold confirmation, native registration, SQL preview, disable scheduling and shared line/bar visualization. Actual organization approval, re-enable and D+1 activation are covered by existing deterministic Backend lifecycle checks, not by advancing the browser clock. Shared visualization is an effective-current-day setting; analytical configuration changes follow D+1. Mandatory scoped Assistant operations and advanced Agentic Configuration remain subject to their own approved contracts and coverage. Delegation remains Post-MVP. [Configuration architecture](Analytics/adrs/0030-configure-organization-kpis-and-management-access.md#decision) · [Integration evidence](verification/product-frontend-wiring.md#final-integrated-technical-acceptance--2026-12-11)

Use the [approved Dashboard architecture](Analytics/docs/09-web-application-components.md#role-based-dashboard-ui) for registered KPIs and the [Senior-first sequence](#senior-first-development-sequence) for delivery.

## Integrated product checkpoint — 2026-12-11

The following matrix reconciles the historical plan and presentation approvals above with tested PR #53 head `de66b248cb2aa63d3a9c71b5239cf299fa255299`. It is the current delivery/resume record; it does not retroactively grant visual approval or close an architecture decision.

| Stage | Current status and remaining gate |
|---|---|
| 1 — Foundation | Delivered and merged in PR #11; historical approved baseline preserved. |
| 2 — Shell and product pages | Existing presentation approvals retain their original scope. Assistant, dashboards, Workflow, Home worklist, Management Center and setup/account routes are implemented. Senior Home has [fixture-scope visual approval](#home-integration-checkpoint). Integrated Home, management, setup, and additional KPI visual approval remains open. |
| 3 — Workflow technology/delivery | Accepted aggregate MVP composition and authenticated 12-stage/history integration. Record-level drill-down stays Post-MVP; any renderer change remains subject to review. |
| 4 — Final frontend validation | Open: product visual review in Light/Dark, Persian RTL, supported desktop viewport matrix and outstanding performance/interaction checks. |
| 5 — Backend integration | Tested authenticated model-independent scope passes; no claim of exhaustive UI or arbitrary hierarchy/range support. |
| 6 — Integration testing/optimization | All 12 browser groups in each product run and 28 contract tests in each contract run pass; broader first-install browser recovery, remaining negative/edge states, full product performance, manual visual gates and model-provider acceptance remain open. |

Batch implementation, tests and documentation; use the existing GitHub Actions gates after the batch, inspect independent failures together, and avoid intermediate commits where practical. The [Backend integration record](verification/product-frontend-wiring.md#final-integrated-technical-acceptance--2026-12-11) and [PR review evidence](https://github.com/orgpilot-team/OrgPilot/pull/53#issuecomment-7615313386) identify the tested head, counts and limitations. Resume with the open gates rather than reimplementing passed scenarios. The separate Backend Stage 8 remains the full evaluation/replay gate.

## Backend delivery dependencies

| Frontend capability | Required Backend delivery or decision |
|---|---|
| Role-scoped shell and all production pages | Accepted authentication and credential storage approach, trusted session context, and Access Projection Matrix. [Security and trust](Analytics/docs/04-security-and-trust.md) |
| First-install organization setup | Verified authenticated bootstrap API, authoritative eligibility and recovery contract, and separate Senior Manager configuration authority without analytical snapshots. [Backend Stage 5 work package](BACKEND_DEVELOPMENT_STAGES.md#first-install-bootstrap-delivery) |
| Management Dashboard | Authorized Summary and Trend APIs ([#27](https://github.com/orgpilot-team/OrgPilot/issues/27)), snapshot publication ([#28](https://github.com/orgpilot-team/OrgPilot/issues/28)), configurable organizational levels and recursive aggregate access ([#30](https://github.com/orgpilot-team/OrgPilot/issues/30)), and snapshot-pinned individual workload delivery ([#34](https://github.com/orgpilot-team/OrgPilot/issues/34)). [Dashboard coordination](MANAGEMENT_DASHBOARD.md#3-backend-readiness-and-dependencies) |
| Workflow Control Room | Production aggregate reads. Separate supporting-record authorization is a Post-MVP dependency. [Production requirements](WORKFLOW_CONTROL_ROOM.md#6-production-dependencies-and-joint-acceptance) · [Issue #46](https://github.com/orgpilot-team/OrgPilot/issues/46) · [Backend API](Analytics/docs/10-backend-api-components.md#report-and-dashboard-api) |
| Assistant | Approved conversation, message, and title contracts. Authorized Morning Brief, answer, and evidence delivery. Approved upload and parsing contracts, job status, and recovery. Scope-authorized decision proposals, versioned review commands, duplicate command protection, authoritative confirmation and rejection outcomes, and delivery of revised proposals. Keep Agent Runtime access behind the Backend API. [Runtime flows](Analytics/docs/05-runtime-flows.md) · [Backend API](Analytics/docs/10-backend-api-components.md) · [ISSUE-V3-12](Analytics/docs/08-risks-and-open-issues.md#combined-text-and-document-request-orchestration) · [ISSUE-V3-13](Analytics/docs/08-risks-and-open-issues.md#issue-v3-13) |
| Production charts | Approved versioned OpenAPI artifact and compatibility policy, authorized `ChartSpec` delivery, and the allowlist, limits, numeric display, and validation rules in Doc 17. [Presentation contract](Analytics/docs/17-chart-presentation-contract.md) |

## Post-delivery frontend follow-up

- [ ] After [Backend Stage 8](BACKEND_DEVELOPMENT_STAGES.md#8-full-replay-acceptance-and-evaluation-deployment) and all frontend stages are complete, review integration feedback for report priorities, organization changes, and KPI warning thresholds. Use the approved authority and confirmation decisions in the owning contracts. Deliver mandatory Assistant operations in their applicable stages. [Current evaluation grants](verification/durable-replay-design.md#provisional-command-grants)

Record stage completion with its checkpoint and evidence after its exit gate passes. Keep new decisions in their owning architecture documents and decision register. Documentation changes remain uncommitted until manual user review and approval.
