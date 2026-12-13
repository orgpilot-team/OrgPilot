# Backend API components

## Purpose and Scope

The Backend API authenticates requests, applies access policy, creates durable jobs, validates outcomes, and delivers approved results. It is one deployable ASP.NET Core application in the modular monolith.

## Runtime Technology

ASP.NET Core on .NET 10 LTS, REST/JSON, OpenAPI, EF Core, Npgsql, and the Shared Chart Presentation Library. Direct Npgsql use is limited to job claim and approved SQL execution.

## Trust Boundary

All browser, scheduler, runtime, and file input is untrusted until validation. PostgreSQL is the source of truth for durable product state. Internal calls do not bypass identity, scope, or purpose checks.

## Allowed Responsibilities

- Authenticate and authorize product requests.
- Route each request to one fixed handler.
- Create durable jobs and return persisted identifiers.
- Validate, publish, deliver, audit, and export approved results.
- Deliver internal Presentation responses with authorized `ChartSpec` values without changing the formal Submission contract.

## Forbidden Responsibilities

- Run LangGraph or model calls.
- Run deterministic daily processing or KPI calculation.
- Treat a wake-up call as a queue or source of truth.
- Change the reference output contracts.
- Accept language-model chart values or ECharts options as authoritative product data.

> **Implementation source note.** This document and `16-domain-model.md` define the Backend API boundaries used for implementation. The DSL is a visual overview. Read §6 of doc 16 for the reasoning behind each merge.

## Component Map (target)

| Group | Components |
|---|---|
| Access | Authorization Service (includes identity validation) |
| Request Routing | Configuration Service (KPI + organization); Decision and Follow-Up (includes card review); Run Coordinator |
| Bounded Analysis | Agent Runtime Gateway; Evidence Service; Query Gateway (includes SQL AST validation) |
| Validate and Deliver | Output Validator; Publisher; Submission Exporter; Report and Dashboard API (includes job status); Audit Service |
| Document Decision Flow | Document Processing Runner (includes parsing) |

Removed as separate components: Identity Boundary and Manager Request Router (functions inside Authorization Service and the fixed handlers), Organization Configuration Service (merged into Configuration Service), SQL AST Guard (module inside Query Gateway), Agent Job Status API (merged into Report and Dashboard API), Decision Confirmation Service (merged into Decision and Follow-Up), Document Parser (merged into Document Processing Runner).

## Internal Relationships

Calls are in-process unless the model states an authenticated Runtime call. The request path is Authorization Service (identity + scope), fixed handler, and persisted outcome. Routing is a function, not a component.

## External Relationships

The container uses the Identity Provider, PostgreSQL, Protected File Archive, Agent Runtime, Web Application, and Submission Output Directory. It can send redacted telemetry to the optional Collector.

## Component Sections

<a id="authorization-service"></a>

### Authorization Service

