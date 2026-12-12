# Runtime flows

## Agent Job lifecycle and persistence

PostgreSQL is the authoritative job and state store for all report, interactive, and document-analysis Agent Jobs. A job is committed before any wake-up and carries an idempotency key plus pinned actor, policy, scope, and workload-specific input references. The Agent Runtime Runner claims a Ready job under a lease and records attempts and terminal state. A wake-up may reduce latency, but polling and lease recovery prevent work from being lost. Persist the Runtime outcome before deterministic validation. Record the validation outcome in a Validation Receipt. The [shared Agent Job lifecycle](../adrs/0019-use-postgresql-durable-agent-jobs-and-limited-runtime-access.md#dependency-and-terminal-semantics) governs job status. The UI or Publisher consumes only the validated result.

## Nightly report flow

The Replay Command selects a business day, derives the pinned business date and cutoff, and loads acceptance limits and run options. In the implementation model, the former Simulation Clock and Evaluation Profile Loader are functions inside the Replay Command (doc 16 §6.1).

The Run Status Client asks Backend Run Coordinator to create a pinned run and deterministic stage plan. Backend seals the report Agent Job dependency sets from committed canonical evidence before dependent work becomes eligible, under [IB-36](../adrs/0031-scoped-insight-brief-and-report-generation.md#report-job-graph-ib-36). PostgreSQL stores plans, dependencies and durable execution state.

The Background Worker claims ready deterministic jobs. It runs ingestion, snapshot, KPI, workflow, signal, and report-evidence stages. A Report Evidence Job creates one manager-scoped Evidence Package and Canonical Report JSON. It also uses the Shared Chart Presentation Library to create the deterministic `ChartSpec` records required by the report presentation policy. Each record is bound to the pinned snapshot, manager scope, query lineage, and report candidate version. The job stores these internal records and releases the applicable canonical prerequisites. Backend creates the scoped analysis/Writer plan under [IB-36](../adrs/0031-scoped-insight-brief-and-report-generation.md#report-job-graph-ib-36).

One PostgreSQL-backed Agent Job Runner in Agent Runtime claims and leases every Ready report, interactive, or document-analysis Agent Job. It reloads the pinned actor, scope, policy, and workload-specific inputs from PostgreSQL, runs the bounded graph, persists the candidate or explicit failure, and only then submits the outcome for deterministic validation. The bounded agent cannot change canonical numbers or widen scope.

For reports, Analyzer interprets the authorized signal evidence and may submit bounded supplemental registered reads or generated scoped SQL through Evidence Service and Query Gateway under [IB-33](../adrs/0031-scoped-insight-brief-and-report-generation.md#supplementary-evidence-tool-contract-ib-33). After the persisted analysis candidate passes Backend deterministic checks and the required Semantic Review Node assessment under [IB-35](../adrs/0031-scoped-insight-brief-and-report-generation.md#hybrid-output-validation-and-correction-ib-35), Output Validator accepts it and its versioned AnalysisBlock becomes part of the shared logical Insight Brief. Backend selects only compatible, reauthorized blocks for each manager. Writer consumes those validated blocks and authorized canonical report context, not unrestricted analysis history, and does not rediscover causes. The persisted Writer candidate receives deterministic checks and semantic review of free prose against approved content under IB-35; bounded correction returns to the producer, not the validator. Backend assembles the canonical data, validated analytical content and Writer narrative and resolves numeric placeholders under [IB-31](../adrs/0031-scoped-insight-brief-and-report-generation.md#writer-contracts-ib-31) before final validation. The authoritative graph and dependency ordering are in IB-36; the partial-failure policy is in ADR-0009 (IB-39).

Backend producers commit an idempotent job before optionally sending an internal wake-up containing only the job ID under [Doc 04](04-security-and-trust.md#internal-service-trust-mvp). The wake-up is a latency hint, not a payload or source of truth. Runtime polling and lease recovery find jobs even when a wake-up is lost. The Web Application receives the job ID and polls the authorized Backend status API; queued/running work remains pending, and only a persisted validated result is presented as ready for review or delivery.

Output Validator, Publisher and Submission Exporter apply the accepted [IB-39 partial-failure and day-closure policy](../adrs/0009-publish-manager-reports-independently.md#partial-failure-and-replay-continuation-ib-39). Canonical facts and accepted authorized analysis survive failed writing; incomplete artifact coverage does not erase independent valid results. Replay advances only with valid required deterministic predecessor state.

## Validation and submission export flow

Output Validator checks the candidate against the read-only reference schema. It also checks actor scope, evidence references, path containment, and output rules. It records a Validation Receipt with `trace_id`.

Publisher records the valid product result in PostgreSQL. Submission Exporter reads only a validated final result. It directly joins `OUTPUT_DIR` with `briefs/day_XXX/<manager_id>.json` or `qa/<question_id>.json`. It resolves the path, verifies containment, rejects absolute paths and `..`, writes a temporary file on the same filesystem, flushes and closes it, and performs an atomic rename. It records the content hash, relative path, `trace_id`, and Export Receipt.

For `OUTPUT_DIR=/submission`, the exporter writes directly below `/submission`. It does not create `/submission/submission`.

The complete Decision Effect and every `ChartSpec` remain internal versioned PostgreSQL records. Export uses only fields and values that the reference output schema permits. Submission Exporter never adds `chart_specs`, `ChartIntent`, presentation metadata, or ECharts options to the formal brief or QA files.

## Interactive question and manager decision flow

The Web Application sends an authenticated request to the Backend API. The fixed handler is selected by in-process dispatch (the former Manager Request Router is a function, doc 16 §6.2) and the Authorization Service pins the permitted scope. The Agent Runtime Gateway commits an idempotent interactive Agent Job to PostgreSQL with actor, policy, scope, request, and conversation references. It returns the committed job ID to the request handler, which returns it to the UI; the Gateway may also send the Agent Runtime an internal wake-up containing only the job ID under [Doc 04](04-security-and-trust.md#internal-service-trust-mvp).

The Agent Runtime Runner claims and leases the job from PostgreSQL, reloads its canonical inputs and pinned scope, and invokes the bounded graph. Conversation and evidence tools use their explicitly authorized Backend services. For a chart request, the structured candidate can contain an optional `ChartIntent`, but it cannot contain authoritative chart values. The Runner persists its candidate or explicit execution failure before submitting the outcome to Output Validator. Output Validator checks the answer, evidence, query lineage, scope, and optional `ChartIntent`. It records the validation outcome in the Validation Receipt. The job reaches `succeeded` when the accepted result and successful receipt are durable. Terminal rejection or terminal execution failure ends the job in `failed` under the shared lifecycle.

For a validated interactive answer, the Report and Dashboard API uses the Shared Chart Presentation Library to combine the validated `ChartIntent` with the persisted bounded query result. The library creates a deterministic `ChartSpec`; the API stores it with the answer version and returns the authorized Presentation response. The UI polls the Backend status API, which returns only the owning manager's authorized status and validated result reference. Editing an interactive decision card creates a new idempotent revision job through the Agent Runtime Gateway; confirm, edit, or reject remains a human command, and only a confirmed card enters Decision and Follow-Up.

## Configuration lifecycle

The Backend sends manual Management Center and required Assistant configuration requests to Configuration Service. The service authorizes and validates a structured proposal and supplies the exact change and applicable preview. The same authorized manager explicitly confirms that proposal. Before registration, the service revalidates the proposal, authorization, and base revision. A material change or an invalid base or authorization invalidates confirmation. Obtain a fresh preview and confirmation when applicable. Reject a stale organization proposal and revalidate it against a current valid base. A second approver is not required in MVP.

Register only a valid version and record its audit and idempotency evidence. Analytical and organizational changes activate at D+1 under the applicable business or evaluation date rules, except for the first product organization under the [accepted first-install amendment](../adrs/0030-configure-organization-kpis-and-management-access.md#first-install-bootstrap-amendment-2026-12-03). This preserves existing D+1 semantics for Target, Warn, and applicable report priority changes. Purely presentational changes apply immediately after valid registration. A presentation setting that depends on an analytical revision activates with that revision. Published reports and historical analytical results retain their original versions.

Scripted Replay uses the same applicable Backend operations through the trusted noninteractive entry point. Process valid commands in deterministic order and preserve previously accepted future revisions. The exact noninteractive interpretation and confirmation mechanism remains open. See [Replay identity](04-security-and-trust.md#evaluation-replay-identity) and the [Acceptance Test Harness](12-scheduler-replay-components.md#acceptance-test-harness).

## First-install bootstrap

The authenticated Account Administrator reviews and explicitly confirms the initial organization and first Senior Manager. Authorization Service checks first-install eligibility and Configuration Service validates the root and manager assignment. Reserve the operation durably before invoking the existing provider provisioning path. Create the separate Senior Manager account disabled; persist the initial organization revision and verified identity binding consistently with the bootstrap state; enable the account and record completion. A failed or interrupted attempt may resume only its own confirmed operation. An existing or ambiguous unrelated account must not be linked. After completion the initial creation authority cannot be used again.

The first version is effective immediately; management access is available only after successful provisioning and verified sign-in. No analytical snapshot, evaluation data, or KPI receipt is required to establish configuration authority. The analytical and evidence read paths remain unavailable when their required authorized inputs are absent. Normal organization changes continue through the existing configuration lifecycle. [Accepted decision](../adrs/0030-configure-organization-kpis-and-management-access.md#first-install-bootstrap-amendment-2026-12-03) · [Setup sequence](../../PRODUCT_SETUP.md#5-create-the-initial-organization-and-senior-manager)

## UI chart delivery flow

The Report and Dashboard API rechecks audience, purpose, and scope for every report, answer, dashboard, or workflow read. For a published report it reads the immutable report version and the `ChartSpec` records stored for that same version. For an interactive answer it reads the validated answer and its versioned `ChartSpec` records. It returns one internal Presentation response containing the validated content and zero or more chart specifications.

The Web Application maps each `ChartSpec` to an ECharts option and renders it beside the related report item or chat answer. This mapping controls visual presentation only. It cannot calculate a KPI, regroup rows, change a target, fill a missing value, or widen the authorized scope. If a chart is unavailable or invalid, the validated text or report remains available and the UI shows an explicit chart-unavailable state.

## Document decision flow

The Document Processing Runner archives the original upload and runs deterministic parsing internally (the former Document Parser is a function inside it, doc 16 §6.1). On unsupported or invalid content, parsing returns an explicit failure and no Agent Job is created. On successful parsing, immutable fragments and a parse receipt are stored, then the Document Processing Runner commits one durable document-analysis Agent Job with pinned actor, scope, policy, and fragment references. It returns the job ID to the request handler and may request a best-effort job-ID-only wake-up through the Gateway; the Runtime Runner still claims canonical job data from PostgreSQL. The same Agent Runtime Runner claims and leases the job, executes the bounded document graph, and persists its candidate or execution failure before validation. The UI polls authorized job status. Decision and Follow-Up presents only a valid card for manager review. A manager edit creates a revision through the Document Processing Runner using the approved fragments; only a confirmed card can enter the decision record.

## Decision execution follow-up flow

1. Decision and Follow-Up verifies the authorized manager against the full affected scope and the exact reviewed card. The manager supplies the assignee, due time, and applicable prerequisites for each task. The Backend commits the decision and its task plan together. [Approval and execution policy](../adrs/0010-require-human-decision-control.md#decision-authority-and-execution-follow-up)
2. The Report and Dashboard API serves the authorized decision and task progress to Home. The approving Senior Manager can follow an authorized cross-unit or organization-wide decision and its linked tasks. Each responsible assignee sees their assigned work. Progress and overdue summaries show the current responsible assignee and any prerequisite still outstanding.
3. The responsible assignee reports progress or records actual execution through Decision and Follow-Up. The Backend checks the scope and assignment, then records the update in PostgreSQL with the action time, actor, and supporting execution reference when available.
4. The Background Worker evaluates the effect once the confirmed measurement window anchored to actual execution is due. Report Evidence Builder includes the applicable execution history and stored assessment in pinned report evidence. The evidence path rechecks the recipient's scope before report generation uses those records. [Effect evaluation and export mapping](../adrs/0015-decision-effect-evaluator.md#decision)

The Structurizr view `S15_DecisionExecutionFollowUp` shows the component handoffs. [Architecture model](../workspace.dsl)

## Home monitoring flow

1. The browser requests Home evidence using the authenticated manager session. The Backend resolves the current manager role and pinned Snapshot, then checks the expected Snapshot where supplied.
2. The Backend applies current and pinned Dashboard access to the hierarchy and verified scalar KPI catalog. It reads signals through the existing recipient grant and projects the saved ranking, grouping, suppression, and lifecycle.
3. Decision and Follow-Up applies decision review and assignment access to the worklist and details. It reads recorded history and matches exact accepted source receipts where the manager can read those sources.
4. When Impact is requested, the Backend checks the applicable analytical scope and existing full-plan access. It reads assessments for the stored execution and measurement anchor. Impact detail can request an exact historical assessment. The Backend checks that version and supplies authorized evidence from its Snapshot and measurement windows. [Home monitoring contracts](10-backend-api-components.md#home-monitoring-reads)

## Replay and evaluation

Replay runs days in order and resumes from the last terminal day. The Acceptance Test Harness runs replay, SQLite-to-PostgreSQL KPI parity, hidden-data, regression, leakage, performance, cost, and output-contract checks outside the daily publication path.

## Trace correlation

REST calls propagate W3C `traceparent`. Durable jobs persist trace context or use a Span Link when asynchronous processing starts. Run, Job, Validation Receipt, Publication Receipt, Parity Receipt, and Export Receipt records include `trace_id`. Telemetry export is optional and fail-open. It does not replace PostgreSQL job state or receipts.
