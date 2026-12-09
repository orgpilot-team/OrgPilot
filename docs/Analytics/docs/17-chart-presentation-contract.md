# 17. Chart Presentation Contract

This document defines the internal contract used to present deterministic charts in reports, chat answers, dashboards, and workflow views. It does not change the formal brief or QA output schemas.

Status: **Accepted for implementation**.

## 1. Scope

The chart presentation path has four parts:

1. A trusted product component obtains pinned report evidence or a validated bounded query result.
2. The Shared Chart Presentation Library creates and validates a library-neutral `ChartSpec`.
3. Report and Dashboard API returns an authorized internal `PresentationResponse`.
4. The Web Application maps `ChartSpec` to an ECharts option and renders it.

The Shared Chart Presentation Library is shared .NET code. It is not a Product Component, bounded context, process, service, store, authorization boundary, or source of business data.

## 2. Contract types

### ChartIntent

`ChartIntent` is an optional structured request for a chart. A fixed handler can create it from an explicit UI request. The Agent Runtime can also propose it as part of a candidate. A proposed intent is untrusted until Output Validator accepts it.

`ChartIntent` contains only:

- Requested chart type from an allowlist
- KPI or approved measure reference
- Time range
- Grouping or breakdown
- Optional comparison or target request

`ChartIntent` does not contain authoritative chart values, SQL, ECharts options, colors, fonts, or authorization data. It cannot widen the pinned scope.

### ChartSpec

`ChartSpec` is an immutable, versioned, rendering-library-neutral presentation record. It is built only from pinned report evidence or a validated bounded query result.

| Field | Rule |
|---|---|
| `schema_version` | Identifies the internal chart contract version. |
| `chart_id` | Stable identifier inside one source version. It does not grant access. |
| `source_kind` | Identifies report, answer, dashboard, or workflow presentation. |
| `source_id` | Identifies the related report, answer, or read result. |
| `source_version` | Pins the immutable source version. |
| `scope_ref` | References the authorized manager scope. |
| `snapshot_id` | Pins the business-data snapshot when applicable. |
| `type` | Uses an approved chart-type allowlist. |
| `title_fa` | Supplies the Persian chart title. It contains no new factual claim. |
| `unit` | Uses the approved KPI or measure unit. |
| `categories` | Supplies ordered category labels when the chart uses categories. |
| `series` | Supplies ordered series with approved points and source references. |
| `target_line` | Supplies an optional approved target or threshold reference and value. |
| `empty_state_fa` | Supplies an explicit Persian unavailable or empty state. |

Every series point is derived from an approved value. Every series carries applicable evidence references, including `query_id`. Missing values remain `null`; the builder does not replace them with zero or interpolate them.

`ChartSpec` does not contain an ECharts option. It does not contain executable JavaScript, a SQL statement, HTML, a model prompt, raw unrestricted rows, or visual theme values.

### PresentationResponse

`PresentationResponse` is an internal Backend API DTO for the Web Application.

It contains:

- One authorized validated content object
- `content_type` for report, answer, dashboard, or workflow content
- Content version and status
- Zero or more authorized `ChartSpec` values
- Explicit unavailable, incomplete, forbidden, or failed state when applicable

The content object remains the source of report or answer text. A chart does not add a new business claim. The response is not written to `OUTPUT_DIR`.

Chart capability is mandatory for the product. A specific response can contain zero charts when no chart is requested, the result shape is incompatible, or chart construction or rendering fails. Validated content remains available.

The exact versioned JSON wire schema for `PresentationResponse`, `ChartSpec`, series, points, targets, states, and lineage must be published through the Backend OpenAPI contract before production frontend integration. This document defines semantic authority. OpenAPI defines exact wire names, required fields, nullability, formats, enumerations, and compatibility metadata.

## 3. Shared Chart Presentation Library boundary

The shared library provides:

- Immutable `ChartIntent`, `ChartSpec`, series, point, axis, target-line, and `PresentationResponse` contract types
- Deterministic `ChartSpec` construction from approved typed input
- Contract validation
- Stable ordering
- Versioned JSON serialization
- Chart-type and result-shape compatibility checks

The shared library must not:

- Access PostgreSQL or the Protected File Archive
- Execute SQL or call Query Gateway
- Calculate a KPI or business aggregation
- Authorize a user or interpret a scope grant
- Create, claim, or update a job
- Call a language model
- Publish or export a report
- Contain React or ECharts code
- Select colors, fonts, spacing, or responsive layout

