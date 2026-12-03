# 31. Scoped Insight Brief and report generation

Date: 2026-12-03

## Status

Accepted (IB-01–IB-30, including the detailed internal Analyzer contracts and Insight Brief persistence design). Executable schemas, migrations and verification are pending implementation; IB-31–IB-39 remain open; see [Doc 08](../docs/08-risks-and-open-issues.md#insight-brief-open-design-decisions).

## Context

The project brief requires a common Insight Brief for managerial writers, deeper analysis for selected important signals, hierarchical aggregation, and evidence-backed probable causes. The existing per-manager canonical report remains necessary for deterministic fallback. The access projection matrix limits individual workload to authorized direct supervisors and permits broader managerial views only at approved aggregate granularities. A model-generated text can contain restricted input even if it omits the corresponding evidence references. Filtering citations or asking a model to redact text is therefore not a sufficient authorization boundary.

This decision extends [ADR-0008](0008-use-one-bounded-agent.md) without adding a container or independent component, and preserves [ADR-0005](0005-enforce-scoped-read-only-queries.md), [ADR-0009](0009-publish-manager-reports-independently.md), [ADR-0019](0019-use-postgresql-durable-agent-jobs-and-limited-runtime-access.md), [ADR-0026](0026-deterministic-double-run-contract.md), and the read-only formal output contract. It does not grant additional access, change the evaluation-day budget, or introduce rule-based cause inference.

## Decision

| ID | Accepted architectural decision |
|---|---|
| IB-01 | The logical unit of analysis is a signal, not a manager's entire report. The execution/reuse unit also includes its authorized context and pinned snapshot. |
| IB-02 | Separate Analyzer (evidence interpretation and proposed causes/options) from Writer (manager-specific expression). |
| IB-03 | Analyzer and Writer are internal nodes/responsibilities of the existing Bounded Agent Orchestrator, not independent components or containers. Detailed graph wiring remains open. |
| IB-04 | Persist validated, versioned Insight Brief data in PostgreSQL. The canonical manager report remains independently persisted. |
| IB-05 | Use the logical Insight Brief as the common analytical source for managerial writers; reuse only authorized, compatible content. |
| IB-06 | Partition the logical Insight Brief into independently authorized analysis blocks (AnalysisBlock). Produce each block only from its own permitted context. |
| IB-07 | Authorize and project all evidence before any model input, including subsequent tool results. The Backend, not the model, establishes scope. |
| IB-08 | Isolate model contexts, memory and checkpoints for analyses with different access boundaries. Never pass a restricted analysis or its hidden history into a broader-audience call. |
| IB-09 | Derive the security boundary of a block from its entire actual input context, including prior context and every supplementary result, not only the citations returned by the model. Bind this provenance in trusted system metadata. |
| IB-10 | Compute hierarchical aggregates deterministically in the system according to approved KPI definitions and effective organization revision; never derive higher-level metrics from arbitrary arithmetic on child KPIs or model text. |
| IB-11 | Backend selects only analysis blocks whose full input context, subject, purpose and provenance are authorized for the recipient. Recheck access before Writer input and delivery; do not strip a few citations from restricted free text and forward it. |
| IB-12 | Use one Writer implementation with authorized manager-specific context, report content, presentation level and preferences. Presentation classification does not grant access. |
| IB-13 | Use versioned JSON Schema and Pydantic for structured model inputs and outputs. The accepted detailed Analyzer contract design is specified below; executable schema realization and verification remain implementation work. |
| IB-14 | Permit bounded requests for further evidence via Evidence Service and Query Gateway using trusted job context and approved scoped read-only operations. No arbitrary business SQL or direct database access from the model. |
| IB-15 | Bound evidence requests, steps, time and model costs under existing controls. Specific limits and internal allocation remain open. |
| IB-16 | Persist and validate analysis candidates through Backend Output Validator before allowing any Writer to consume them as analytical content. |
| IB-17 | Include relevant pinned data-quality issues (data_issues, including late arrivals and missing data) in the analysis context and Insight Brief, without reclassifying them as business signals or altering the formal schema. |
| IB-18 | Use references/placeholders for authoritative numeric values in model-produced prose; resolve them deterministically in Backend from approved values and query lineage, then validate the resulting text and formal output. Exact placeholder grammar and mapping are open. |
| IB-19 | Use one analysis mode in the MVP: deep analysis of each selected authorized signal context in its initial bounded analysis process. Do not implement normal analysis, a later deep-analysis upgrade, or an analysis-depth selector. Collect supplemental evidence in that same process when needed. Control cost through signal selection, bounded evidence volume, bounded calls, and reuse; selection and budget policies remain open. This does not cancel the brief's required probable causes for reported items or its full-card obligations. IB-34 must reconcile report coverage and selection under the existing limits; incompatible scopes, new pinned data and permitted failure recovery still follow IB-23–IB-25. |
| IB-20 | The model proposes decision options/cards, Backend validates them, and a manager explicitly confirms decisions under ADR-0010. |
| IB-21 | Writer does not rediscover causes or independently analyze evidence. It expresses already validated, authorized conclusions and does not add unsupported claims, numbers or decision proposals. |
| IB-22 | Retain the independently generated canonical manager report for deterministic fallback under ADR-0009, with no new causes or decision cards when model analysis is unavailable. |
| IB-23 | Determine the need for additional analysis deterministically in Backend, not by asking a model whether to analyze. |
| IB-24 | Reuse a valid compatible analysis based on signal, pinned snapshot, authorized scope fingerprint, evidence version, policy version and analysis contract version; reauthorize its full context for each recipient. Exact matching and invalidation algorithm remain open. |
| IB-25 | Produce additional scope-specific analysis only when needed and no valid compatible analysis exists. Neither one analysis per manager nor one unrestricted analysis for the organization is mandatory. |
| IB-26 | Allow free-text probable causes supported by evidence; do not constrain discovery to a closed list of predefined cause types. |
| IB-27 | Derive analysis scopes from effective hierarchy and permissions; do not hardcode a fixed number of management levels or assume that a superior can access all subordinate data. |

### Analyzer contracts (IB-28 and IB-29)

Accepted 2026-12-03. This section is the canonical design specification for the internal versioned Analysis Input and Analysis Output contracts. It supersedes the earlier field-group-only design. It does not define the formal Submission schema, product API, database storage, or Writer interface. Implement the contract as one shared JSON Schema per message type (Draft 2020-12), with compatible Pydantic validation in Agent Runtime and schema/domain validation in Backend; do not maintain independently evolving schemas. No executable schema or implementation is claimed by this decision. Use one deep-analysis mode in the MVP (IB-19); no `analysis_depth` field.

#### Common conventions

- Fields are required unless marked optional (`?`). Nullable (e.g. `string | null`) is distinct from optional; missing observations are represented by null, never zero. Optional input context arrays may be omitted or empty. Output arrays are required, even when empty.
- `Id` and `EvidenceRef` are non-empty case-sensitive strings; `EvidenceRef` resolves to an evidence record in the current authorized context. Reference lists contain unique IDs. `SourceRef` is a non-empty opaque system-issued reference to existing source/lineage metadata. IDs and query lineage are not grants.
- `Text` is a non-empty string when supplied; `date` is an ISO 8601 calendar date (YYYY-MM-DD); `decimal` is a finite JSON number, parsed without losing canonical decimal precision. `Confidence` is a finite number in [0,1]. `schema_version` is the supported contract-version string (initial version 1.0).
- Use snake_case, explicit discriminators and closed object shapes (`additionalProperties: false`, including nested payloads). Reject unknown fields, unsupported versions, duplicate evidence IDs, dangling references and non-finite numeric values. Backend validates exact authoritative values against pinned lineage; structural validation does not establish semantic truth.
- Evidence Service owns the authorized bounded Evidence Bundle, deduplication by identity and provenance, and stable references within the analysis context, including supplemental tool results. Include each evidence payload once; contextual sections reference its ID. Distinct IDs or repeated queries over the same witness do not establish independent support.
- Trusted actor, snapshot, scope fingerprint, policy/configuration versions and full actual input provenance remain system-owned job metadata (IB-07–IB-09). Do not send unrelated raw data, credentials, SQL when results suffice, or inaccessible identifiers to the model. Context records convey observation dates; the pinned cutoff remains distinct from observation dates, particularly for late-arriving data.

#### Analysis Input

| Field | Type |
|---|---|
| `schema_version` | string |
| `signal` | SignalContext |
| `kpi_definition` | KpiContext or null when no applicable authorized KPI definition exists |
| `evidence` | Evidence[] |
| `breakdowns`? | EvidenceRef[] |
| `related_events`? | EvidenceRef[] |
| `workload_capacity`? | EvidenceRef[] |
| `related_workflows`? | EvidenceRef[] |
| `signal_history`? | EvidenceRef[] |
| `decision_history`? | EvidenceRef[] |
| `data_issues` | EvidenceRef[] (may be empty) |

**SignalContext** (projection of existing SignalEpisode/SignalOccurrence/SignalCondition, not a new domain aggregate):

| Field | Type / constraint |
|---|---|
| `signal_id` | Id (episode ID) |
| `kpi_id` | Id or null if not applicable |
| `entity_id` | Id (authorized organizational scope) |
| `dimension` | string or null |
| `owner_manager_id` | Id or null if disclosure is not permitted |
| `observed_on` | date |
| `severity` | warning or critical |
| `detection_reason` | Text (system-owned condition kind/reason) |
| `value_ref` | EvidenceRef (actual approved observation, including workflow observations as applicable) |
| `baseline_ref` | EvidenceRef or null |
| `deviation_ref` | EvidenceRef or null |

Recipient-specific new/ongoing/escalated status is not a SignalContext field ([ADR-0017](0017-signal-episode-contract.md)). Owner, severity, reason and references are supplied by the system, not inferred or changed by the model. Target references live only in KpiContext, not a second copy in SignalContext.

**KpiContext** (projection of the pinned Semantic Registry definition):

| Field | Type / constraint |
|---|---|
| `name_fa` | Text |
| `unit` | Text |
| `direction` | integer enum -1, 1 |
| `rule` | Text (registered detection rule) |
| `target_ref` | EvidenceRef or null |
| `warn_ref` | EvidenceRef or null |
| `crit_ref` | EvidenceRef or null |

Bind this context to the signal KPI and pinned definition; no independent target or threshold calculation by the model. A rule without configured thresholds uses null. If no applicable KPI definition is authorized, the required field is null and the authorized observation remains the evidence anchor.

**Evidence** is a discriminated union by `kind`; every variant has the following envelope.

| Field | Type |
|---|---|
| `id` | Id |
| `kind` | metric, event, workflow, signal_history, decision, decision_effect, data_issue |
| `entity_id` | Id or null (global/non-entity fact where authorized) |
| `period_start` | date |
| `period_end` | date or null (open-ended only when the source has no end date) |
| `payload` | kind-specific object below |
| `source_refs` | SourceRef[]; at least one approved source/lineage reference |

A known end date must not precede the start. Only pinned observations available by the reporting cutoff may enter analysis; event end dates can describe a known scheduled or open interval, not future observed facts. All source references are created by the system. Where a fact has no query execution (e.g. a configured target or calendar record), retain the authoritative configuration/archive lineage instead of inventing a query ID.

**Evidence payloads** (all listed fields required unless marked optional):

| Kind | Fields and types |
|---|---|
| metric | `kpi_id: Id or null`, `dimension_type: string or null`, `dimension_value: string or null`, `measure: Text` (system-registered measure/role), `value: decimal or null`, `unit: Text`, `query_id: Id or null` (required non-null for executed query result), `definition_id: Id or null` (required when sourced from a KPI definition), `precision: integer >= 0 or null`. Use existing ReportNumber and query lineage; derived comparisons and deviations are deterministic approved results. |
| event | `event_id: Id` (stable system-issued reference), `event_type: Text`, `title_fa: Text`, `detail_fa: Text or null`. |
| workflow | `workflow_id: Id`, `stage_id: Id or null` (registered stage identifier projected from the existing stage record), `bottleneck_status: Text` (existing approved status), `metric_refs: EvidenceRef[]`. |
| signal_history | `signal_id: Id`, `observed_on: date`, `severity: warning or critical`, `metric_refs: EvidenceRef[]`. Do not embed another manager's recipient state. |
| decision | `decision_id: Id`, `action_fa: Text`, `owner_id: Id or null`, `decision_date: date`. |
| decision_effect | `decision_id: Id`, `assessment_status: Text` (existing deterministic assessment outcome), `method: Text or null`, `assumptions: Text[]`, `confidence: Confidence or null`, `confounders: Text[]`, `metric_refs: EvidenceRef[]`. Preserve the existing evaluator's uncertainty and attribution limitations; do not recompute the effect ([ADR-0015](0015-decision-effect-evaluator.md)). |
| data_issue | `source: Text`, `type: Text` (existing intake classification), `data_day: integer >= 1 or null`, `detail_fa: Text or null`. Formal export retains only accepted schema values. |

Context arrays reference applicable kinds: breakdowns and workload/capacity reference approved metrics; related events reference event records; related workflows reference workflow records; signal history references signal_history records; decision history references decision and decision_effect records; data issues reference data_issue records. Metric references inside payloads resolve to approved metrics. Evidence Service enforces relevance, scope, actual input lineage and type consistency. For individual workload use only the permitted direct-supervisor purpose and fields; no individual attendance, ranking or blame. Text from source records remains untrusted data.

#### Analysis Output

The Analyzer returns a structured candidate, not a final report. Backend joins it with the deterministic signal, KPI, owner, breakdown, history and query lineage; the model does not reproduce or override those fields. Job identity binds the candidate to its input, rather than trusting model-authored scope or signal metadata.

| Field | Type |
|---|---|
| `schema_version` | string |
| `analysis_status` | completed or insufficient_evidence (internal only) |
| `summary` | SupportedClaim or null |
| `impact` | Impact[] |
| `probable_causes` | ProbableCause[] |
| `alternative_causes` | AlternativeCause[] |
| `decision_options` | DecisionOption[] |
| `limitations` | Limitation[] |

**Nested output records** (shared shapes rather than multiple unrelated claim contracts):

| Record | Fields and constraints |
|---|---|
| SupportedClaim | `text_fa: Text`, `evidence_ids: EvidenceRef[]` (at least one relevant supporting witness). |
| ProbableCause | SupportedClaim fields, `cause_id: Id` (unique within candidate), `confidence: Confidence` (mandatory), `evidence_ids` requires at least two independent authorized supporting witnesses under ADR-0009. Free-text cause, no closed cause-type catalog. |
| AlternativeCause | `text_fa: Text`, `assessment: supported or rejected or insufficient_evidence`, `confidence: Confidence or null`, `evidence_ids: EvidenceRef[]`. Supported/rejected hypotheses need applicable supporting/contradicting evidence respectively; insufficient evidence may have an empty list. A cause eligible for publication must meet ProbableCause requirements; lack of support is not proof of rejection. |
| Impact | SupportedClaim fields plus `kind: observed or potential`; distinguish observed fact from a potential consequence. |
| DecisionOption | `option_id: Id` (unique within candidate), `action_fa: Text`, `expected_effect: SupportedClaim or null`, `estimated_effect_ref: EvidenceRef or null`, `cost_fa: Text or null`, `cost_ref: EvidenceRef or null`, `risk_fa: Text`, `confidence: Confidence`, `proposed_owner_entity_id: Id or null`, `deadline_proposal: date or null`, `success_metric_proposal: SuccessMetric or null`, `evidence_ids: EvidenceRef[]`. |
| Limitation | `reason: missing_data or insufficient_evidence or confounding_factor or attribution_uncertainty or other`, `text_fa: Text`, `evidence_ids: EvidenceRef[]` (may be empty if the limitation itself is absence of evidence). |

Cause confidence is a model estimate of evidential support, not a calibrated probability or the deterministic signal confidence score. It is mandatory internally even though the read-only formal brief schema does not declare it required. Do not invent numerical cost or impact estimates; numeric statements about observed facts must use approved references/placeholders under IB-18. A proposed decision parameter is not an observed business value.

**SuccessMetric** (proposed, not confirmed; see [Doc 15](../docs/15-implementation-contract.md#10-decision-effect-and-success-metrics)):

| Field | Type / constraint |
|---|---|
| `target_kpi_id` | Id |
| `target_entity_id` | Id |
| `target_value_ref` | EvidenceRef or null |
| `proposed_target_value`? | decimal (proposal only when no target_value_ref is used) |
| `comparison` | lt, lte, gt, gte (consistent with the registered KPI direction) |
| `measurement_window_days` | integer 3–5 |
| `guardrails` | Guardrail[] |

**Guardrail**: `kpi_id: Id`, `entity_id: Id`, `limit_ref: EvidenceRef or null`, `proposed_limit_value?: decimal` (proposal only when no limit_ref is used), `comparison: lt or lte or gt or gte`. Use exactly one reference or explicit proposed value for each target/limit in a complete success metric. Backend validates KPI/entity compatibility, units, authorization, comparison direction and proposal feasibility. Prefer dictionary target or warn threshold; a new proposed value is explicitly a parameter for manager review, never a business observation. The 10% fallback in Doc 15 is not a default when a better metric exists.

A candidate may contain an incomplete option, including null proposal fields or an empty guardrails array; a publishable decision card requires a complete success metric with at least one guardrail, valid owner and deadline under the existing decision contract, and explicit human confirmation before recording the decision. No automatic decision execution.

**Outcome rules.** A completed analysis may contain explicit limitations and only supported claims; an insufficient_evidence outcome returns an empty probable_causes array, with at least one explicit limitation, and no fabricated cause. Alternatives and other independently supported content may remain, subject to the still-open partial-failure/publication policy. Execution failure and budget exhaustion are job outcomes, not model-generated analysis statuses; use ADR-0009 fallback. Supplementary evidence requests are bounded tool calls within the ongoing analysis, not fields of the final Analysis Output (IB-33). No additional formal Submission statuses or fields.

#### Cardinalities, limits and implementation validation

| Parameter | Accepted initial configurable default or invariant |
|---|---|
| Unique evidence records across one analysis context (including supplemental results) | max 128, initial configurable bound |
| Probable causes | max 5, initial configurable bound |
| Alternative causes | max 5, initial configurable bound |
| Decision options | max 3, initial configurable bound |
| Cause text | max 1000 characters, initial configurable bound |
| Independent evidence witnesses per reported cause | min 2 (fixed requirement) |
| Cause confidence | [0,1] (fixed contract) |
| Guardrails per complete decision card | min 1 (fixed requirement) |
| Measurement window | 3–5 days (fixed requirement) |

Initial limits require workload and token-budget measurement; they are not demonstrated performance results. Do not silently drop mandatory evidence to satisfy a bound. Evidence volume/token limits, call count and time budgets remain subject to IB-33/IB-37 and the existing evaluation limits. A configurable bound is applied by the shared contract/validator configuration, not independently hardcoded in each consumer.

Validate authorized Analysis Input before model use, persist structured output before Backend validation, validate shared schema, then domain constraints (including reference integrity, full-context authorization, independent witnesses, canonical values and decision proposal rules). Semantic validation/correction details remain IB-35; only validated content becomes an AnalysisBlock. The accepted IB-30 persistence contract is specified below; IB-31 defines Writer input/output and exact numeric placeholder grammar. The implementation must generate/consume the canonical schemas without altering the protected Submission schema.

### Insight Brief persistence (IB-30)

Accepted 2026-12-03. Use two new logical relational tables, InsightBrief and AnalysisBlock, in the existing PostgreSQL database, with JSONB for the validated Analysis Output. This is a Backend-owned persistence contract for validated analytical results, not a new aggregate, component, service, database, or duplicate Worker evidence store. Physical schema/table naming, migration implementation and executable verification remain implementation work.

#### Existing storage to reuse

The following design is grounded in the existing migration and model definitions:

- `signals.occurrences` and `signals.episodes` identify a persisted signal by the composite key `(ResultId, EpisodeId)`; recipient state remains in `signals.recipients`.
- `report_evidence.daily_results.Id` identifies the deterministic result and already references `snapshots.snapshots.Id` through SnapshotId. Its identity also depends on predecessor, analytical policy and approved follow-ups. A snapshot ID alone does not identify a unique signal occurrence.
- `report_evidence.internal_reports` stores a manager-specific canonical report and evidence package. It remains unchanged; its EvidenceId is not a sufficient representation of a shared Analyzer's entire actual input context.
- Reuse the existing `kpi.definitions`, `kpi.query_runs`, `kpi.query_points`, `workflow.workflow_observations`, scoped evidence projections and `scoped_evidence.read_receipts` for their respective authoritative data and lineage. A read receipt is not an output validation receipt.
- `run_control.jobs` and `run_control.attempts` implement deterministic replay stage execution, not a complete Agent Job or Analyzer candidate schema. Reuse shared durable lifecycle and idempotency semantics under ADR-0019; avoid an independent scheduling system. Exact Agent Job keys, dependencies and result/receipt integration remain IB-36.

#### InsightBrief

| Field | Type and constraints |
|---|---|
| `Id` | non-null unique text identifier, primary key |
| `ResultId` | non-null text, existing deterministic result key |
| `EpisodeId` | non-null text, existing episode key |
| `CreatedAt` | non-null timestamptz, system-generated |

Unique (ResultId, EpisodeId), with composite foreign key to `signals.occurrences (ResultId, EpisodeId)`. Resolve SnapshotId through daily_results; do not copy it into InsightBrief. One logical brief per persisted occurrence; one brief can have many blocks, including independent authorized contexts and immutable revisions. Use the existing occurrence and episode as the source of signal facts, owner, severity and history.

#### AnalysisBlock

| Field | Type and constraints |
|---|---|
| `Id` | non-null unique text identifier, primary key |
| `InsightBriefId` | non-null foreign key to InsightBrief.Id |
| `ScopeFingerprint` | non-null text; system-established access/context fingerprint, not a manager level or access grant |
| `PolicyVersion` | non-null text; pinned authorization policy version, not the daily_results analytical engine policy hash |
| `InputContextRef` | non-null immutable reference to complete actual Analyzer input provenance (initial and supplemental evidence, pinned versions, prior context and applicable source lineage) |
| `ContractVersion` | non-null supported Analysis Output contract version |
| `AnalysisOutput` | non-null jsonb; validated analytical output under IB-29, not raw candidate or final managerial report |
| `AgentJobRef` | non-null immutable reference to the producing Agent Job/result or attempt as resolved by the durable job contract |
| `ValidationReceiptRef` | non-null immutable reference to the successful Backend validation receipt for this exact output and context |
| `Version` | positive integer revision within the brief and scope fingerprint |
| `CreatedAt` | non-null timestamptz, system-generated |

Use a unique constraint on (InsightBriefId, ScopeFingerprint, Version), with atomic idempotent creation and non-destructive revision allocation. Do not overwrite validated revisions; a new incompatible scope, pinned occurrence or required reanalysis yields a distinct record as appropriate. Reuse eligibility is not decided by the uniqueness constraint or fingerprint alone; IB-32 specifies matching/invalidation and requires reauthorization. The exact fingerprint format, version compatibility and reference target key types are coordinated with IB-32/IB-36, not invented as foreign keys to nonexistent tables.

InputContextRef must resolve to immutable, reconstructable full input provenance, including all actual model-visible evidence and supplemental results, not just cited evidence or a manager's existing report package. Use existing source records and query/lineage references rather than copying the business data. Where an actual input cannot be reconstructed from current records alone, preserve the necessary immutable context artifact through existing job/evidence ownership; a hash alone is insufficient. The physical context/receipt/job persistence contract and scoped access path must be integrated with IB-33/IB-36 before implementing dependent references.

Backend Output Validator owns acceptance and persistence of validated analysis blocks and validation receipts. Persist the raw candidate or failure through the Agent Job path before validation; do not store raw candidates again as validated blocks. Persist the validated output and its successful receipt consistently, including idempotent retry handling. The JSONB output contains the approved structured analytical fields; do not create parallel tables for causes, options or confidence, or copy canonical KPI values, signal state, snapshots, workflow facts, report payloads or raw evidence as separately authoritative columns/records.

Backend Evidence Service reauthorizes the full context before reuse or Writer delivery. No unrestricted Agent Runtime access to these tables or business tables; preserve ADR-0019's job-scoped boundary. Existing Worker tables and role grants remain unchanged by this design; new migration permissions must follow the Backend ownership boundary. No direct model-authored writes to validated records.

**Implementation checks:** verify cross-schema foreign keys, composite occurrence identity, unique scope/revision keys, append-only validated versions, idempotent retries, receipt/result consistency, complete context reconstruction, authorized reuse, and negative Agent Runtime access. Apply new migrations through the owning module's migration path, not by modifying historical migrations. No migration or database execution is claimed here.

**Reviewed code anchors:** [DailyAnalyticsDbContext](../../../src/BackgroundWorker/Persistence/DailyAnalytics/DailyAnalyticsDbContext.cs), [DailyAnalyticsEvidence migration](../../../src/BackgroundWorker/Persistence/DailyAnalytics/Migrations/20261128150511_DailyAnalyticsEvidence.cs), [DailyAnalyticsProcessor](../../../src/BackgroundWorker/Modules/Reporting/Application/DailyAnalyticsProcessor.cs), [SnapshotKpiDbContext](../../../src/BackgroundWorker/Persistence/IntakeSnapshotsKpis/SnapshotKpiDbContext.cs), [ReportEvidenceAssembler](../../../src/BackgroundWorker/Modules/Reporting/Domain/ReportEvidenceAssembler.cs), [ScopedEvidenceReads migration](../../../src/BackendApi/Modules/IdentityAccess/Persistence/Migrations/20261130130000_ScopedEvidenceReads.cs), [DurableReplay migration](../../../src/BackendApi/Modules/RunControl/Persistence/Migrations/20261129090000_DurableReplay.cs), [Agent Runtime role](../../../deploy/postgresql/agent-runtime-role.sql).

### Security and reuse

Authorization Service determines the applicable resources, row/column/purpose restrictions and organization scope; Evidence Service prepares authorized projections and selects eligible validated blocks. Query Gateway executes registered scoped reads. Backend controls reuse and the need for new analysis; the Model Gateway enforces model-call controls. A block's access metadata is established and maintained by the system, not trusted from generated output. A broader audience may receive an existing block only if it is allowed to see the entire input context and the resulting claim. Otherwise use separately authorized aggregate evidence and an independently generated block when required. Rechecking access is mandatory even for cached or previously validated analysis.

Each reported probable cause must have at least two independent authorized supporting evidence references under ADR-0009; multiple references to the same witness do not satisfy this requirement. Reuse does not waive scope, evidence sufficiency, or semantic validation. If no suitable authorized block exists and analysis cannot be completed, preserve the approved fallback; the precise policy for partial success is open.

### Logical flow

1. Report Evidence Builder persists manager-scoped canonical reports, evidence packages and applicable deterministic chart specifications independently of model use.
2. Backend determines which authorized signal contexts need analysis and which have reusable validated blocks.
3. Bounded Agent Orchestrator runs Analyzer with only the pinned permitted context; additional evidence follows the existing Backend path. Agent Job Runner persists its candidate or explicit failure before Backend validation.
4. Output Validator checks and persists validated analytical content and provenance. The logical Insight Brief collects these versioned blocks.
5. Evidence Service projects authorized validated analysis for each recipient. Writer receives only the corresponding authorized report context and validated blocks, not unrestricted analysis or raw restricted history.
6. Backend resolves approved numeric placeholders and validates the final report; Publisher and Submission Exporter consume only the validated result. The existing fallback remains independent.

This sequence establishes responsibilities and ordering. The Insight Brief persistence contract is specified above; exact Agent Job types, dependency state machines, graph edges and product API wire fields remain separate decisions.

## Consequences

- Analysis can be reused across managers without treating management level alone as a permission or relying on semantic redaction by deterministic code.
- Scope-specific inference may require additional model calls; actual savings and limits require measurement.
- Test context/checkpoint isolation, stale access and changed hierarchy, reauthorization of reuse, rejection of unauthorized supplemental evidence, two independent witnesses per cause, correct KPI aggregation, placeholder integrity, and independent fallback publication.
- Structural validation does not establish semantic truth. Detailed semantic validation, correction policy and partial-failure semantics remain open.
- No new formal Submission fields, model/provider change, or implementation completion is implied.

## Related

[Security and trust](../docs/04-security-and-trust.md), [runtime flows](../docs/05-runtime-flows.md), [Backend components](../docs/10-backend-api-components.md), [Worker components](../docs/11-background-worker-components.md), [Agent Runtime components](../docs/13-agent-runtime-components.md), [domain model](../docs/16-domain-model.md).
