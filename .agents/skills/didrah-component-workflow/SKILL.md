---
name: didrah-component-workflow
description: >-
  Develop and validate DIDRAH frontend components in src/WebApp. Use for reference
  reconstruction, new reusable components, visual redesign, component-family refinement,
  changes to reusable interactions or animation, and Design System integration or
  visual validation.
---

# DIDRAH component workflow

Read the [frontend instructions](../../../src/WebApp/AGENTS.md) before work in `src/WebApp`. Do only the work in the approved stage. For routine Backend API or authentication integration, follow the feature and API boundaries in [doc 09](../../../docs/Analytics/docs/09-web-application-components.md) and [doc 17](../../../docs/Analytics/docs/17-chart-presentation-contract.md). Map accepted data to the existing typed inputs. Use the design workflow when the task includes component design.

## Product component development

1. Identify the product requirement and the feature that needs the component.
2. Inspect the existing shared and feature-owned components. Check their public interfaces, variants, tokens, and theme adapters.
3. Reuse or extend a suitable component. Add an abstraction only when a concrete requirement needs it.
4. If a new component is necessary, implement it directly in its owning module. Define typed public inputs. Keep component-specific styles and behavior in that module. Keep reusable presentation independent of mock fixtures, Backend transport, and feature business logic.
5. Integrate the component into the target product feature.
6. Validate appearance, behavior, accessibility, and technical correctness in the product context. Apply the interaction and technical checks below.
7. Obtain the applicable product-level approval. Follow the approval and completion rules below.

Use `src/shared/design-system/` for reusable Design System and UI components and `src/shared/visualization/` for reusable visualizations. Keep feature-specific presentation and interaction in the owning feature. In the Dashboard, use `src/features/dashboard/components/` for components that multiple Dashboard views need. Keep role-specific compositions in their role-specific Dashboard directories. Follow the [shared ownership rules](../../../docs/Analytics/docs/09-web-application-components.md#application-shell-and-shared-ownership). Move existing components only when a concrete requirement calls for it.

If the user supplies a reference, identify the component and its applicable states. Examine composition, geometry, typography, spacing, color, gradients, shadows, and lighting. Record what you can see and what you infer. Make an external prototype only if the user requests one. Use approved implementation source for exact rendering values.

## Optional Design System Lab use

The [Design System Lab](../../../docs/Analytics/docs/18-ux-and-design-system.md#design-system-lab) at `/design-system` is optional for routine product work. Product implementation and integration can proceed before any isolated Lab review.

Add or update a Lab specimen only for a specific review requirement, a Design System-wide change that needs isolated validation, or an explicit request from the project lead. Render the canonical component. Use representative fixtures and controls to exercise its public interface, applicable variants, states, and interactions in both themes. Keep specimens, fixtures, and controls in the Lab. Keep reusable production behavior in its owning module. Shared modules must never import Lab code.

## Interaction and animation

Reuse the existing animation code. Use ECharts and the shared chart motion code for charts. Use Motion when it helps UI interactions and transitions. Preserve keyboard access, visible focus, and reduced motion. Apply chart redraw limits only where the frontend instructions specify them.

## Technical validation

Use the [component acceptance checklist](references/component-checklist.md). Select checks for the paths and behaviors that changed. Follow the desktop scope, theme, Persian RTL, Dastkhat, and accessibility rules in the frontend instructions. For component code changes, run `npm run typecheck` from `src/WebApp`. Run `npm run build` when changes can affect the production build or when the stage requires it.

For complex visualizations, check applicable data updates, numeric and tooltip accuracy, synchronization, resource disposal, failure isolation, idle behavior, and redraw rates. Measure CPU and GPU use when relevant and measurable. Reserve performance benchmarks for changes that can affect performance.

Use targeted automated browser checks where they verify behavior. Capture screenshots only if the user requests them or if they help explain a specific visual issue. Avoid extensive screenshot matrices and pixel comparisons.

## Approval and completion

Give the user the product route and the steps to exercise the applicable states. If the review needs a Lab specimen, also give the Lab route and review steps. Report the changed paths, public interface changes, technical validation results, and known issues. If you generate review artifacts, give their absolute paths.

The user does the manual visual review in the product context and gives visual approval. Ask for that approval at the applicable gate and wait for it. After each implementation stage receives the required approval and passes its technical checks, make a dedicated Git commit with a message that identifies the work. Include only changes for that stage. Start a subsequent stage only when the user authorizes it.

## Approved chart examples

Use [SalesTrendChart](../../../src/WebApp/src/shared/visualization/charts/SalesTrendChart.tsx) and [BranchSalesChart](../../../src/WebApp/src/shared/visualization/charts/BranchSalesChart.tsx) as examples of typed dynamic inputs and Dark Mode luminous variants. Reuse the [chart host](../../../src/WebApp/src/shared/visualization/charts/ChartHost.tsx) and [shared sales chart presentation](../../../src/WebApp/src/shared/visualization/charts/SalesChartPresentation.tsx) where applicable. Use the [trend recipe](../../../src/WebApp/src/shared/visualization/charts/luminous-sales-trend.ts) and [branch recipe](../../../src/WebApp/src/shared/visualization/charts/luminous-branch-sales.ts) for exact rendering values.

Preserve the [shared animation clock](../../../src/WebApp/src/shared/visualization/charts/chart-motion.ts), the default 30 FPS redraw budget, exact final values, reduced motion, failure isolation, and zero continuous redraws at idle. Keep intermediate animation values in the renderer. Follow [sales chart motion](../../../src/WebApp/src/shared/visualization/charts/SalesChartMotion.tsx) for the approved timing. The trend entrance takes 900 ms. The branch entrance takes 700 ms after a 120 ms delay. The stagger spans 90 ms across multiple branch items. Compatible data transitions take 450 ms. Keep these settings specific to the approved charts.
