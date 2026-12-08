# 28. Use ECharts with an internal chart presentation contract

Date: 2026-11-24

## Status

Accepted

## Context

OrgPilot must present charts in the Web Application for reports, chat answers, dashboards, and workflow views. The graded evaluation does not run the Web Application and accepts only the formal brief and QA JSON files below `OUTPUT_DIR`. The formal schemas do not contain chart fields.

The Web Application is forbidden to calculate KPI or chart data. Report Evidence Builder already owns deterministic report evidence. Query Gateway already owns bounded query execution for interactive answers. Backend API and Background Worker both use .NET 10 and can consume one shared .NET contract.

Without one internal contract, report and interactive chart paths can drift in field names, ordering, validation, scope handling, and serialization. Returning ECharts options from Backend would also couple product data contracts to one frontend library.

## Decision

Apache ECharts is the Web Application chart renderer. It runs only in the Web Application and is installed at build time.

The product uses three internal types:

- `ChartIntent` describes an optional requested chart without authoritative values.
- `ChartSpec` contains deterministic authorized chart data and lineage in a rendering-library-neutral format.
- `PresentationResponse` combines validated content with zero or more `ChartSpec` values for the Web Application.

One Shared Chart Presentation Library supplies these types, deterministic construction, validation, stable serialization, and contract versioning. It is shared by Background Worker and Backend API. It is not a C4 component or data owner.

Report Evidence Builder creates and stores report-linked chart specifications from pinned manager evidence. Report and Dashboard API reads and delivers those stored specifications. For a validated interactive answer, Report and Dashboard API uses the same library to create a chart specification from the validated `ChartIntent` and persisted bounded query result.

The Agent Runtime can propose `ChartIntent`. It cannot supply authoritative chart values. The Web Application maps `ChartSpec` to an ECharts option and owns only presentation behavior.

Submission Exporter excludes every internal chart-presentation field. `brief_schema.json`, `qa_answer_schema.json`, and the two formal output paths remain unchanged.

## Consequences

Report and interactive charts use one versioned contract and one deterministic construction rule. Stored report charts remain aligned with immutable report versions and restatements. Interactive charts remain aligned with validated query results and `query_id` lineage.

Backend code is independent of ECharts. A later renderer change does not require a business-data contract change. ECharts failure does not change canonical report or answer content and does not block formal export.

The product must add contract validation, point and series limits, chart-policy versioning, scoped persistence, frontend mapping, RTL presentation rules, and explicit chart-unavailable behavior.

## Related requirements

- The Web Application does not calculate KPI or chart data.
- Every chart value maps to pinned report evidence or a validated bounded query result.
- Backend authorization is applied before chart delivery.
- Formal Submission output contains no internal chart field.
- Evaluation succeeds without the Web Application.

## Related model elements

- Web Application
- Conversational Assistant UI
- Role-Based Dashboard UI
- Backend API
- Report and Dashboard API
- Background Worker
- Report Evidence Builder
- PostgreSQL
- Submission Exporter

## Stage 7 amendment (2026-12-08)

**Accepted by the project lead.** This amendment records decisions D01, D03, D04 and D07 from the Stage 7 design review. The existing semantic and Submission boundaries are unchanged.

- **D01 — Physical library:** use `src/shared-dotnet/ChartPresentation/OrgPilot.ChartPresentation.csproj`, namespace and assembly `OrgPilot.ChartPresentation`, with PascalCase `Contracts/`, `Building/`, `Validation/` and `Serialization/` folders. Backend API and Background Worker reference the library at build time. It has no service, database, network, authorization, model, KPI calculation or rendering dependency. Frontend never references the .NET assembly.
- **D03 — Semantic chart policy:** accept the initial finite allowlist in [Doc 17 §12](../docs/17-chart-presentation-contract.md#12-chart-type-policy-structures-and-limits). Version the policy independently from the internal chart schema and HTTP contract. Require compatible authorized evidence; no arbitrary renderer options or browser-derived business values. Workflow graph/state is a separate domain read contract, not a statistical chart type.
- **D04 — Immutable persistence:** reaffirm that Report Evidence Builder constructs and stores charts from pinned evidence before publication and Publisher associates them with the exact immutable report version. Interactive charts use validated intent and persisted scoped results, linked to the exact accepted answer version. Restatements create new records. Do not rebuild historical report charts using current inputs or mutate prior publications. Choose physical tables and migration details within existing store ownership during implementation.
- **D07 — Exact numeric and failure semantics:** accept [Doc 17 §6–7](../docs/17-chart-presentation-contract.md#6-web-rendering-boundary) and [compatibility rules](../docs/17-chart-presentation-contract.md#13-compatibility-and-unsupported-behavior): preserve authoritative values, units, nulls and lineage; separate display metadata from exact data; isolate chart failures while failing closed for invalid content or authorization. The exact JSON representation is designed and verified in the owning OpenAPI contract, not independently defined here.

See [Stage 7 delivery](../../BACKEND_DEVELOPMENT_STAGES.md#7-backend-presentation-and-product-api-contracts) for implementation order. The accepted choices do not certify implementation or tests.