- **DSL identifier:** `authorizationService`;
- **Display name:** Authorization Service.
- **Purpose:** Validate the session and apply [Access Policy](04-security-and-trust.md#access-policy) to each request.
- **Responsibilities:** Validate identity, read grants, and check authority. Enforce the one-time first-install eligibility and configuration authority boundary under the [ADR-0030 first-install amendment](../adrs/0030-configure-organization-kpis-and-management-access.md#first-install-bootstrap-amendment-2026-12-03).
- **Inputs:** Authenticated request, identity-provider result, purpose, resource, and policy request.
- **Outputs:** Authorized scope or denial. Identity validation (`identityBoundary` in the current DSL) is a function inside this component, not a separate box.
- **Owned state:** Grants and policy in PostgreSQL.
- **Dependencies:** PostgreSQL and Identity Provider (identity validation is in-process).
- **Security boundary:** Product authorization decision point.
- **Forbidden responsibilities:** UI-only control, scope widening, and agent execution.
- **Failure behavior:** Deny when a policy fact is missing.
- **Idempotency:** Checks are stable for a pinned policy version.
- **Observability:** Record outcome, policy version, purpose, and trace ID.
- **Related ADRs:** ADR-0005, ADR-0019, ADR-0020.
- **Open issues:** Final Runtime database role names remain open.

<a id="configuration-service"></a>

### Configuration Service

- **DSL identifier:** `configurationService`;
- **Display name:** Configuration Service.
- **Purpose:** Manage configuration proposals, registration, and effective-date activation.
- **Responsibilities:** Apply the shared [configuration lifecycle](05-runtime-flows.md#configuration-lifecycle) to manual requests, Assistant operations, and Replay. Validate organization revisions within Configuration Service. Coordinate applicable KPI previews and validation with the Semantic Registry. Own final revalidation, idempotent registration, audit, and active-version selection. Own initial organization registration under the [first-install bootstrap flow](05-runtime-flows.md#first-install-bootstrap).
- **Inputs:** Authorized KPI, organization, target, threshold, or manager-priority candidate and version metadata.
- **Outputs:** Proposal reference, applicable preview and validation result, registration and activation state, and active-version references for Snapshot Service. Organization revisions are a candidate class in this service under ADR-0014.
- **Owned state:** Versioned configuration candidates, approval state, activation schedule, manager-priority settings, and active-version pointers in PostgreSQL.
- **Dependencies:** Authorization Service, the Worker-owned Semantic Registry validation and registration boundary, and PostgreSQL.
- **Security boundary:** Check each operation against [Configuration authority](../adrs/0030-configure-organization-kpis-and-management-access.md#centralized-management-and-scoped-operational-configuration) and [Access Policy](04-security-and-trust.md#access-policy). Apply the [Replay trust boundary](04-security-and-trust.md#evaluation-replay-identity) to scripted requests.
- **Forbidden responsibilities:** Translate KPI SQL, issue a Parity Receipt, activate invalid candidates, perform same-day org activation except the initial product revision under ADR-0030, mutate history, or calculate KPIs.
- **Failure behavior:** Keep the active version and record failed validation.
- **Idempotency:** Candidate version and key prevent duplicate activation.
- **Observability:** Record version, job, receipt, status, and trace ID.
- **Related ADRs:** ADR-0011, ADR-0014, ADR-0018, [ADR-0030](../adrs/0030-configure-organization-kpis-and-management-access.md).
- **Open issues:** The cross-container mechanism for requesting Semantic Registry validation and preview and receiving registration results remains open. See [Doc 08](08-risks-and-open-issues.md#open-decisions).

<a id="decision-and-follow-up"></a>

### Decision and Follow-Up

- **DSL identifier:** `decisionTracker`;
- **Display name:** Decision and Follow-Up.
- **Purpose:** Store validated decision cards, process human review, and record confirmed decisions, signal disposition, and follow-up contracts.
- **Responsibilities:** Verify authority, release valid cards, process confirm/edit/reject commands, record authorized `CloseSignal` and `ReferSignal` commands, and request drafts. Commit a confirmed decision with its task plan and record authorized task progress and actual execution under the [decision follow-up policy](../adrs/0010-require-human-decision-control.md#decision-authority-and-execution-follow-up).
- **Inputs:** Validated card, authenticated review, task update or signal-disposition command, or authorized manual decision.
- **Outputs:** Review state, signal-disposition record, revision job, and versioned decision and follow-up records. This component absorbs Decision Confirmation Service (`decisionConfirmationService` in the current DSL): card and review state belong to the `Decision` aggregate.
- **Owned state:** Card versions, review state, confirmed decisions, assigned tasks, and execution history in PostgreSQL.
- **Dependencies:** Authorization Service, PostgreSQL, Agent Runtime Gateway, and Document Processing Runner.
- **Security boundary:** Check full affected scope for confirmation and check authorization and assignment for task updates.
- **Forbidden responsibilities:** Execute actions or auto-confirm drafts.
- **Failure behavior:** Reject incomplete or unauthorized input.
- **Idempotency:** Decision ID and command version prevent duplicate confirmation.
- **Observability:** Record state changes, actor, receipt, and trace ID.
- **Related ADRs:** ADR-0010, ADR-0011, ADR-0015, ADR-0017.
- **Open issues:** None.

The decision worklist uses the authenticated manager and current authorized scope to identify authorship. Approval and task assignment grant separate access. An eligible report proposal uses the same Backend decision identity for the read response and adoption. The worklist supplies `ReportVersionRef` when the manager can read the exact published version and its stored analysis block, option, and accepted receipt match the proposal. Unselected proposals and legacy publications without provenance have a null version reference. Eligible proposals remain available for adoption. The worklist keeps the validation receipts private.

The decision detail read returns the current authorized card, plan coverage, and authorized entries from the most recent 100 decision transitions. It reports whether the history is complete, partial, unavailable, or withheld. The Backend uses stored revisions for timestamps, actors, review feedback, and creation evidence. A task-only update does not add a decision transition. A manager with assignment-only access receives their tasks and the permitted parent ID and status. The Backend withholds the parent action, author identity, source, full plan, and history. Each prerequisite has a visibility state of `none`, `visible`, or `withheld`. The Backend gives details only when the viewer can read that task. Executed time and execution evidence come from the recorded execution event. Overdue is an independent property.

A report source read uses the accepted receipt, analysis block, and option to verify the deterministic adoption ID. The owner must still pass the report recipient and scope checks. The Backend returns the exact authorized publication version only if its saved selection matches the same block, option, and receipt. A document source read verifies the exact authorized document job, validation receipt, and accepted draft ID. It returns the accepted document reference and selected fragments for that revision. Unsupported fields are null. A source may be unavailable even when the decision is visible. The decision detail read keeps validation receipts private.

<a id="run-coordinator"></a>

### Run Coordinator

- **DSL identifier:** `runCoordinatorV2`;
- **Display name:** Run Coordinator.
- **Purpose:** Create pinned run plans, seal report job dependency plans and reconcile/close each run under ADR-0031 (IB-36) and ADR-0009 (IB-39).
- **Responsibilities:** Validate control identity, pin versions, create stage jobs, and close terminal runs.
- **Inputs:** Authenticated start or status request and business date.
- **Outputs:** Run ID, plan, status, and terminal result.
- **Owned state:** Run plan, dependency, lease, and terminal state in PostgreSQL.
- **Dependencies:** Authorization Service, PostgreSQL, and Run Stage Coordinator.
- **Security boundary:** Scheduler control uses an authenticated API.
- **Forbidden responsibilities:** Use host time or run stages in the API.
- **Failure behavior:** Preserve resumable state.
- **Idempotency:** Pinned run key prevents duplicate runs.
- **Observability:** Record run ID, jobs, versions, status, and trace ID.
- **Related ADRs:** ADR-0011, ADR-0012, ADR-0018.
- **Open issues:** Scheduler process type remains open.

<a id="agent-runtime-gateway"></a>

### Agent Runtime Gateway

- **DSL identifier:** `agentGateway`;
- **Display name:** Agent Runtime Gateway.
- **Purpose:** Create or wake durable Agent Jobs without graph execution.
- **Responsibilities:** Commit scoped jobs and dependency references under ADR-0019, return their IDs, and send optional job-ID wake-ups. Coordinate the report plan with Run Coordinator under IB-36.
- **Inputs:** Authorized context, scope, purpose, and workload references.
- **Outputs:** Committed job ID and optional wake-up.
- **Owned state:** Agent Job state in PostgreSQL.
- **Dependencies:** PostgreSQL and Agent Job Runner.
- **Security boundary:** Wake-up contains no evidence and grants no access.
- **Forbidden responsibilities:** Run LangGraph, carry evidence, calculate KPIs, or publish.
- **Failure behavior:** Failed wake-up does not lose the job.
- **Idempotency:** Job key prevents duplicate work.
- **Observability:** Record job ID, type, status, wake-up result, and trace context.
- **Related ADRs:** ADR-0008, ADR-0011, ADR-0019, ADR-0020.
- **Open issues:** Shared evaluation lifecycle is accepted in ADR-0019; workload deadline allocation and production dead-letter policy remain open.

<a id="evidence-service"></a>

### Evidence Service

- **DSL identifier:** `evidenceService`;
- **Display name:** Evidence Service.
- **Purpose:** Build a traceable Evidence Bundle inside authorized scope.
- **Responsibilities:** Verify scope, run registered queries, and read approved bytes. Prepare and deduplicate scoped signal evidence into a single reference-based Evidence Bundle under [ADR-0031](../adrs/0031-scoped-insight-brief-and-report-generation.md#analyzer-contracts-ib-28-and-ib-29); reauthorize the full input provenance of validated AnalysisBlocks before projecting them into each manager's Writer context under [IB-31](../adrs/0031-scoped-insight-brief-and-report-generation.md#writer-contracts-ib-31). Handle [IB-33](../adrs/0031-scoped-insight-brief-and-report-generation.md#supplementary-evidence-tool-contract-ib-33) requests through registered operations or validated scoped SQL via Query Gateway; deduplicate incremental results and preserve full input provenance.
- **Inputs:** Trusted actor, purpose, policy, scope, and evidence requests.
- **Outputs:** Evidence Bundle with citations and lineage, authorized report-analysis projection, or failure.
- **Owned state:** Evidence references and receipts in PostgreSQL.
- **Dependencies:** Authorization Service, Query Gateway, and Protected File Archive.
- **Security boundary:** Evidence cannot exceed trusted scope.
- **Interactive KPI discovery:** Project bounded metadata from the authorized, pinned KPI catalog and observed dimension types for SQL generation. Definitions and their measurement windows describe the available measures. A target applies to its registered definition and measurement window. Period computations require a registered calculation and sufficient comparable evidence. [KPI aggregation](16-domain-model.md#kpi-aggregation) · [Product week comparison](../adrs/0023-adhoc-text-to-sql-contract.md#product-current-week-target-comparison-amendment-approved-2026-12-12) · [Scoped monthly target](15-implementation-contract.md#9-scoped-monthly-target-q03)
- **Forbidden responsibilities:** Widen scope, run arbitrary SQL, or treat chat as business evidence.
- **Failure behavior:** Return explicit failure and do not fabricate evidence.
- **Idempotency:** Pinned versions make a bundle reproducible.
- **Observability:** Record references, lineage, status, and trace ID.
- **Related ADRs:** ADR-0005, ADR-0008, ADR-0011, ADR-0019.
- **Open issues:** None.

<a id="query-gateway"></a>

### Query Gateway

- **DSL identifier:** `queryGateway`;
- **Display name:** Query Gateway.
- **Purpose:** Run registered tools and scoped read-only SQL under limits and audit.
- **Responsibilities:** Load allow-lists, validate SQL (AST validation is a module inside this component), apply scope, execute, and audit. Use the shared [ADR-0023](../adrs/0023-adhoc-text-to-sql-contract.md) lifecycle for interactive and Analyzer-generated SQL; retain real query/receipt lineage.
- **Inputs:** Authorized Query Specification and trusted scope.
- **Outputs:** Bounded result and lineage, or refusal. SQL AST Guard (`sqlGuard` in the current DSL) is demoted to a stateless validator module here, not a separate component.
- **Owned state:** Query audit records in PostgreSQL.
- **Dependencies:** Authorization Service, PostgreSQL, and Audit Service.
- **Security boundary:** Scope and approved views constrain each query.
- **Forbidden responsibilities:** Unrestricted SQL, RLS bypass, and credential disclosure.
- **Failure behavior:** Deny when validation is incomplete.
- **Idempotency:** Reads repeat against pinned versions.
- **Observability:** Record definition, scope reference, limit, duration, size, and trace ID.
- **Related ADRs:** ADR-0005, ADR-0011, ADR-0019, ADR-0020, ADR-0023.
- **Open issues:** None. For ad-hoc questions, executes model-generated SQL only after AST validation and scope injection, on the pinned snapshot; persists the query with a new `query_id` and result hash (ADR-0023).

<a id="output-validator"></a>

### Output Validator

- **DSL identifier:** `outputValidator`;
- **Display name:** Output Validator.
- **Purpose:** Validate agent output before delivery, publication, review, or export.
- **Responsibilities:** Check schema, values, evidence, scope, recipient, alternatives, and response rules. Validate persisted analysis candidates before Writer use; perform deterministic gates, request bounded semantic review through the existing Runner/Orchestrator interaction when required, and decide acceptance or rejection under [IB-35](../adrs/0031-scoped-insight-brief-and-report-generation.md#hybrid-output-validation-and-correction-ib-35). Persist accepted analysis blocks and validation receipts with trusted full-context provenance. Resolve and validate numeric references and assemble the formal report from canonical data, validated analysis and Writer narrative under [IB-31](../adrs/0031-scoped-insight-brief-and-report-generation.md#writer-contracts-ib-31) before final validation.
- **Inputs:** Persisted candidate or explicit model failure, pinned canonical report for report workloads, reference contract, scope, and evidence references.
- **Outputs:** Validated analysis block, validated enriched or deterministic fallback report, validated non-report result, or structured review/correction request or rejection.
- **Owned state:** Validation state and receipt in PostgreSQL.
- **Dependencies:** Query Gateway, Authorization Service, Evidence Service, Audit Service, and PostgreSQL.
- **Security boundary:** Unvalidated model output cannot become a product result.
- **Forbidden responsibilities:** Repair claims, directly invoke the model, change schemas, bypass failed checks, or publish.
- **Failure behavior:** Persist rejection or model degradation and apply [ADR-0009, IB-39](../adrs/0009-publish-manager-reports-independently.md#partial-failure-and-replay-continuation-ib-39) before release; reject if final validation fails.
- **Idempotency:** Candidate hash and validator version make results stable.
- **Observability:** Record receipt, hash, failed rule, status, and trace ID.
- **Related ADRs:** ADR-0004, ADR-0005, ADR-0008, ADR-0010, ADR-0013, ADR-0022, ADR-0023.
- **Open issues:** IB-35, IB-36 and IB-39 are accepted; executable contracts, integration and verification remain implementation work. For ad-hoc answers, check that every number maps to a `value` and `query_id` pair and apply the `refused_out_of_scope` and `data_unavailable` status rules (ADR-0023).

<a id="publisher"></a>

### Publisher

- **DSL identifier:** `publisherV2`;
- **Display name:** Publisher.
- **Purpose:** Atomically publish validated canonical JSON or deterministic fallback text.
- **Responsibilities:** Publish a new version, unlock the next job, audit, and forward valid reports for export.
- **Inputs:** Validated report package, enriched or deterministic fallback, with a successful validation receipt.
- **Outputs:** Published version and publication receipt.
- **Owned state:** Published report versions in PostgreSQL. A new original version can include private provenance in `report_analysis.published_versions.proposal_sources`.
- **Dependencies:** PostgreSQL, Audit Service, and Submission Exporter.
- **Security boundary:** Only validated content can publish.
- **Forbidden responsibilities:** Generate content, hide source gaps, or mutate old versions.
- **Failure behavior:** Preserve the prior version and record failure.
- **Idempotency:** Version and content hash prevent duplication.
- **Observability:** Record version, hash, status, receipt, and trace ID.
- **Related ADRs:** ADR-0003, ADR-0004, ADR-0009, ADR-0011.
- **Open issues:** Reconciliation cadence remains open.

The renderer passes the selected analysis block and option for each decision card to Publisher. Publisher verifies that the selected option belongs to an accepted writer insight for the same report. It saves the exact block, option, and accepted proposal receipt with the new version. The block and option identify the canonical proposal source. The formal brief, its hash, and its publication receipt retain their existing format. A retry returns the stored version. A restatement has its own version and does not inherit the proposal provenance.

<a id="submission-exporter"></a>

### Submission Exporter

- **DSL identifier:** `submissionExporter`;
- **Display name:** Submission Exporter.
- **Purpose:** Export approved brief and QA files under `OUTPUT_DIR`.
- **Responsibilities:** Check containment, use a temporary file, flush, close, rename atomically, hash, and store a receipt.
- **Inputs:** Validated contract payload, artifact type, relative path, and trace context.
- **Outputs:** Contract file and Export Receipt.
- **Owned state:** Export Receipts in PostgreSQL and files in Submission Output Directory.
- **Dependencies:** PostgreSQL and Submission Output Directory.
- **Security boundary:** Resolved path stays under `OUTPUT_DIR`.
- **Forbidden responsibilities:** Change schemas, export internal fields, or create `OUTPUT_DIR/submission/...`.
- **Failure behavior:** Leave no partial final file.
- **Idempotency:** Path, version, and hash make retry safe.
- **Observability:** Record path, hash, receipt, status, and trace ID.
- **Related ADRs:** ADR-0011, ADR-0013, ADR-0015.
- **Open issues:** None.

<a id="report-and-dashboard-api"></a>

### Report and Dashboard API

- **DSL identifier:** `reportApi`;
- **Display name:** Report and Dashboard API.
- **Purpose:** Deliver authorized reports, dashboards, workflows, answers, decision worklists, chart specifications, agent job status, or failures.
- **Responsibilities:** Recheck audience and purpose, run approved reads, return bounded responses, and assemble the internal Presentation response. For a published report, read the stored `ChartSpec` records for the same immutable report version. For a validated interactive answer, use the Shared Chart Presentation Library to create a deterministic `ChartSpec` from the validated `ChartIntent` and persisted bounded query result. Publish the exact versioned Web wire schema through the Backend OpenAPI contract and validate serialized responses against it.
- **Inputs:** Trusted scope and product read request (including job ID for status), validated content reference, stored report `ChartSpec`, or validated interactive `ChartIntent` plus bounded query result.
- **Outputs:** Authorized Presentation response, authorized status response, explicit failure, and the corresponding versioned OpenAPI response schema. A Presentation response contains validated content and zero or more `ChartSpec` values. This component absorbs Agent Job Status API (`agentJobStatusService` in the current DSL): job status is an authorized read with no owned state. A job ID never grants result access.
- **Owned state:** None. An interactive `ChartSpec` is a derived read record persisted with its validated answer; it is not component-owned state.
- **Dependencies:** Authorization Service, Query Gateway, PostgreSQL, Shared Chart Presentation Library, and Web Application.
- **Security boundary:** Recheck audience, purpose, and scope before delivery. Chart points and query lineage cannot exceed the authorized content scope. Do not disclose cross-scope job state. Apply the [SQL visibility policy](04-security-and-trust.md#sql-visibility) to delivered answers.
- **Forbidden responsibilities:** Generate unvalidated answers, use language-model values as chart data, recalculate a stored report chart, bypass scope, read arbitrary tables, mutate jobs, or add presentation fields to formal Submission output.
- **Failure behavior:** Return explicit unavailable, incomplete, forbidden, or failed state. Reject a response that does not conform to the supported wire contract. A chart-specific failure does not remove validated content.
- **Idempotency:** Reads repeat for the same version. Interactive chart construction is stable for the same validated result, `ChartIntent`, and chart-contract version.
- **Observability:** Record type, version, scope reference, result, latency, and trace ID.
- **Related ADRs:** ADR-0003, ADR-0004, ADR-0005, ADR-0009, ADR-0028.
- **Stage 7 design:** The architecture direction, web-v1 artifact, compatibility principles, initial chart allowlist and configurable defaults, and numeric/failure semantics are accepted under [Doc 17](17-chart-presentation-contract.md#11-openapi-wire-contract-and-typescript-generation). Complete the exact wire schema, per-type constraints, effective policy bounds, numeric representation and verification before production integration. Production access grants remain subject to Doc 04.

#### Home monitoring reads

The product API uses the authenticated manager session. The Backend checks the Snapshot ID supplied by the caller and rejects a mismatch. Home Signals uses the current and pinned Dashboard scope and the exact report recipient. Home health uses the separate health-summary permission in the [Access Projection Matrix](04-security-and-trust.md#access-projection-matrix). Decision and Follow-Up uses its own access rules.

- `GET /api/account/home/health` returns the authorized hierarchy from the Snapshot's effective organization. It applies current authorization before it returns a node. It binds a separate `home-health` database grant per node. The database returns counts from verified scalar readings at the pinned cutoff. It uses the same pinned definitions and threshold rules as the Dashboard catalog. Informational and non-evaluable KPIs contribute only to catalog coverage. A node without evaluable readings remains in the hierarchy with unavailable health. The complete applicable KPI population may be unavailable. The Backend reads Persian names from the Snapshot's verified unit and team files when available. The Web Application displays the node ID when the Snapshot has no name for that node.
- `GET /api/account/home/signals` returns the stored ranked recipient feed for the current Snapshot. The Backend reuses episode, occurrence, escalation, suppression, grouping, and recipient context data. It withholds groups that include a member outside the authorized analytical scope. It excludes items for which all members are suppressed. Lifecycle counts cover the authorized item population before the result limit. The limit defaults to 50 and has a maximum of 100. The response gives the saved relative order, recipient lifecycle, severity, and KPI priority position where recorded. Grouped items retain their members and compatible source metadata. The response has no combined group reading. Missing numerical or explanatory evidence stays null. Lifecycle describes Signal Engine state. Human follow-up uses its own contract.
- `GET /api/account/decisions/{id}` returns decision and task details with the authorization above. `GET /api/account/decisions?includeHomeImpact=true` adds `homeImpact` to existing decisions with a batched read. `GET /api/account/decisions/{id}/impact` returns the latest authorized assessment, recent history, and a requested assessment version by `assessmentId`. Impact requires full task-plan visibility and the applicable current and pinned analytical grants. The read checks the exact recorded execution, measurement anchor, duration, criterion, query scope, Snapshot, and cutoff. It does not evaluate a decision.
- Impact keeps the measurement state, recorded result, target result, guardrail result, observed change, and estimated decision effect in separate fields. Trend data contains only verified dated observations for the exact query, definition, scope, dimension, unit, Snapshot, and windows. Approved aggregate comparison is available when the assessment records comparable aggregates. Missing dated observations stay missing.

The health score is `(100 × healthy + 50 × warning) / (healthy + warning + critical)`. Each evaluable KPI has equal weight. Evaluate each scope separately using its own readings. Do not average child scores. Classify the decimal score before rounding. A score of at least 80 is healthy. A score of at least 50 and less than 80 is warning. A score less than 50 is critical. With zero evaluable KPIs, the score and classification are unavailable. Warning and critical counters remain independent of classification.

Decision list items include the author identifier when the viewer can read the card. The list supplies a source type when the recorded validation identifies it under the decision access rules. Full provenance stays in the detail read. The opt-in Impact list includes verified target values from the latest persisted assessment and the confirmed criterion. The elapsed window and the presence of a persisted assessment determine the measurement state. A missing assessment and a stored insufficient-data outcome have separate states.

[Generated web-v1 contract](../../../src/WebApp/src/shared/api/web-v1.openapi.json) · [Field mappings and verification](../../verification/home-backend-contracts-20261212.md)

<a id="audit-service"></a>

### Audit Service

- **DSL identifier:** `auditService`;
- **Display name:** Audit Service.
- **Purpose:** Record restricted query, model, validation, cost, publication, and failure evidence.
- **Responsibilities:** Normalize audit events and persist immutable references and receipts.
- **Inputs:** Approved event and correlation context.
- **Outputs:** Audit record or failure.
- **Owned state:** Restricted audit records in PostgreSQL.
- **Dependencies:** PostgreSQL.
- **Security boundary:** Payloads exclude secrets and unauthorized raw data.
- **Forbidden responsibilities:** Change results, store full telemetry, or act as a queue.
- **Failure behavior:** Surface failure to the caller under the event policy.
- **Idempotency:** Event ID prevents duplicate records.
- **Observability:** Record audit write status and trace ID.
- **Related ADRs:** ADR-0011, ADR-0020.
- **Open issues:** Retention and backup frequency remain open.

<a id="document-processing-runner"></a>

### Document Processing Runner

- **DSL identifier:** `documentProcessingRunner`;
- **Display name:** Document Processing Runner.
- **Purpose:** Archive uploads, parse them deterministically, and create durable analysis or revision jobs.
- **Responsibilities:** Store bytes and hash, validate format/size limits, extract immutable fragments and a parse receipt, commit a scoped job, return its ID, and request wake-up.
- **Inputs:** Authorized upload or revision request and parsing policy.
- **Outputs:** Archive reference, fragments, parse receipt, job ID, and optional wake-up. This component absorbs Document Parser (`documentParser` in the current DSL): parsing is a bounded function over archived bytes, and fragments/receipts belong to this job.
- **Owned state:** Job and upload references, fragments, and receipts in PostgreSQL; bytes in archive.
- **Dependencies:** Protected File Archive, PostgreSQL, and Agent Runtime Gateway.
- **Security boundary:** Uploads stay untrusted until validation; content is data, never instructions.
- **Forbidden responsibilities:** Run a graph, trust file names, call a model, execute content, or send bytes in wake-up.
- **Failure behavior:** Record the failed stage and do not analyze an invalid parse.
- **Idempotency:** Upload hash and request key prevent duplication.
- **Observability:** Record hash, archive reference, receipt, job ID, and trace ID.
- **Related ADRs:** ADR-0008, ADR-0010, ADR-0011, ADR-0019.
- **Open issues:** None.

## Consolidation log (implementation model)

The following former components are intentionally absent from the implementation model. See `16-domain-model.md` §6 for the reasoning.

| Removed component | Disposition |
|---|---|
| Identity Boundary | Function inside Authorization Service |
| Manager Request Router | Function inside the fixed handlers |
| Organization Configuration Service | Merged into Configuration Service |
| SQL AST Guard | Module inside Query Gateway |
| Agent Job Status API | Merged into Report and Dashboard API |
| Document Parser | Merged into Document Processing Runner |
| Decision Confirmation Service | Merged into Decision and Follow-Up |

## Container-level Open Issues

- Authentication product and method remain open.
- OTLP/gRPC or OTLP/HTTP for Backend telemetry remains a configuration decision.
- Agent Job lifecycle and report graph are accepted in ADR-0019 and ADR-0031; workload allocation and production dead-letter operations remain open. ADR-0022 owns model-call controls; ADR-0009 owns fallback.
