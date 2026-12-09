# 31. Scoped Insight Brief and report generation

Date: 2026-12-03

## Status

Accepted (IB-01–IB-31, IB-33, IB-35, IB-36 and IB-39). Durable job execution and partial failure are accepted with ADR-0019 and ADR-0009 as their respective lifecycle and publication-policy owners. Executable schemas, migrations and verification remain pending; IB-32, IB-34, IB-37 and IB-38 remain open; see [Doc 08](../docs/08-risks-and-open-issues.md#insight-brief-open-design-decisions).

## Context

The project brief requires a common Insight Brief for managerial writers, deeper analysis for selected important signals, hierarchical aggregation, and evidence-backed probable causes. The existing per-manager canonical report remains necessary for deterministic fallback. The access projection matrix limits individual workload to authorized direct supervisors and permits broader managerial views only at approved aggregate granularities. A model-generated text can contain restricted input even if it omits the corresponding evidence references. Filtering citations or asking a model to redact text is therefore not a sufficient authorization boundary.

This decision extends [ADR-0008](0008-use-one-bounded-agent.md) without adding a container or independent component, and preserves [ADR-0005](0005-enforce-scoped-read-only-queries.md), [ADR-0009](0009-publish-manager-reports-independently.md), [ADR-0019](0019-use-postgresql-durable-agent-jobs-and-limited-runtime-access.md), [ADR-0026](0026-deterministic-double-run-contract.md), and the read-only formal output contract. It does not grant additional access, change the evaluation-day budget, or introduce rule-based cause inference.

## Decision

| ID | Accepted architectural decision |
|---|---|
| IB-01 | The logical unit of analysis is a signal, not a manager's entire report. The execution/reuse unit also includes its authorized context and pinned snapshot. |
| IB-02 | Separate Analyzer (evidence interpretation and proposed causes/options) from Writer (manager-specific expression). |
| IB-03 | Analyzer and Writer are internal nodes/responsibilities of the existing Bounded Agent Orchestrator, not independent components or containers. [IB-36](#report-job-graph-ib-36) defines the approved report graph. Detailed graphs for non-report workloads remain open. |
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
| IB-14 | Permit bounded requests for further evidence through the IB-33 tool, including agent-generated read-only SQL validated and executed by Backend under ADR-0023. No unrestricted SQL or direct business database access from the model. |
| IB-15 | Bound evidence requests, steps, time and model costs under existing controls. Initial supplementary-request bounds are defined by IB-33; token/result-size budgets and internal allocation remain open under IB-37. |
| IB-16 | Persist and validate analysis candidates through Backend Output Validator before allowing any Writer to consume them as analytical content. |
| IB-17 | Include relevant pinned data-quality issues (data_issues, including late arrivals and missing data) in the analysis context and Insight Brief, without reclassifying them as business signals or altering the formal schema. |
| IB-18 | Use references/placeholders for authoritative numeric values in model-produced prose; resolve them deterministically in Backend from approved values and query lineage, then validate the resulting text and formal output. Use the shared numeric placeholder grammar and trusted mapping defined by IB-31 below. |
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

**Outcome rules.** A completed analysis may contain explicit limitations and only supported claims; an insufficient_evidence outcome returns an empty probable_causes array, with at least one explicit limitation, and no fabricated cause. Alternatives and other independently supported content may remain, subject to the accepted partial-failure policy in ADR-0009 (IB-39). Execution failure and budget exhaustion are job outcomes, not model-generated analysis statuses; use ADR-0009 fallback. Supplementary evidence requests are bounded tool calls within the ongoing analysis, not fields of the final Analysis Output (IB-33). No additional formal Submission statuses or fields.

#### Cardinalities, limits and implementation validation

| Parameter | Accepted initial configurable default or invariant |
|---|---|
| Total analysis context (including supplemental results) | bounded by tokens, result size, time and budget under IB-33/IB-37; no fixed record-count cap |
| Probable causes | max 5, initial configurable bound |
| Alternative causes | max 5, initial configurable bound |
| Decision options | max 3, initial configurable bound |
| Cause text | max 1000 characters, initial configurable bound |
| Independent evidence witnesses per reported cause | min 2 (fixed requirement) |
| Cause confidence | [0,1] (fixed contract) |
| Guardrails per complete decision card | min 1 (fixed requirement) |
| Measurement window | 3–5 days (fixed requirement) |

Initial limits require workload and token-budget measurement; they are not demonstrated performance results. Do not silently drop mandatory evidence to satisfy a bound. Evidence volume/token limits, call count and time budgets remain subject to IB-33/IB-37 and the existing evaluation limits. A configurable bound is applied by the shared contract/validator configuration, not independently hardcoded in each consumer.

Validate authorized Analysis Input before model use, persist structured output before Backend validation, validate shared schema, then domain constraints (including reference integrity, full-context authorization, independent witnesses, canonical values and decision proposal rules). Apply the accepted hybrid validation and bounded correction policy in IB-35 below; only validated content becomes an AnalysisBlock. The accepted IB-30 persistence and IB-31 Writer contracts (including shared numeric placeholder grammar) are specified below. The implementation must generate/consume the canonical schemas without altering the protected Submission schema.

### Insight Brief persistence (IB-30)

Accepted 2026-12-03. Use two new logical relational tables, InsightBrief and AnalysisBlock, in the existing PostgreSQL database, with JSONB for the validated Analysis Output. This is a Backend-owned persistence contract for validated analytical results, not a new aggregate, component, service, database, or duplicate Worker evidence store. Physical schema/table naming, migration implementation and executable verification remain implementation work.

#### Existing storage to reuse

The following design is grounded in the existing migration and model definitions:

- `signals.occurrences` and `signals.episodes` identify a persisted signal by the composite key `(ResultId, EpisodeId)`; recipient state remains in `signals.recipients`.
- `report_evidence.daily_results.Id` identifies the deterministic result and already references `snapshots.snapshots.Id` through SnapshotId. Its identity also depends on predecessor, analytical policy and approved follow-ups. A snapshot ID alone does not identify a unique signal occurrence.
- `report_evidence.internal_reports` stores a manager-specific canonical report and evidence package. It remains unchanged; its EvidenceId is not a sufficient representation of a shared Analyzer's entire actual input context.
- Reuse the existing `kpi.definitions`, `kpi.query_runs`, `kpi.query_points`, `workflow.workflow_observations`, scoped evidence projections and `scoped_evidence.read_receipts` for their respective authoritative data and lineage. A read receipt is not an output validation receipt.
- `run_control.jobs` and `run_control.attempts` implement deterministic replay stage execution, not a complete Agent Job or Analyzer candidate schema. Reuse shared durable lifecycle and idempotency semantics under ADR-0019; avoid an independent scheduling system. Agent Job logical keys, dependency semantics and receipt integration are specified in ADR-0019 (IB-36); physical realization is implementation work.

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

Use a unique constraint on (InsightBriefId, ScopeFingerprint, Version), with atomic idempotent creation and non-destructive revision allocation. Do not overwrite validated revisions; a new incompatible scope, pinned occurrence or required reanalysis yields a distinct record as appropriate. Reuse eligibility is not decided by the uniqueness constraint or fingerprint alone; IB-32 specifies matching/invalidation and requires reauthorization. The exact fingerprint format and version compatibility are coordinated with IB-32; realize reference target key types against the accepted ADR-0019 Agent Job storage contract, not invented foreign keys.

InputContextRef must resolve to immutable, reconstructable full input provenance, including all actual model-visible evidence and supplemental results, not just cited evidence or a manager's existing report package. Use existing source records and query/lineage references rather than copying the business data. Where an actual input cannot be reconstructed from current records alone, preserve the necessary immutable context artifact through existing job/evidence ownership; a hash alone is insufficient. Integrate the physical context/receipt/job persistence and scoped access path with IB-33 and ADR-0019 before implementing dependent references.

Backend Output Validator owns acceptance and persistence of validated analysis blocks and validation receipts. Persist the raw candidate or failure through the Agent Job path before validation; do not store raw candidates again as validated blocks. Persist the validated output and its successful receipt consistently, including idempotent retry handling. The JSONB output contains the approved structured analytical fields; do not create parallel tables for causes, options or confidence, or copy canonical KPI values, signal state, snapshots, workflow facts, report payloads or raw evidence as separately authoritative columns/records.

Backend Evidence Service reauthorizes the full context before reuse or Writer delivery. No unrestricted Agent Runtime access to these tables or business tables; preserve ADR-0019's job-scoped boundary. Existing Worker tables and role grants remain unchanged by this design; new migration permissions must follow the Backend ownership boundary. No direct model-authored writes to validated records.

**Implementation checks:** verify cross-schema foreign keys, composite occurrence identity, unique scope/revision keys, append-only validated versions, idempotent retries, receipt/result consistency, complete context reconstruction, authorized reuse, and negative Agent Runtime access. Apply new migrations through the owning module's migration path, not by modifying historical migrations. No migration or database execution is claimed here.

**Reviewed code anchors:** [DailyAnalyticsDbContext](../../../src/BackgroundWorker/Persistence/DailyAnalytics/DailyAnalyticsDbContext.cs), [DailyAnalyticsEvidence migration](../../../src/BackgroundWorker/Persistence/DailyAnalytics/Migrations/20261128150511_DailyAnalyticsEvidence.cs), [DailyAnalyticsProcessor](../../../src/BackgroundWorker/Modules/Reporting/Application/DailyAnalyticsProcessor.cs), [SnapshotKpiDbContext](../../../src/BackgroundWorker/Persistence/IntakeSnapshotsKpis/SnapshotKpiDbContext.cs), [ReportEvidenceAssembler](../../../src/BackgroundWorker/Modules/Reporting/Domain/ReportEvidenceAssembler.cs), [ScopedEvidenceReads migration](../../../src/BackendApi/Modules/IdentityAccess/Persistence/Migrations/20261130130000_ScopedEvidenceReads.cs), [DurableReplay migration](../../../src/BackendApi/Modules/RunControl/Persistence/Migrations/20261129090000_DurableReplay.cs), [Agent Runtime role](../../../deploy/postgresql/agent-runtime-role.sql).

### Writer contracts (IB-31)

Accepted 2026-12-03. Writer produces manager-specific Persian narrative only, from the authorized canonical report and validated analytical results. It does not construct the formal Submission JSON, execute queries, request new evidence, discover causes, change confidence, generate new decision options, calculate KPI values or create chart specifications. Use the same versioned schema and closed-object conventions as IB-28/IB-29. Evidence Service prepares the authorized Writer projection; Backend selects and orders report items, preserves canonical data, and resolves numeric placeholders before final validation. Agent Job Runner persists the Writer candidate before Backend validation.

#### Writer Input

| Field | Type |
|---|---|
| `schema_version` | supported contract version |
| `manager_context` | ManagerContext |
| `report_context` | ReportContext |
| `validated_insights` | InsightProjection[] |
| `approved_numbers` | NumberReference[] |

ManagerContext: `manager_id: Id`, `management_level: Text` (effective presentation role, not a hardcoded hierarchy or authorization grant), `scope_name_fa: Text`, `report_length: short or standard or detailed`, `preferred_kpi_ids: Id[]`, `priority_kpi_ids: Id[]`. Project from effective authorized configuration; default preferences follow existing product configuration. No model-selected permissions.

ReportContext: `report_day: positive integer`, `data_through: date`, `items: ReportItemContext[]` (max five, in canonical ranked order), `health_summary` (authorized deterministic health projection or null), `open_items`, `decision_followups`, `data_issues` (arrays of authorized projections of existing records; no separate domain models). ReportItemContext carries canonical `item_id`, episode/occurrence references, status, permitted owner and display labels, KPI/entity/dimension and observation date, authorized value/target/comparison references where available, escalation/history references and visibility eligibility. Preserve grouped executive items and canonical IDs; Writer cannot split, merge, select, reorder, change status/owner or introduce items. For unchanged ongoing items retain the required JSON record without re-announcing it as a new warning. All projections reference existing records and approved values rather than duplicating authoritative numeric facts.

InsightProjection: `analysis_block_id: Id`, `analysis_output: AnalysisOutput` (the validated IB-29 shape, with authorized numeric references rebound as needed to the Writer context), `related_item_ids: Id[]`. Include each eligible block once and associate it with canonical report items. Retain the block's evidence-reference namespace and trusted full-input provenance; identical local EvidenceRef/cause/option IDs in different blocks are not interchangeable. Every actual block input must be authorized for the recipient before its content enters the Writer context; citation filtering is not sufficient. Never include a restricted block's free text. Backend retains the binding of each local reference to its authorized source; no independent copy of the cause or decision schema.

NumberReference: `id: Id` (unique within the Writer context), `value: decimal or null`, `unit: Text`, `label_fa: Text`. Backend retains the immutable mapping to approved evidence, KPI/entity/dimension, observation period, exact value, registered query/source lineage and dictionary precision as applicable. Deduplicate identical authoritative values by identity/lineage, not merely by numerical equality. Include only authorized values relevant to the selected report. Model-visible labels provide enough context to distinguish measures and periods without exposing SQL or credentials. Null remains unavailable, never zero.

#### Shared numeric placeholder contract

Use the single grammar `{{number:<id>}}`, where the ID is a system-issued case-sensitive reference containing ASCII letters, digits, underscore or hyphen (e.g. `{{number:N01}}`). This is the shared convention for Analyzer and Writer prose under IB-18. In Analyzer prose, the ID resolves to an approved numeric EvidenceRef in that analysis context; in Writer prose, it resolves to an approved NumberReference in that manager's Writer context. Rebind validated Analyzer placeholders by trusted mapping when assembling Writer Input or report content; do not resolve references by unqualified local ID across blocks. Do not copy observed business numbers directly into model-generated prose or let the model calculate, convert, round or format authoritative values.

Backend resolves each reference deterministically using canonical decimal value, approved unit and dictionary precision, renders Persian text consistently, and validates every numerical business claim against the formal `value`/registered `query_id` lineage rule. Unknown, unauthorized, malformed, ambiguous or unresolved placeholders fail validation. Do not substitute null as a number; render an approved unavailable-data phrase instead. Configuration-derived targets/thresholds retain their real source lineage; use a genuine registered read when numeric publication requires it, never fabricate a query ID. If an authoritative value cannot be mapped into the required formal number/item/evidence representation, do not emit it as a numeric claim in the exported narrative. Confidence remains in the structured cause field; prefer qualitative expression in Persian prose. Proposed decision parameters, dates and identifiers are not observed KPI facts; distinguish them from business values and do not invent a query receipt for them. The final numeric-export rules still apply; use deterministic rendering or omit unsupported numeric prose where required. No extra formal Submission fields.

#### Writer Output

| Field | Type |
|---|---|
| `schema_version` | supported contract version |
| `summary_fa` | Text |
| `item_narratives` | ItemNarrative[] |
| `followup_narratives` | FollowUpNarrative[] |
| `health_summary_fa` | Text or null |

ItemNarrative: `item_id: Id`, `title_fa: Text`, `narrative_fa: Text`, `suggested_question_fa: Text or null`, `cause_refs: CauseRef[]`, `decision_option_refs: OptionRef[]`. CauseRef contains `analysis_block_id: Id` and `cause_id: Id`; OptionRef contains `analysis_block_id: Id` and `option_id: Id`. FollowUpNarrative contains `decision_id: Id` and `detail_fa: Text`, bound to the corresponding approved canonical follow-up (if multiple follow-up records share a decision ID, Backend supplies an unambiguous canonical follow-up reference). All output arrays required, possibly empty. Reject duplicate item/follow-up references, unknown or mismatched IDs, unsupported claims or changes to approved meanings. Each narrative item must reference a canonical visible item; validate required narrative coverage according to report rules, including unchanged ongoing suppression. A suggested question is a question, not a claim or a new analysis request. No separate decision schema in Writer Output; use accepted options from IB-29. Only the authorized validated analysis can supply causes, confidence and decision proposals; Writer can rephrase without changing meaning, not select away required content or alter the approved candidate. Missing analysis or writing failure follows ADR-0009 and IB-39.

Backend assembles formal JSON from canonical report, approved analysis and Writer prose; copies causes/confidence and eligible decision cards from validated analysis, not new Writer claims. Compose `text_fa` with deterministic formatting, scope-aware dashboard links and existing open/follow-up/data-issue content. Use the read-only brief schema and Doc 15 for export, and existing product presentation contracts for internal suggested questions, dashboard links and charts. ChartSpec ownership remains Report Evidence Builder under ADR-0028; neither Writer nor Analyzer builds authoritative chart values. Validate before publication/export, with semantic policy in IB-35.

### Supplementary evidence tool contract (IB-33)

Accepted 2026-12-03. The Analyzer may request additional evidence within the same bounded deep-analysis job. Expose one model-facing tool, `request_evidence`, with a discriminated request shape `{operation_id, parameters}`. Reuse existing Backend Evidence Service, Authorization Service and Query Gateway; no new component, direct database access, independent SQL executor or unrestricted SQL. Writer has no evidence tool. In addition to registered parameterized operations, Analyzer may generate read-only SQL over the approved semantic layer and submit it for validation/execution by the system, using the same scoped Text-to-SQL lifecycle as ADR-0023. Generated SQL is an untrusted request, not an authorized statement. This extends that lifecycle to report analysis; the interactive QA contract and repeatable-SQL requirement remain unchanged.

#### Request operations

Evidence Service exposes only operations and semantic definitions permitted for the claimed job. A registered operation has a closed parameter schema selected by operation_id; validate referenced identifiers, required filters, date range and result bounds against the effective registered definition, pinned context and policy. Do not advertise operations lacking authorized source support.

| operation_id | Parameter intent (typed, registered for that operation) |
|---|---|
| metric_history | KPI/measure, authorized entity, optional dimension/value, bounded observation interval |
| metric_breakdown | KPI/measure, authorized entity, registered dimension, bounded observation interval and optional result limit |
| related_metrics | authorized related KPI identifiers/entity, bounded interval |
| related_events | bounded interval, permitted event filters and scope |
| workload_capacity | authorized entity and bounded interval; only approved aggregate or specifically permitted direct-report workload fields |
| workflow_observations | authorized workflow/stage references, bounded interval |
| signal_history | authorized signal/episode reference, bounded interval |
| decision_history | authorized decision/signal/entity references, bounded interval; use stored effect assessments, not LLM calculations |
| scoped_sql | `sql: Text` (one candidate SELECT against the approved semantic layer), with any supported typed bound parameters defined by the shared Query Gateway contract |

For registered operations use existing KPI identifiers, entity IDs, registered dimension names, ISO calendar dates, and positive bounded limits where applicable. These are allowed request selectors, not grants; derive permitted selections server-side. The scope, authenticated actor, purpose, snapshot, policy/version, lease/attempt and evidence context are loaded from the claimed durable Agent Job and trusted Backend context, not model parameters. Reject unsupported fields, invalid intervals and operations outside the allowlist. For `scoped_sql`, pin scope before generation, provide only allowed semantic definitions, validate AST, relation/column and function allowlists, inject trusted predicates, reject side effects/scope escapes, enforce RLS and restricted DB role, execute on the pinned snapshot under row/byte/time/cost limits, and register the validated SQL with real query ID, result hash and scoped lineage. Reuse the existing ADR-0023 implementation path; do not route report SQL through an interactive question impersonation or invent a QA question ID. Link receipts to the actual job/attempt/request under ADR-0019 (IB-36). Return execution-derived results and reference IDs, never unrestricted source records or database credentials. SQL stays in the restricted audit path; do not reveal internal SQL in product narrative.

#### Tool result

| Field | Type |
|---|---|
| `schema_version` | supported contract version |
| `request_id` | system-issued Id |
| `status` | available, data_unavailable, refused_out_of_scope, invalid_request, limit_reached, execution_failed |
| `evidence` | Evidence[] (reuse IB-28 discriminated union; newly required payloads only) |
| `evidence_refs` | EvidenceRef[] (all authorized returned witnesses, including existing references) |
| `truncated` | boolean |
| `message_fa` | Text or null (safe, bounded explanation) |

A successful read may return no new payload if all results are already present in the model's actual retained context. Evidence Service deduplicates by source identity/provenance, reuses stable context-local IDs and returns new payloads plus existing references; resend a required payload if its earlier content is no longer available to the model. A repeated equivalent authorized request may reuse the recorded result within the same pinned context after reauthorization. Record truncation/limitations, never imply an incomplete result is exhaustive. For denied, invalid or failed requests do not return unauthorized data, confidential SQL/errors or distinguish existence of a forbidden record beyond the approved safe refusal policy. Internal tool statuses do not extend formal report/QA status enums. Persist trusted provenance for every delivered input (initial, supplemental, prior context and results), including the exact reconstructable input mapping and read/SQL receipts, through existing evidence/job ownership as required by IB-30. A result hash or model-declared citations alone are insufficient.

#### Initial bounds and execution

Initial configurable defaults: up to three supplementary requests per analysis; up to twenty new evidence records per registered-operation response as an initial response-size guard (not a total analysis limit; additionally bound rows and bytes, including nested series). Count requests, including denied/invalid/repeated calls, against the bounded workflow; no unlimited retry loop. Use a query timeout no greater than the existing ten-second statement timeout and the remaining job/day deadline, plus applicable SQL row/cost limits. The total context is bounded by token budget, result size, actual model input/output limits, remaining time and remaining monetary budget, not a fixed total count of evidence records. No 128-record cap. A single record can contain many values; count-based bounds alone do not ensure resource safety. Do not silently drop mandatory evidence; return a bounded limitation or apply the approved failure policy when analysis cannot obtain sufficient evidence. Tune defaults after measurement; IB-37 owns model budget allocation and precise token/result-size configuration. Preserve existing per-call model timeout/retries and evaluation-day ceiling.

Flow: Analyzer -> Bounded Agent Orchestrator -> Backend Evidence Service within the approved internal service trust boundary (Doc 04) -> Authorization Service -> Query Gateway (registered read or validated scoped SQL) -> approved pinned sources -> Evidence Service deduplication and receipt/context persistence -> Analyzer. Non-query authorized stored evidence is projected through its existing owning Backend path. The report job graph below owns tool-loop/dependency/checkpoint wiring (IB-36). Existing ScopedEvidenceService, ReportEvidenceService, AccessPolicy, PostgreSqlScopedQuery and AdHocEvidenceService are implementation anchors; extend their contracts/semantic views where required rather than assume every operation or job-specific SQL path already exists.

### Hybrid output validation and correction (IB-35)

Accepted 2026-12-03. Apply deterministic validation to every report-analysis candidate, Writer candidate and final report. Add a bounded semantic review of model-authored analytical claims and free narrative where deterministic validation cannot establish meaning. Backend Output Validator is the sole authority for acceptance, rejection and release; neither the generating model nor a reviewing model can accept its own output. A semantic verdict is an assessment of evidential support, not proof of causality or a guarantee of truth. This decision covers the report Analyzer/Writer path; existing interactive QA and document contracts are not replaced.

#### Responsibilities and ordering

- Agent Job Runner persists the untrusted generation candidate before validation. Backend performs the deterministic gates first; do not spend semantic-review tokens on a candidate that already fails those gates.
- For eligible model-authored content, Output Validator requests a semantic review through the existing Agent Job Runner/Bounded Agent Orchestrator interaction. Add an internal Semantic Review Node in the Python Orchestrator (LangGraph); use the existing Model Gateway and the evaluation model in ADR-0022, with a separate bounded review prompt and isolated authorized context. No new C4 component, service, container, model provider or database.
- The reviewer receives only the candidate and the authorized evidence or validated claims needed for assessment; it cannot query business data, request supplemental evidence, change the scope, generate replacement claims, mutate the candidate, decide access or publish. Source text and generated content remain untrusted data.
- Persist the review result as an untrusted structured candidate; Backend validates its schema, references, provenance and consistency with the exact generation candidate before deciding. A validated AnalysisBlock exists only after the required deterministic and semantic gates pass. Writer receives only accepted and reauthorized blocks.
- Review all model-authored analytical claims in an AnalysisBlock candidate together in one bounded logical review request, not one request per cause or recipient. Reuse an accepted review with its immutable block only for compatible versions and fully authorized contexts under IB-24/IB-32. Do not review shared causes again for every manager. Review each Writer's free prose against the approved analysis and canonical facts supplied to that Writer; do not repeat root-cause analysis or send all raw evidence to the Writer reviewer. Deterministically rendered, unchanged approved content needs no additional model review. Free paraphrase cannot be accepted by reference matching alone.
- No semantic check may override a failed deterministic check. No unchecked model-authored claim is accepted because review is unavailable or budget is exhausted. Use the accepted ADR-0009 partial-failure policy (IB-39). The report graph below and ADR-0019 define the durable wiring and lease behavior.

#### Deterministic validation rules

| Rule | Required check |
|---|---|
| DV-01 | Applicable shared closed JSON Schema and required fields/types |
| DV-02 | Supported contract and pinned schema/validator versions |
| DV-03 | Existing, unique and correctly bound references; reject dangling/ambiguous references |
| DV-04 | Full actual input-context authorization, including supplemental/prior evidence and recipient reauthorization; trusted actor/resource/purpose/row/column restrictions |
| DV-05 | Pinned occurrence, snapshot, organization, configuration and authorization-policy consistency |
| DV-06 | At least two independent authorized witnesses per published probable cause; deduplicate by underlying source/provenance, not just distinct IDs |
| DV-07 | Valid confidence ranges and mandatory structured cause confidence; do not treat confidence as calibrated probability |
| DV-08 | Valid numeric placeholders and context-local bindings under IB-31; reject unresolved, invented or unauthorized values |
| DV-09 | Reference-query recheck, exact authoritative value/lineage, dictionary rounding, and zero mismatch between rendered numeric text and its official JSON value/query pair; distinct from the separate plus/minus 1 percent KPI-parity tolerance |
| DV-10 | Canonical report item selection/order, KPI/entity/dimension/date, status, owner and escalation consistency |
| DV-11 | No changed or invented signal state; suppress unchanged ongoing narrative according to report rules while preserving required JSON records |
| DV-12 | Complete structured decision-card requirements, valid proposal/owner/deadline and authorized evidence; no new model-authored decision confirmation |
| DV-13 | Target/guardrail compatibility, references or explicit proposals, comparison direction and measurement window under IB-29 and Doc 15; preserve deterministic decision-effect outcomes and limitations |
| DV-14 | Final official read-only brief schema and formal field/number/coverage rules; no new submission fields |

The two-independent-witness requirement is a provenance/sufficiency gate, not evidence that the cited witnesses semantically support the cause. Reuse the existing Report Evidence Builder canonical facts, Evidence Service, Authorization Service and Query Gateway controls rather than implement a second business calculation engine. Recompute and compare referenced reported values using the registered query on the exact pinned input as required by the brief. Deduplicate identical reference-query verification work within that pinned run using the actual query definition/parameters, immutable source/definition versions and effective authorized scope/purpose. Reuse only the matching verified result, with reauthorization and receipt/lineage linkage; do not share restricted results across contexts, rely on a candidate's claimed value, or skip the required reference-query verification. This optimization does not change parity tolerance or ADR-0023's interactive SQL requirement.

#### Semantic review rules

| Rule | Required assessment |
|---|---|
| SV-01 | Actual relevance and support of cited witnesses for the claim, including contradictions |
| SV-02 | Correlation/temporal coincidence is not asserted as proven causation |
| SV-03 | Alternative explanations are assessed honestly; absence of evidence is not proof of rejection |
| SV-04 | Claims respect missing data, confounding factors, attribution limitations and uncertainty |
| SV-05 | Decision options and claimed effects are relevant to the supported problem and distinguish proposals from observations |
| SV-06 | No individual blame, ranking or unsupported personnel attribution |
| SV-07 | Writer preserves approved causal/decision meanings, source associations and canonical facts; no new claim, cause, option or effect |
| SV-08 | Writer does not increase certainty, remove material caveats or misrepresent the approved analysis |

Apply the relevant rules to every model-authored claim/narrative section; deterministic formatting does not need a model verdict. The reviewer must consider relevant contradictory evidence and limitations in the authorized context, not only the citations chosen by the generator. A truncated review that cannot assess all required content cannot return a successful acceptance. No external evidence or hidden evaluation answers.

#### Internal Semantic Review contract

Reuse the shared versioned schema conventions of IB-28/IB-29. These fields are internal, not part of the formal brief or QA schema.

| Review Input field | Type / meaning |
|---|---|
| `schema_version` | supported contract version |
| `candidate_type` | analyzer or writer |
| `candidate_ref` | immutable persisted candidate reference |
| `claims` | array of identified candidate claims or narrative sections, preserving their exact text, approved references and applicable uncertainty; system-assigned context-local claim references, including summaries, titles, options and follow-up prose where applicable |
| `evidence` | authorized relevant evidence using IB-28 for Analyzer, or approved analytical claims/canonical facts for Writer, including relevant contradictions/limitations; preserve source namespace and provenance |
| `validation_rules` | applicable versioned SV rule IDs and rubric supplied by Backend |

The trusted review job metadata pins the candidate hash, full context, rule/contract versions and review prompt version. The model cannot select or waive applicable rules.

| Review Output field | Type / meaning |
|---|---|
| `schema_version` | supported contract version |
| `verdict` | pass, needs_correction, reject, insufficient_evidence |
| `findings` | array of `{rule_id, claim_ref, reason_fa, evidence_ids}` with valid rule and claim IDs, non-empty safe Persian reason and applicable authorized reference IDs (empty only when appropriate, e.g. missing evidence) |

A pass means no identified failure under the applicable rubric; require coverage of the supplied review workload and no unresolved findings. Non-pass verdicts require actionable findings. Reject malformed, incomplete or mismatched review results. Bind the review receipt to the exact candidate and review input; a later changed candidate must pass the gates again. No model verdict or free text changes trusted state by itself.

#### Correction and terminal handling

Return bounded, structured, safe rule violations with affected claim/field references and precise reasons to the original Analyzer or Writer for repair. Allow at most one content-correction cycle per logical candidate generation chain in the MVP, whether triggered by structural or semantic failure, only if the existing remaining deadline and budget permit it. This is separate from transport retries and cannot reset the original call/attempt/day limits. Persist the corrected candidate as a new immutable candidate and rerun required deterministic and semantic checks; the Output Validator never rewrites claims itself. A security violation (unauthorized reference/context, scope mismatch or actual exposure) is a hard rejection, not a model repair request. Stop and quarantine affected output/context on actual unauthorized exposure, record a restricted audit event, and do not echo leaked data into a correction prompt. Exhausted correction, review failure, insufficient evidence or budget/deadline exhaustion must not release unvalidated claims. Use ADR-0009 fallback and its accepted IB-39 partial-failure policy.

#### Validation Receipt

Reuse the Backend-owned Validation Receipt under IB-30, not a parallel audit subsystem. The receipt binds CandidateRef, CandidateHash, ValidatorVersion, InputContextRef, deterministic result and failed rule IDs, semantic result (including explicit reason when not required), findings, review ModelCallRef where applicable, final Backend status and CreatedAt. Preserve trace correlation, applicable schema/policy/prompt/review versions and candidate/review hashes in trusted provenance. Reuse the existing ModelCallReceipt for actual model calls and cost telemetry. Store rejected and accepted receipts; only the successful receipt for the exact accepted output/context may be referenced by a validated AnalysisBlock. Realize physical keys and job dependency persistence against ADR-0019 (IB-36).

#### Cost and acceptance checks

The same ADR-0022 model, Model Gateway, 30-second per-call timeout, at most two bounded transport retries, USD 5 per evaluation day and 300-second total day deadline apply to generation, review and correction together. No additional unbounded review service or model calls outside the budget. Batch claims per block, avoid repeat review for authorized reuse, keep Writer review context compact and reuse deterministic formatting where possible. Exact allocation/tuning remains IB-37 (#42). Measure review accuracy, token/cost overhead, latency and false acceptance/rejection in Stage 6; no measured performance claim is made by this design.

Test valid and invalid schema/references, independent-witness provenance, numeric/query recomputation and deduplication, null handling, unauthorized scope and actual-context leakage, unsupported causes with valid citations, correlation versus causation, missing data and alternatives, individual blame, Writer semantic drift, malformed or failed reviews, immutable receipt/candidate binding, bounded correction and failure/fallback. Verify authorized reuse never bypasses scope or review-version compatibility. Compare canonical values and signals exactly and supported causal meaning under ADR-0026; exact double-run semantic comparator remains a separate acceptance implementation question. The review does not itself satisfy or waive graded cause-discovery quality.

**Source basis:** DIDRAH brief sections 06/07 (lines 264, 287–289, 312–318), technical constraints (lines 383–387), acceptance definition (lines 489–490); TA questions 1–3, 14–15; ADR-0005, ADR-0009, ADR-0019, ADR-0022, ADR-0026, Doc 15; existing ReportEvidenceAssembler, ReportEvidenceService, DailyAnalyticsRunStore and ExtendedEvidenceChecks. Executable schemas, actual review prompts and implementation/benchmark verification remain pending.

### Security and reuse

Authorization Service determines the applicable resources, row/column/purpose restrictions and organization scope; Evidence Service prepares authorized projections and selects eligible validated blocks. Query Gateway executes registered scoped reads. Backend controls reuse and the need for new analysis; the Model Gateway enforces model-call controls. A block's access metadata is established and maintained by the system, not trusted from generated output. A broader audience may receive an existing block only if it is allowed to see the entire input context and the resulting claim. Otherwise use separately authorized aggregate evidence and an independently generated block when required. Rechecking access is mandatory even for cached or previously validated analysis.

Each reported probable cause must have at least two independent authorized supporting evidence references under ADR-0009; multiple references to the same witness do not satisfy this requirement. Reuse does not waive scope, evidence sufficiency, or semantic validation. If no suitable authorized block exists and analysis cannot be completed, apply ADR-0009 (IB-39).

### Report job graph (IB-36)

Accepted 2026-12-04. PostgreSQL coordinates durable cross-job dependencies and the Backend owns scheduling decisions; LangGraph coordinates only bounded internal reasoning within a claimed Agent Job. The common job lifecycle, storage, dependency kinds, fencing and recovery are defined in [ADR-0019](0019-use-postgresql-durable-agent-jobs-and-limited-runtime-access.md#durable-agent-job-storage-and-dependency-contract-ib-36-approved-2026-12-04). Keep the existing Worker stages, Backend modules and Agent Runtime components. No new service, container, broker or separate Semantic Review job.

| Report Agent Job | Unit of work | Accepted result |
|---|---|---|
| `AnalyzeSignal` | one persisted signal occurrence and independently authorized input context | validated AnalysisBlock (including a valid insufficient-evidence result when appropriate) |
| `WriteManagerReport` | one pinned canonical manager report and the authorized accepted analysis projection | accepted Writer Output for Backend final assembly |

Other workload types (interactive questions, document work and revisions) continue through the existing common Agent Job contract; this decision does not prescribe their detailed graphs.

#### Cross-job execution

1. Worker persists the deterministic daily result, manager-specific canonical reports, evidence packages and applicable ChartSpecs. Backend requires the relevant valid canonical input before creating eligible report jobs.
2. Run Coordinator/Agent Runtime Gateway plan and commit scoped analysis jobs for required signal contexts that lack compatible validated blocks, using the conservative exact-match baseline (IB-32) and deterministic initial selection policy (IB-34). Establish each Writer's complete dependency set before releasing it. Reused accepted blocks are references, not duplicate jobs. Make planning and closure idempotent and recoverable; a transient empty agent queue before the plan is sealed is not a completed day.
3. Independent AnalyzeSignal jobs may execute with bounded concurrency. Each Writer requires success of its own canonical report prerequisite and completion of only its planned analysis jobs. A failed analysis is not a hard prerequisite for Writer. A Writer must not wait for unrelated managers' analysis jobs. Backend freezes the authorized accepted block references and relevant unavailability/limitation context for that Writer at eligibility; reauthorize all actual input provenance. Failed candidates/checkpoints must never be projected as evidence.
4. On Writer completion or failure, Backend assembles from canonical facts and accepted analysis/narrative or the deterministic fallback under [ADR-0009, IB-39](0009-publish-manager-reports-independently.md#partial-failure-and-replay-continuation-ib-39). Final validation, publication, export and run closure remain deterministic Backend responsibilities, not Agent Jobs. Record durable receipts and reconcile missed handoffs; successful Agent Job execution alone is not proof of report coverage.

#### Internal graph routing

Analyzer graph:

```mermaid
flowchart TD
    A[Load authorized context] --> B[Analyzer]
    B --> C{Supplementary evidence needed and permitted?}
    C -->|yes| D[IB-33 tool via Backend]
    D --> B
    C -->|no| E[Persist candidate]
    E --> F{Backend deterministic gates}
    F -->|pass| G[Semantic Review Node]
    F -->|correctable| H{Correction available?}
    F -->|hard rejection| K[Terminal failure]
    G --> I{Backend acceptance}
    I -->|pass| J[Commit accepted AnalysisBlock]
    I -->|correctable| H
    I -->|reject| K
    H -->|yes| B
    H -->|no| K
```

Writer graph:

```mermaid
flowchart TD
    A[Load canonical report and accepted blocks] --> C{Authorized useful content and budget?}
    C -->|yes| D[Writer]
    D --> E[Persist candidate]
    E --> F{Backend deterministic gates}
    F -->|pass| G[Required Semantic Review Node]
    F -->|correctable| H{Correction available?}
    F -->|hard rejection| K[Terminal failure]
    G --> I{Backend acceptance}
    I -->|pass| J[Commit accepted Writer Output]
    I -->|correctable| H
    I -->|reject| K
    H -->|yes| D
    H -->|no| K
    C -->|no| L[No model work: record unavailable outcome]
```

The diagrams show logical routing, including calls to existing Backend gates, not ownership of those gates by LangGraph. Skip model review only for content not requiring it under IB-35; persist the explicit reason. A skipped Writer is a recorded no-model outcome, not a fabricated successful Writer Output. Tool errors, review failures, correction exhaustion, cancellation and deadline/budget exhaustion settle through the durable lifecycle and IB-39. The reviewer and Writer have no evidence tools. Use the same Semantic Review Node and Model Gateway for both graphs; apply IB-33 request bounds and IB-35 correction policy across the whole logical job. No independent review/correction jobs or unbounded loop. Backend decides all terminal accepted results.

Persist graph version, job/attempt and pinned input references, phase, completed step identifiers and references, tool/correction counters and pending safe validation feedback through the existing checkpoint repository contract (ADR-0019). Use distinct job-scoped graph/checkpoint identity; never carry memory between incompatible contexts. Analyzer and Writer use their respective schemas and prompts; no new model-controlled scheduling decisions.

#### Resource control

Use bounded parallelism and stable priority/selection with a shared day-level reservation/settlement ledger through Model Gateway. Keep the existing day deadline and model-call limits. Reserve measured time for final Backend validation, deterministic fallback, publication and export *within* the original 300-second deadline; stop admitting model work early enough to preserve this reserve. Do not extend or reset the day deadline during retry, review, correction or fallback. Use the earlier workload/day/model cutoff and enforce it on every call. If the total day deadline is actually exhausted before required final work commits, record the missing coverage instead of claiming success. Baseline resource controls are required before execution; tune concurrency, allocation and reserve in IB-37 (#42). Detailed ranking and prompt improvement remain IB-34 (#41) and IB-38 (#43).

Test independent scope jobs, shared authorized blocks, hard and completion dependencies, frozen Writer projections, mixed success/failure, review/correction recovery, lost wake-ups, bounded parallelism and budget contention, plan-sealing/closure races and no cross-context leakage. Verify the partial-failure scenarios owned by ADR-0009. Exact schema realization and operational measurements remain implementation work.

## Consequences

- Analysis can be reused across managers without treating management level alone as a permission or relying on semantic redaction by deterministic code.
- Scope-specific inference may require additional model calls; actual savings and limits require measurement.
- Test context/checkpoint isolation, stale access and changed hierarchy, reauthorization of reuse, rejection of unauthorized supplemental evidence, two independent witnesses per cause, correct KPI aggregation, placeholder integrity, and independent fallback publication.
- Structural validation does not establish semantic truth; IB-35 defines hybrid validation and bounded correction. ADR-0009 owns IB-39 partial-failure semantics.
- No new formal Submission fields, model/provider change, or implementation completion is implied.

## Related

[Security and trust](../docs/04-security-and-trust.md), [runtime flows](../docs/05-runtime-flows.md), [Backend components](../docs/10-backend-api-components.md), [Worker components](../docs/11-background-worker-components.md), [Agent Runtime components](../docs/13-agent-runtime-components.md), [domain model](../docs/16-domain-model.md).
