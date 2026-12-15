# 18. UX and Design System specification

## Scope and authority

The OrgPilot Design System defines the visual language and interaction rules for the DIDRAH Web Application. These rules apply to Classic Mode and future Modern Mode. Use Doc 09 for application and component ownership, Doc 17 for data and chart contracts, and the frontend roadmap for stage status and approval evidence. [Web Application architecture](09-web-application-components.md) · [Chart presentation contract](17-chart-presentation-contract.md) · [Design System checkpoints](../../FRONTEND_DEVELOPMENT_STAGES.md#design-system-checkpoints)

## Visual direction

Use the Deep Dark visual identity with near-black and navy surfaces, electric blue and cyan accents, rounded geometry, and controlled gradients and glow. Use clear hierarchy and limited visual effects. Keep Light Mode functional with a blue-gray canvas, clear surface edges, restrained shadows, and readable contrast. Use references for visual treatment. Product requirements govern navigation, information structure, and workflows.

### Soft Glass controls

The approved Soft Glass treatment covers Button, Input, `Input.TextArea`, InputNumber, Select, and the Select dropdown in both themes. Use restrained tint, borders, and inset highlights to define control surfaces. Distinguish primary, secondary, text, and destructive actions. Preserve visible focus, validation edges and associated messages, clear disabled and loading states, and forced-color support. Use left-to-right editing and right alignment for tracking codes and numbers. Keep effects lightweight with CSS paint and short transitions. Avoid unnecessary blur and `backdrop-filter`. [Ant Design adapter](../../../src/WebApp/src/shared/design-system/theme/ant-theme.ts) · [Soft Glass stylesheet](../../../src/WebApp/src/shared/design-system/theme/ant-controls.css) · [Approval record](../../FRONTEND_DEVELOPMENT_STAGES.md#design-system-checkpoints)

Use the shared control edge and focus treatment for selection controls. Show selection with an explicit mark, thumb position, or inset edge. Use a solid base, subtle tint, and short shadow for overlays. Align numeric table values and preserve the precision supplied for display. Show feedback status in words. Show the KPI value and its unit. Identify the period when a comparison is shown. Connect insight content to an authorized action when available. [Selection and overlay styles](../../../src/WebApp/src/shared/design-system/theme/ant-selection-overlays.css) · [Data and feedback styles](../../../src/WebApp/src/shared/design-system/theme/ant-data-feedback.css)

## Design Tokens and themes

Keep primitive values and a typed set of semantic roles for Dark and Light Mode. Use semantic roles for canvas, surfaces, borders, focus, brand, text, and status. Keep shared typography, spacing, radii, control height, and overlay elevation in the shared tokens. Add global tokens for Design System-wide rules. Keep component-specific colors, gradients, shadows, and geometry with the component. Use the source files for exact values. [Token modules](../../../src/WebApp/src/shared/design-system/tokens/)

The shared provider applies the theme to the document root. The CSS and Ant Design adapters translate the same tokens to their consumers. Renderer adapters translate semantic roles to their own configuration. Keep renderer-specific configuration outside API contracts. Ant Design supplies component behavior and structure. The Design System supplies visual styling. [Theme provider](../../../src/WebApp/src/shared/design-system/theme/DidrahThemeProvider.tsx) · [CSS adapter](../../../src/WebApp/src/shared/design-system/theme/css-variables.ts) · [Ant Design adapter](../../../src/WebApp/src/shared/design-system/theme/ant-theme.ts) · [Chart theme adapter](../../../src/WebApp/src/shared/visualization/charts/chart-theme.ts)

### Browser theme preference

Dark Mode is the default. Store only the selected Dark or Light theme in `localStorage` for this preference. If no valid preference can be read, start in Dark Mode. Theme switching must continue to work when browser storage is unavailable. This approval applies to the theme preference. Follow Doc 04 for credentials and restricted data. [Theme provider](../../../src/WebApp/src/shared/design-system/theme/DidrahThemeProvider.tsx) · [Security and trust](04-security-and-trust.md)

## Persian RTL and typography

Use Persian and RTL at the application root and in Ant Design. Use the approved Dastkhat Variable v1.220 typeface through named roles for headings, body text, controls, tables, captions, KPIs, and technical text. Use regular body text, medium action and label text, and semibold primary headings and KPI values. Use the local font and the approved fallback stack. Required fonts and icons must be available at build time. [HTML entry](../../../src/WebApp/index.html) · [Application providers](../../../src/WebApp/src/app/AppProviders.tsx) · [Typography roles](../../../src/WebApp/src/shared/design-system/tokens/typography.ts) · [Font loading](../../../src/WebApp/src/shared/design-system/styles/fonts.css) · [Font notice](../../../src/WebApp/public/licenses/dastkhat/NOTICE.txt)

Use bidirectional isolation for mixed Persian and Latin content, formatted numbers, and codes as needed. Technical identifiers, query IDs, code, and URLs can remain left-to-right within isolated regions. Preserve authorized numeric values and use the formatting rules in Doc 17. Extend the typography roles or scale only when a product requirement calls for the change. [Chart presentation contract](17-chart-presentation-contract.md) · [Frontend instructions](../../../src/WebApp/AGENTS.md)

## Component consistency

Use the shared theme, surface, focus, and state patterns in both modes. Use text or another non-color cue to distinguish loading, empty, success, warning, error, forbidden, and unavailable states as applicable. Shared components must work outside the Lab with caller-supplied inputs. Keep product behavior in the owning feature. [Component ownership](09-web-application-components.md#application-shell-and-shared-ownership) · [Panel and section header](../../../src/WebApp/src/shared/design-system/patterns/Panel.tsx) · [PanelState](../../../src/WebApp/src/shared/design-system/patterns/PanelState.tsx)

Use `--didrah-radius-panel` for standard panel surfaces. Use the shared scrollbar style for scrollable regions such as navigation, history, and transcripts. [Shared scrollbar styles](../../../src/WebApp/src/shared/design-system/styles/globals.css)

Render Ant Design overlays under the application providers. Use `App.useApp()` for programmatic dialogs, messages, and notifications so they use the active theme and Persian locale. [Application providers](../../../src/WebApp/src/app/AppProviders.tsx)

### Approved shared UI patterns

| Pattern | Durable design and interaction rules |
|---|---|
| Welcome profile | Show the manager's name, avatar or fallback, and Persian calendar date in the Tehran time zone. Make both theme controls operable with the keyboard and expose the selected theme. [WelcomeProfileCard](../../../src/WebApp/src/shared/design-system/patterns/WelcomeProfileCard.tsx) |
| Conversation history | Keep conversation history distinct from primary application navigation. Show labeled groups, local title search, and explicit empty and no-result states. Return focus when search closes. Keep the selected-row detail aligned during scrolling and resize. [NavigationHistorySidebar](../../../src/WebApp/src/shared/design-system/patterns/NavigationHistorySidebar.tsx) |
| Chat composer | Use an independent Persian RTL form. Support draft editing, attachments, Send, and Stop. Plain Enter sends when allowed, Shift+Enter adds a line break, and input method composition must not send. Announce processing and preserve focus after actions. Use a defined edge and reduced glow in Light Mode. [LuminousChatComposer](../../../src/WebApp/src/shared/design-system/patterns/LuminousChatComposer.tsx) |
| Alert | Use a neutral glass surface with shaped blue edges that keep their geometry as the alert expands. Use a semantic icon and accessible status name. Keep the main message visible and put optional details behind a keyboard-operable disclosure. [Shared Alert](../../../src/WebApp/src/shared/design-system/patterns/Alert.tsx) |
| Decision Card | Use neutral raised glass, a restrained blue edge and glow, and the standard panel radius. Keep the title, status, scope, and recommended action visible. Show impact, confidence, and risk when supplied. Disclose execution details, evidence, and alternatives on request. Omit unavailable optional values. [DecisionCard](../../../src/WebApp/src/shared/design-system/patterns/DecisionCard.tsx) |
| Primary navigation | Use a named Persian RTL navigation landmark with keyboard-operable actions. Show the current item in both themes and in forced colors. Follow the Shell rules below. [PrimaryNavigationMenu](../../../src/WebApp/src/shared/design-system/patterns/PrimaryNavigationMenu.tsx) |

### Approved Application Shell design

Place Primary Navigation on the right with its selected-row cutout facing left. Conversation History is an expandable view inside the global Assistant panel, not a permanent application column. Keep the interactions of the two patterns separate. [Primary Navigation styles](../../../src/WebApp/src/shared/design-system/patterns/primary-navigation-menu.css) · [Conversation History styles](../../../src/WebApp/src/shared/design-system/patterns/navigation-history-sidebar.css)

Open the product Primary Navigation expanded by default. Use the footer control to collapse it to an icon rail or reopen it. In the collapsed variant, show icons with accessible names. Omit custom and native browser tooltips in both variants (AS-D04). Keep keyboard operation, visible focus, and the current-item indicator. Use short transitions and respect reduced motion (AS-D11). [Application Shell](../../../src/WebApp/src/app/shell/ApplicationShell.tsx)

Place the Dark and Light controls below the DIDRAH brand heading in expanded Primary Navigation and use the shared theme provider and browser preference policy. Order the main entries as Home, Management Dashboard, Workflow Control Room, and Reports, subject to route capabilities. Keep Assistant, first-install setup, and account provisioning out of Primary Navigation. The footer gear opens Settings with only the authorized Management Center, setup, and account routes plus Sign out. The Shell has no global application header. Breadcrumbs remain outside the Shell scope (AS-D08). [Browser theme preference](#browser-theme-preference) · [Shell and page header ownership](09-web-application-components.md#application-shell-and-shared-ownership)

#### Current Assistant panel redesign — 2026-12-15

The approved redesign replaces the standalone Assistant page with one global panel. Closed state shows the approved cloud persona at the physical left edge, around one third down the viewport. Keep its exact cloud path, teal gradient, black oval eyes, bounded mouse tracking, gentle float and blink, processing and ready states, and reduced-motion behavior in the source component. The Assistant entry is capability-gated and is not a primary-navigation item. [Persona component](../../../src/WebApp/src/features/assistant/AssistantPersona.tsx) · [Persona styles](../../../src/WebApp/src/features/assistant/assistant-persona.css)

The panel opens docked at 400px, with a 320px minimum. Docked mode occupies the left side of the Shell and pushes the active page while retaining at least 600px for page content. Unpinning makes the panel draggable and resizable above the usable page; keep it within the viewport. Pinning returns it to the left dock. Crossing about 65% of available Shell width enters Modal with hysteresis; direct maximize uses the same modal presentation. Modal blocks background interaction, traps keyboard focus, closes with Escape, and restores focus and the previous docked or floating mode. Support pointer and keyboard resizing. Presentation changes must preserve the open conversation state.

Put History and New Conversation on the physical right of the panel header, and Pin, Maximize/Restore, and Close on the physical left. History expands over the conversation area inside the panel and does not reserve permanent width. Keep the selected conversation, current draft, pending job observation, and host route state available as the user navigates product pages. Do not store conversation data in `localStorage`.

Use a rounded, inset Shell surface. Use the canvas token for the panel base in Dark Mode and the base surface token in Light Mode. Keep the surrounding Shell surface distinct and visible in panel gaps, menu corners, and the selected-row cutout. Use subtle panel elevation in both themes. Use the source files for exact rendering values. [Shell stylesheet](../../../src/WebApp/src/app/shell/application-shell.css) · [Lab reference](../../../src/WebApp/src/app/design-system-lab/primary-navigation-specimen.css)

### Conversational Assistant design

#### Entry and history

Show the new-conversation entry and suggested questions in the panel when no conversation is selected. Do not show the Morning Brief or a general report-version selector in the chat entry. Keep report-version selection inside a limited document-analysis disclosure, and require a validated report from the current authorized scope and snapshot before upload. Open the selected conversation when the capability-guarded `/assistant` compatibility route includes a supported conversation context; otherwise opening the panel must not rewrite the host route.

Use `NavigationHistorySidebar` to reopen authorized conversations and start a new one. Keep conversation titles in RTL and truncate long titles. Preserve existing Backend history ownership and avoid adding rename or deletion behavior without its approved production contract. Keep history disclosure within the Assistant panel. [Shared history pattern](#approved-shared-ui-patterns) · [Conversation lifecycle](09-web-application-components.md#assistant-conversations)

#### Composer and execution feedback

Use `LuminousChatComposer`. Support multiple attachments, drag and drop, attachment details, and removal before submission. Provide a keyboard-operable way to select files. Preserve the draft and attachments after a recoverable submission failure. Distinguish upload, parsing, validation, and failure where the submission flow reports them. Show progress only when the Backend supports it. [Execution boundary](09-web-application-components.md#assistant-execution)

#### Evidence and decision review

Show validated answer text, relevant summaries, recommendations, tables, and charts when appropriate. Keep material limitations visible. Let the manager expand authorized evidence details. Preserve the link from numerical claims to recorded query references. Show the source, scope, time range, snapshot, and version when supplied. Keep raw SQL, internal prompts, and private model reasoning out of the Assistant UI. Use existing charts for compatible data. A chart failure must leave valid text, tables, and other evidence available. [Visualization architecture](09-web-application-components.md#visualization-architecture)

Open the active Decision Card above the message editor in `DecisionComposer`, outside the transcript. Center the card at 95% of the Composer width with no gap. Use one continuous luminous border and glow around the joined surface. At the join, use a thin, tapered neon blue separator with less emphasis than the conversation header divider. Restore the standalone Composer surface when the card closes. Use the shared design in Dark and Light Mode. [Connected surface styles](../../../src/WebApp/src/shared/design-system/patterns/decision-composer.css)

Provide Confirm, Request Revision (`اصلاح تصمیم`), and Reject. Require a final confirmation dialog that shows the affected scope and proposed changes. Prevent duplicate confirmation and use a separate confirmation for rejection. Close the active card when the review completes. For revision, close the card, attach a removable decision context reference, and focus the editor. Preserve draft text and file attachments so the manager can enter revision instructions. Open a revised proposal in the same review area for a new review. [Revision context ownership](09-web-application-components.md#shared-presentation-components)

Keep prior versions and recorded outcomes available when authorized. Distinguish a proposal, confirmation, organizational execution, and effect evaluation. Show an outcome as recorded only after the Backend confirms it. [Decision and Follow-Up](10-backend-api-components.md#decision-and-follow-up) · [Revision flow](05-runtime-flows.md#interactive-question-and-manager-decision-flow)

#### Assistant desktop layout

Keep Primary Navigation on the right and the page in the center. In docked Assistant mode, add the panel at the physical left and let the page reflow to the remaining width. In floating mode, allow the page beneath it to remain usable. Use consistent gaps, shared surfaces, and standard panel radii. Keep both Dark and Light themes functional.

Keep the Assistant title and controls in an opaque panel header above the conversation scroll region. Center responsive conversation content within the available panel width. Align the header, transcript, and Composer to the content column. Align manager messages to the RTL start edge in content-sized bubbles. Let analytical responses use the content width.

Give history and transcript separate scroll regions. Keep expanded decision details usable with internal scrolling as needed. Resize charts to the content width and keep horizontal table scrolling inside the table region. Preserve keyboard operation and visible focus. Follow the shared Persian RTL, typography, and reduced-motion rules. [Desktop scope](#accessibility-and-desktop-scope) · [Assistant review sizes](../../FRONTEND_DEVELOPMENT_STAGES.md#ca-d09--responsive-layout)

## Information and visualization design

- **Information Visualization.** Use clear visual patterns to show what happened in the authorized data.
- **Visual Storytelling.** Use sequence and emphasis to show why validated facts matter and what evidence supports them.
- **Actionable Dashboard.** Connect validated insights to the authorized actions and follow-up available to the user.
- **Organizational Explorer.** Show direct performance first. Show authorized subordinate entries and load their analytical data when the manager opens a layer. Keep the selected reference date and applicable analysis context as the manager moves through the hierarchy. Use the same Explorer interaction for authorized child types in the Unit composition. Show an empty Explorer when an intermediate scope has no visible children. [Dashboard architecture](09-web-application-components.md#role-based-dashboard-ui) · [Scope and retrieval](../../MANAGEMENT_DASHBOARD.md#1-scope-access-and-retrieval)

- **ECharts.** Apply the chart theme and safe text formatting. Give each chart an accessible name and a text or tabular alternative when needed. If a renderer fails, isolate the affected chart and show its unavailable state. Keep validated content, accessible data tables, and unaffected peer charts available. [Chart presentation contract](17-chart-presentation-contract.md) · [Shared chart presentation](../../../src/WebApp/src/shared/visualization/charts/SalesChartPresentation.tsx)
- **Sales charts.** The approved Dark Mode luminous variants use edge lighting and local styling for trend strokes or horizontal bars. Keep Light Mode and the default variants static. Use the shared source for exact geometry and visual values. [Trend recipe](../../../src/WebApp/src/shared/visualization/charts/line-chart-option.ts) · [Branch recipe](../../../src/WebApp/src/shared/visualization/charts/luminous-branch-sales.ts)
- **Workflow and 2D infographics.** Preserve Backend-supplied workflow meaning and evidence. Provide an accessible alternative. Keep CSS and SVG labels safe for untrusted data. The Lab uses React Flow as a specimen. The production renderer remains open. [Workflow architecture](09-web-application-components.md#workflow-control-room-ui)
- **Future 3D scenes.** Use the shared visual language and a complete Classic fallback. Keep required content and actions available. [Modern Mode](09-web-application-components.md#modern-mode)

### Workflow Control Room interaction

Keep the process central to the experience. Use Workflow Overview, Process Exploration, and Stage Investigation to navigate aggregate analytical information in Level 1. Preserve the existing overview and investigation structure where it supports that interaction. Level 2 opens only the authorized supporting records of the selected analytical metric. Exclude a third-level record-detail page and AI-generated narrative beside analytical rows. Offer the Assistant handoff as an explicit action with authorized context. [Approved presentation and delivery gates](../../FRONTEND_DEVELOPMENT_STAGES.md#wc-062--investigation-and-analytical-rows) · [Supporting-record access requirement](../../WORKFLOW_CONTROL_ROOM.md#5-shared-data-contract-and-drill-down)

Use Classic Mode for the initial production presentation. Use the existing Design System in Persian RTL and support both themes. Keep each level focused on the manager's task. Identify bottlenecks with explicit status cues and provide an accessible alternative to the process visualization. Follow the shared [rendering and motion](#rendering-and-motion) and [accessibility](#accessibility-and-desktop-scope) rules.

## Rendering and motion

Use motion to communicate state, relationships, focus, or hierarchy. Keep motion finite and purposeful. Stop nonessential animation when content is hidden. Preserve focus and provide reduced-motion alternatives. Use cues other than motion for status and changes. Dispose of renderer resources when they are no longer required. [Quality attributes](07-quality-attributes.md) · [Component workflow](../../../.agents/skills/didrah-component-workflow/SKILL.md)

### Luminous chart motion

The approved default budget is **30 scheduled redraws per second per chart during motion** for the luminous variants of the existing Sales Trend and Branch Sales charts in Classic Mode. Both charts stop continuous redraws at idle. The Lab supplies a Native comparison. This budget applies only to these two luminous charts. Product-wide numeric performance budgets remain open. [Chart motion clock](../../../src/WebApp/src/shared/visualization/charts/chart-motion.ts) · [Risks and open issues](08-risks-and-open-issues.md#open-decisions)

Animate renderer geometry for compatible updates only. Apply structural changes directly. Keep tooltips and tables on accepted values throughout motion. Paint the exact final state. Apply accepted values directly for reduced motion or disabled animation. Settle to the accepted values if the page becomes hidden. Use the chart motion source for exact timings and conditions. [Sales chart motion](../../../src/WebApp/src/shared/visualization/charts/SalesChartMotion.tsx) · [Chart presentation contract](17-chart-presentation-contract.md)

## Accessibility and desktop scope

Support keyboard navigation and operation, visible focus, meaningful accessible names and descriptions, sufficient contrast, non-color status cues, scalable text, accessible validation messages, and alternatives for charts and workflow graphics. Formal WCAG conformance remains deferred. [Quality gates](07-quality-attributes.md) · [Risks and open issues](08-risks-and-open-issues.md#open-decisions)

The Web Application is desktop-only. Layouts must adapt when the user resizes a supported desktop viewport. Keep authorized information, actions, keyboard access, and focus available. Mobile and tablet layouts and validation are out of scope. The product-wide desktop viewport matrix remains open. [Risks and open issues](08-risks-and-open-issues.md#open-decisions)

## Design System Lab

Validate component visuals and interactions in the product feature. Use the component checklist for applicable themes, states, accessibility, and desktop sizes. [Component workflow](../../../.agents/skills/didrah-component-workflow/SKILL.md) · [Acceptance checklist](../../../.agents/skills/didrah-component-workflow/references/component-checklist.md)

The development-only Lab at `/design-system` is optional for routine product work. It supports Design System exploration, isolated demonstrations, shared visual and interaction review, theme comparison, and targeted renderer investigations. It also supports requested visual experiments, benchmarks, and isolated debugging. Its section index supports review. Chart and Workflow examples load on demand. [Lab source](../../../src/WebApp/src/app/design-system-lab/DesignSystemLab.tsx)

When a Lab specimen is needed, render the canonical component. Keep product data and reusable component behavior in their owning modules. [Lab ownership](09-web-application-components.md#application-shell-and-shared-ownership) · [When to use the Lab](../../../.agents/skills/didrah-component-workflow/SKILL.md#optional-design-system-lab-use)

## Future design decisions

Further Light Mode refinements and detailed designs for new component families need approval. Extensions to global tokens and general motion presets remain open. Modern scene styling and asset guidance remain deferred. [Risks and open issues](08-risks-and-open-issues.md#open-decisions) · [Frontend roadmap](../../FRONTEND_DEVELOPMENT_STAGES.md)