The physical library location is accepted in [ADR-0028 Stage 7 amendment (D01)](../adrs/0028-use-echarts-and-internal-chart-contract.md#stage-7-amendment-2026-12-08): `src/shared-dotnet/ChartPresentation/OrgPilot.ChartPresentation.csproj`, with `Contracts/`, `Building/`, `Validation/` and `Serialization/`. The library remains a build-time dependency of Backend API and Background Worker, not a C4 component or a Frontend dependency.

## 4. Scheduled report chart flow

Report Evidence Builder applies a versioned report chart policy to the pinned manager evidence. It uses the Shared Chart Presentation Library to create zero or more `ChartSpec` records. It stores each record with the report candidate, snapshot, manager scope, query lineage, chart-policy version, and chart-contract version.

Output Validator validates the report candidate and its evidence. Publisher creates an immutable report version. The report-linked chart records remain internal and are associated with the same report version. A restatement creates new chart records and does not mutate the prior version.

When the Web Application requests a published report, Report and Dashboard API rechecks audience, purpose, and scope. It reads the report and only the chart records for that exact report version. It returns them in a `PresentationResponse`.

Submission Exporter reads only the formal validated brief payload. It excludes all chart-presentation fields.

## 5. Interactive answer chart flow

The manager can request a chart, for example monthly sales grouped by week. The authorized interactive path obtains a bounded result through Evidence Service and Query Gateway. The persisted result carries `query_id`, scope, snapshot, result hash, and ordered typed values.

The Agent Runtime can produce an answer candidate and an optional `ChartIntent`. It cannot produce authoritative chart values. Output Validator checks the answer, evidence references, scope, and intent.

For a validated answer, Report and Dashboard API gives the validated intent and bounded query result to the Shared Chart Presentation Library. The library creates a deterministic `ChartSpec`. The API stores it with the answer version and returns the answer and chart in a `PresentationResponse`.

If no chart is requested or the result shape does not support the requested chart, the response contains no chart or an explicit chart-unavailable state. The validated text answer remains available.

## 6. Web rendering boundary

The Web Application maps `ChartSpec` to an ECharts option. The mapping owns:

- Persian and RTL labels
- Visual theme, typography, and colors
- Tooltip and legend behavior
- Responsive layout
- Keyboard and screen-reader support
- Loading, empty, unavailable, and error states
- ECharts initialization, update, resize, failure isolation, and disposal

The mapping must preserve point order, values, units, target values, and evidence identity. It must not calculate, regroup, interpolate, or correct business data.

The mapping must not round an authoritative KPI. **Accepted 2026-12-08 (D07):** keep the exact authoritative numeric value, unit, display precision and optional formatted display text distinct. Preserve null as null. Do not recalculate, aggregate, interpolate or round KPI data in the browser. Where JavaScript numeric precision cannot represent the exact value, preserve a lossless representation for authoritative display and evidence; any numeric renderer conversion is presentation-only and must not silently change business meaning. Verify large integers, money and decimal fractions against the actual wire representation. If faithful rendering is impossible, use an explicit chart-unavailable state and retain exact validated content. Exact JSON field names, decimal encoding and formatting metadata belong to the OpenAPI schema delivered in Stage 7.

### Shared visualization configuration

Use one setting per additional KPI. The authorized Senior Manager manages it in Management Center. Supply a default compatible with the KPI's semantics and result structure. Use renderer-neutral metadata and restrict selection to compatible supported patterns. Use the initial accepted allowlist and compatible result-shape policy in §12. The Design System and reusable components own styling.

The setting does not accept arbitrary ECharts options, scripts, custom styles, layout placement, or per-manager or composition-specific overrides. Personal visualization settings are outside the initial MVP. [Management Center](09-web-application-components.md#management-center-ui)

## 7. Security and validation

The following checks are required before delivery:

- The requesting principal can read the source report or answer.
- `scope_ref` matches the authorized request scope.
- `source_version` and `snapshot_id` match the validated content.
- Every point maps to approved query lineage or pinned report evidence.
- The chart type is allowed for the result shape.
- Point and series limits are applied.
- Labels and text are treated as data and cannot execute code.
- The response contains no cross-scope series or unrestricted raw rows.
- The OpenAPI response version is supported by the Web Application.
- The response envelope, validated content, version and scope context pass runtime validation before data enters a cache or renderer; each chart passes independent validation before it is accepted.

The browser is not an authorization boundary. Hidden series, disabled controls, or frontend filters do not replace Backend authorization.

**Accepted 2026-12-08 (D07):** reject the entire response if its envelope, validated content or authorization/scope context is invalid or incompatible; withhold unauthorized data. If only an independently separable chart fails schema or semantic checks, is unsupported, oversized or cannot render, isolate that chart with an explicit unavailable state. Preserve valid content and other independently valid charts. Do not cache or render the rejected chart. A missing value stays null and an unsupported chart type is not converted to another type. Browser validation does not replace Backend validation or authorization.

## 8. Submission separation

The formal Submission contract remains unchanged:

```text
briefs/day_XXX/<manager_id>.json
qa/<question_id>.json
```

`brief_schema.json` and `qa_answer_schema.json` remain the field-level authorities for these files. `ChartIntent`, `ChartSpec`, `PresentationResponse`, and ECharts options are internal fields and are never Submission fields.

## 9. Failure and determinism

The same pinned input, validated intent, chart-policy version, and chart-contract version must produce the same `ChartSpec`. Stable ordering is mandatory. Host time, randomness, model text, and browser state cannot change chart values.

A chart construction or rendering failure does not change the canonical report or validated answer. The product returns the validated content and an explicit chart-unavailable state. A chart failure does not block formal Submission export.

## 10. Ownership summary

| Owner | Responsibility |
|---|---|
| Report Evidence Builder | Create and store report-linked `ChartSpec` records from pinned evidence. |
| Report and Dashboard API | Recheck access, deliver stored report charts, and create interactive charts from validated bounded results. |
| Shared Chart Presentation Library | Supply one deterministic internal contract, builder, validator, and serializer. |
| Web Application | Map `ChartSpec` to ECharts and render the chart. |
| Submission Exporter | Export only formal brief and QA fields. |
| Agent Runtime | Produce a candidate answer and optional `ChartIntent`; never produce authoritative chart values. |

## 11. OpenAPI wire contract and TypeScript generation

The Backend owns one versioned OpenAPI contract for Web Application requests and responses. The contract includes `PresentationResponse` and every nested chart type that crosses the HTTP boundary.

Frontend TypeScript request and response types are generated from that contract. Do not maintain an independent handwritten TypeScript copy of `ChartIntent`, `ChartSpec`, `PresentationResponse`, series, point, target, or response-state wire types.

Static TypeScript types do not validate network data. The Web Application must use runtime validation derived from the same accepted machine-readable contract before a Presentation response enters scope-sensitive cache or rendering code. The exact generator and validation library are implementation decisions. They must not create a second contract authority.

The Shared Chart Presentation Library remains the semantic and deterministic construction authority for Backend and Worker code. The OpenAPI artifact is the exact Web wire authority. Contract tests must prove that serialized .NET responses conform to the published OpenAPI schema.

Renderer-neutral generated types must not import React, Ant Design, Motion, ECharts, React Flow, or a future 3D renderer. ECharts-specific types begin only at the frontend mapper boundary.

A build or CI check must detect a changed Backend wire contract that has not produced the corresponding generated frontend artifacts and contract tests.

**Accepted 2026-12-08 (D02).** Extend the existing Backend-generated `web-v1` document (current `info.version` is `1.0.0`) exposed for contract generation at `/openapi/web-v1.json`. The checked-in generated artifact remains `src/WebApp/src/shared/api/web-v1.openapi.json`. Extend the existing Node.js generator at `src/WebApp/scripts/account-contract.mjs` and the drift check in `.github/workflows/web-contract.yml` (or rename the generator coherently while preserving the same workflow). Generation is a build/development operation, not a runtime service: the generator starts the built Backend, obtains OpenAPI, emits shared renderer-neutral types and supports explicit write/check modes. CI checks drift and fails; it does not commit generated changes. Preserve existing `account-contract.ts` consumers through compatible extension or a coordinated generated re-export. Derive runtime validation from the same artifact. No UI integration or independent handwritten wire authority is introduced here.

All three primary Web interfaces and Management Center consume the shared API contract. Feature-specific view models remain local. The HTTP major version, chart schema version and report/chart-policy version evolve independently and are recorded with applicable responses and persisted charts. Actual request/response/error fields and compatibility tests are Stage 7 implementation outputs. The retirement window for a future obsolete major version is not fixed yet; do not retire a supported version without a coordinated decision.

## 12. Chart-type policy, structures, and limits

The chart-type allowlist is finite and versioned. It uses OrgPilot semantic chart types, not arbitrary ECharts series names. An unlisted type is unsupported.

Each allowlisted type must define:

- Compatible result shapes.
- Required category, time, series, point, target, and lineage semantics.
- Null behavior.
- Ordering rules.
- Whether stacking, comparison, targets, thresholds, or multiple axes are permitted.
- Its fixed local mapper and accessible alternative.

An ECharts Custom Series is permitted only behind an approved semantic chart type. Custom rendering code is fixed frontend code. A response cannot supply JavaScript, callbacks, drawing commands, HTML, or ECharts option fragments.

**Accepted initial allowlist (2026-12-08, D03):**

| Semantic type | Initial intended result shape |
|---|---|
| `line` | Ordered time-series trend. |
| `bar` | Comparison across ordered categories or authorized organizational scopes. |
| `grouped_bar` | Aligned comparison of compatible same-unit series. |
| `stacked_bar` | Additive components of a meaningful common-unit total. |
| `donut` | Nonnegative parts of a meaningful whole, only when the evidence supports that interpretation. |

Define the per-type constraints listed above and the initial versioned report chart policy against approved manager scenarios and existing Frontend mappers before enabling each type. A type in the allowlist does not imply that every KPI shape is compatible. Workflow graph/state has its own authorized data contract, not a new arbitrary chart type. Other types require an explicit policy extension.

**Accepted initial configurable defaults (2026-12-08).** These are implementation defaults, not measured performance results.

| Limit | Initial default |
|---|---:|
| Charts per response | 10 |
| Series per chart | 8 |
| Points per series | 365 |
| Total points per chart | 2000 |
| Categories per chart | 365 |
| Label length | 256 characters |
| Chart response size | 2 MiB (2097152 bytes) |

Store effective bounds in a validated, versioned policy/configuration shared by Backend and Worker; expose compatible bounds in the wire contract or validated policy metadata for Frontend validation. Do not silently relax the consumer contract through a deployment setting. The existing optional single target line is preserved; choose a bounded lineage-reference limit during 7.1/7.2 and record it before integration. Bounds must be checked on construction, persistence, delivery and browser validation. Version policy changes so historical specifications remain reproducible. Keep response-size enforcement distinct from truncation of validated content.

Limits are enforced during construction, before persistence, before delivery, and during browser validation. The frontend does not silently truncate, sample, regroup, or aggregate an oversized chart. The product returns an explicit chart-unavailable state unless an approved Backend policy creates a new valid bounded specification from authorized data.

The exact series and point wire structures belong to OpenAPI. They must include stable identity, ordered values, nullability, unit or approved display semantics, and applicable evidence lineage. This document does not invent field names that are not yet approved.

## 13. Compatibility and unsupported behavior

The accepted versioning policy (D02/D07, 2026-12-08) is to preserve existing consumers within a supported HTTP major version. Unknown incompatible chart schema or type is not mapped by best effort; it produces an explicit chart-unavailable state while independently validated content remains visible. An incompatible envelope or content version is rejected under §7.

An unsupported chart type is not changed automatically to another type because that change can alter meaning. The response produces an explicit unsupported state. A different chart type requires a new valid `ChartSpec` from an approved Backend policy.

Additive optional fields may evolve within a major version only if existing consumers continue to validate and behave correctly. Removing or changing required fields, changing meaning or numeric representation, or expanding a closed enum incompatibly requires a new major version or an explicitly compatible migration. Test current consumers and retain supported versions until a coordinated retirement decision. Record the exact version matrix in the published OpenAPI contract.

## 14. Safe labels, tooltips, and mapping tests

Labels, titles, series names, categories, empty-state text, evidence labels, and tooltip values are untrusted text.

- Use fixed local tooltip and label formatters.
- Treat response strings as text, not HTML.
- Do not use raw HTML or executable formatter content from a response.
- Apply approved length limits.
- Preserve bidirectional isolation for mixed Persian and technical identifiers.
- Do not create a new factual statement in a label, legend, tooltip, annotation, or accessible description.

Frontend mapping tests are required for every allowlisted chart type. They must prove:

- Input immutability.
- Stable point and series order.
- Exact preservation of values, `null`, units, targets, and evidence identity.
- No browser-side KPI calculation, rounding, regrouping, interpolation, or aggregation.
- Safe behavior for unknown versions, unsupported types, invalid labels, oversized input, and renderer failure.
- Loading, empty, unavailable, forbidden, incomplete, and error states.
- Keyboard and screen-reader behavior.
- Correct initialization, update, resize, and disposal without retained renderer resources.

The Stage 7 architectural direction, initial allowlist, configurable defaults, numeric and compatibility principles are accepted. Production API integration and mapping against real responses remain gated on the completed, verified OpenAPI schema, per-type constraints, effective policy bounds, exact numeric representation and applicable security approval. Mapper prototypes can use clearly separated non-production mock contracts and must not establish an alternative wire authority.

