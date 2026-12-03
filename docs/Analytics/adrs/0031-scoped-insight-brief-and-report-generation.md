# 31. Scoped Insight Brief and report generation

Date: 2026-12-03

## Status

Accepted (architecture decisions IB-01–IB-27 and contract design decisions for IB-28/IB-29, as refined below). Exact nested input/output schemas and execution policies remain open; see [Doc 08](../docs/08-risks-and-open-issues.md#insight-brief-open-design-decisions).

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
| IB-13 | Use versioned JSON Schema and Pydantic for structured model inputs and outputs. Contract design is accepted in the Analyzer contracts section below; exact nested schemas remain open. |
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

Accepted contract design, 2026-12-03. The following field groups and invariants define the internal Analyzer interface, not the formal submission schema, public API, database table design, or complete machine-readable JSON Schema. Exact nested types, cardinalities, nullable-field rules and serialization constraints still need to be finalized under IB-28/IB-29. Use one deep-analysis contract in the MVP (IB-19); there is no `analysis_depth` field or normal-analysis mode.

#### Analysis Input

Evidence Service owns preparation of the authorized, bounded Evidence Bundle. It deduplicates equivalent witnesses by identity and provenance, assigns stable references within the bundle and preserves distinct evidence and query lineage. Include each evidence payload once; contextual sections reference its identifier instead of repeating values. Repeated references do not constitute independent evidence. Apply the same rule to supplementary tool results within the same authorized analysis context. Do not introduce a separate evidence-deduplication component.

| Field group | Required content |
|---|---|
| `schema_version` | Internal contract version. |
| `signal` | Pinned signal identifier, KPI, entity/dimension, observation period, owner, severity/reason, and references to current, comparison and target values where applicable and authorized. |
| `kpi_definition` | Relevant KPI definition, unit, desirable direction and applicable thresholds; use evidence references for authoritative numeric values. |
| `evidence` | Authorized evidence records with unique reference, kind, value or structured fact, unit where applicable, entity/dimension, period, source and query/lineage reference as applicable. Preserve null and missing-data semantics; do not fabricate unavailable values. |
| `breakdowns` | References to relevant authorized breakdowns (e.g. team, channel, product, time), where available. |
| `related_events` | References to relevant concurrent events where available and authorized. |
| `workload_capacity` | References to permitted workload and aggregate capacity observations where relevant. |
| `related_workflows` | References to relevant authorized workflow stages, observations and bottlenecks. |
| `signal_history` | References to relevant historical signal observations and escalation context. |
| `decision_history` | References to relevant authorized prior decisions and stored effect assessments. |
| `data_issues` | Relevant pinned data-quality issues, possibly empty; distinguish missing, late and duplicate data from actual business changes. |

The first four groups and `data_issues` are mandatory; the other groups are supplied when relevant, permitted and available. Send only the relevant bounded authorized context, not raw datasets, unrelated personal data, credentials, or SQL when results suffice. Trusted job metadata (including actor, snapshot, scope fingerprint, policy version, and full-context provenance) stays under system control outside the model-authored contract. The model receives the relevant observation date/period and authorized facts needed for reasoning. Model-returned metadata cannot authorize or expand scope.

#### Analysis Output

The Analyzer returns a structured analytical candidate, not the final managerial report. Deterministic KPI values, signal ownership/status, breakdown values, decision history and query lineage remain system-owned and are assembled into the Insight Brief without asking the model to reproduce them.

| Field group | Required content |
|---|---|
| `schema_version` | Internal contract version. |
| `analysis_status` | Internal analysis outcome (completed or insufficient evidence); execution failures remain durable job outcomes, not fabricated model results. |
| `summary` | Concise analytical conclusion with supporting evidence references. |
| `impact` | Evidence-backed impact statements; distinguish observed impact from potential impact. |
| `probable_causes` | Each cause contains `cause_id`, free-text `text_fa`, mandatory `confidence` in the range [0,1], and `evidence_ids` with at least two independent authorized supporting witnesses under ADR-0009. |
| `alternative_causes` | Alternative hypotheses, assessment and applicable evidence references; distinguish rejected from insufficiently supported hypotheses. |
| `decision_options` | Structured proposed action, expected effect, cost, risk, confidence, proposed execution owner, deadline and success metric (target KPI/value, measurement window and guardrail KPI/limit), with supporting references as applicable. Distinguish an incomplete option from a valid publishable decision card. |
| `limitations` | Missing evidence, uncertainty, confounders and attribution limitations. |

Confidence is the model's estimated degree of support for a probable cause, not a calibrated statistical probability or the deterministic signal confidence score. It is required internally even though the read-only formal brief schema does not declare it required for each cause. Do not use a fixed cause-type catalog. Use evidence references for observed numbers and the existing placeholder decision (IB-18) in prose; proposed decision parameters are not observed business facts. Do not invent numerical cost or effect estimates without approved supporting data. A publishable decision card must satisfy the existing [success metric contract](../docs/15-implementation-contract.md#10-decision-effect-and-success-metrics), including its guardrail, and remains subject to human confirmation.

Return no invented cause when independent support is insufficient; an internal insufficient-evidence outcome may have empty cause and option collections and explicit limitations. Do not add a new public report status. Supplementary evidence requests are bounded tool calls within the Analyzer's ongoing analysis rather than fields in the final Analysis Output; exact tool contract remains IB-33. Backend validates the persisted candidate before Writer use; semantic validation, correction and partial-failure details remain IB-35/IB-39.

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

This sequence establishes responsibilities and ordering, not exact Agent Job types, dependency state machines, graph edges, physical storage schema, or API wire fields.

## Consequences

- Analysis can be reused across managers without treating management level alone as a permission or relying on semantic redaction by deterministic code.
- Scope-specific inference may require additional model calls; actual savings and limits require measurement.
- Test context/checkpoint isolation, stale access and changed hierarchy, reauthorization of reuse, rejection of unauthorized supplemental evidence, two independent witnesses per cause, correct KPI aggregation, placeholder integrity, and independent fallback publication.
- Structural validation does not establish semantic truth. Detailed semantic validation, correction policy and partial-failure semantics remain open.
- No new formal Submission fields, model/provider change, or implementation completion is implied.

## Related

[Security and trust](../docs/04-security-and-trust.md), [runtime flows](../docs/05-runtime-flows.md), [Backend components](../docs/10-backend-api-components.md), [Worker components](../docs/11-background-worker-components.md), [Agent Runtime components](../docs/13-agent-runtime-components.md), [domain model](../docs/16-domain-model.md).
