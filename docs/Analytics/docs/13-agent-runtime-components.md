# Agent Runtime components

## Purpose and Scope

The Agent Runtime claims durable Agent Jobs from PostgreSQL and runs bounded LangGraph graphs. It produces structured candidates only. It does not own product truth.

## Runtime Technology

Python 3.12, LangGraph, Pydantic, and a PostgreSQL driver that remains an open decision.

## Trust Boundary

The Runtime has limited database access to Agent Job, Lease, Attempt, Checkpoint, Conversation, Candidate, and job-scoped Evidence views. It gets business evidence through Backend services.

## Allowed Responsibilities

- Claim leased Agent Jobs and persist candidate or terminal failure state.
- Run bounded report, interactive, or document decision-card graphs.
- Propose an optional structured `ChartIntent` for an interactive answer without supplying authoritative chart values.
- Apply model limits and store resumable checkpoints and scoped conversation turns.

## Forbidden Responsibilities

- Run arbitrary SQL against business tables.
- Calculate KPIs, change policy, run migrations, publish results, or confirm decisions.
- Produce authoritative chart values, `ChartSpec`, or ECharts options.
- Treat wake-ups as durable jobs.

> **Implementation source note.** This document and `16-domain-model.md` define the Agent Runtime boundaries used for implementation. The DSL is a visual overview. DDD rigour is limited to the invariants in doc 16 §3; checkpoint state is a repository adapter, not a component.

## Component Map (target)

Agent Job Runner claims work and invokes Bounded Agent Orchestrator. The orchestrator uses Conversation Service and Model Gateway. Checkpoint persistence is a repository adapter (`ICheckpointRepository`) behind the Runner and Orchestrator, not a component.

Removed as a component: PostgreSQL Checkpoint Store (demoted to a repository adapter; `Checkpoint` is resume state, not an aggregate).

## Internal Relationships

The Runner invokes one bounded graph. The graph uses the model through Model Gateway and persists checkpoints and conversation turns through repository adapters. `ConversationSession`/`ConversationTurn` are owned here, in the Conversation Service, not in the Backend Manager Interaction context.

## External Relationships

The Runtime claims from PostgreSQL, gets evidence and validation from the Backend API, calls the Language Model Provider, and can send redacted telemetry to the optional Collector.

## Component Sections

<a id="bounded-agent-orchestrator"></a>

### Bounded Agent Orchestrator

- **DSL identifier:** `agentOrchestrator`;
- **Display name:** Bounded Agent Orchestrator.
- **Purpose:** Coordinate one bounded report, interactive, or decision-card graph.
- **Responsibilities:** Load authorized evidence, manage bounded steps, use scoped conversation context where applicable, request model work, and return structured candidates. For reports, internal Analyzer and Writer responsibilities are distinct ([ADR-0031](../adrs/0031-scoped-insight-brief-and-report-generation.md)): Analyzer interprets permitted signal evidence and may submit bounded supplementary requests, including generated scoped SQL, through the [IB-33 tool](../adrs/0031-scoped-insight-brief-and-report-generation.md#supplementary-evidence-tool-contract-ib-33); Writer consumes the authorized validated analysis and report context under [IB-31](../adrs/0031-scoped-insight-brief-and-report-generation.md#writer-contracts-ib-31), produces narrative only and has no evidence tool. The internal Semantic Review Node assesses the required Analyzer/Writer claims after Backend deterministic checks using the existing Model Gateway and isolated review context under [IB-35](../adrs/0031-scoped-insight-brief-and-report-generation.md#hybrid-output-validation-and-correction-ib-35); it has no evidence tool or acceptance authority. Route safe correction requests to the original producer within the approved bound. Use the accepted single deep-analysis mode and Analyzer contracts in [ADR-0031](../adrs/0031-scoped-insight-brief-and-report-generation.md#analyzer-contracts-ib-28-and-ib-29). An interactive candidate can contain an optional `ChartIntent` with an allowed measure, time range, grouping, and chart type.
- **Inputs:** Claimed job, scope, evidence references, and graph configuration.
- **Outputs:** Structured candidate, optional untrusted `ChartIntent`, or terminal graph failure.
- **Interactive inputs:** Use the Backend's authorized scope, snapshot cutoff, approved view descriptions and scoped KPI discovery metadata. The cutoff is the last available evidence date. The Conversation Service supplies a bounded window of validated turns for resolving references. Use that window for conversational context only. A scope already pinned by Authorization and a measure set requested by the manager are sufficient inputs for a scoped multi-measure read. Ask for clarification when the intended measure or period is genuinely ambiguous. [Interactive flow](05-runtime-flows.md#interactive-question-and-manager-decision-flow) · [Ad-hoc read contract](../adrs/0023-adhoc-text-to-sql-contract.md#decision)
- **Owned state:** Graph state through checkpoint records written via `ICheckpointRepository`.
- **Dependencies:** Evidence Service, Conversation Service, Model Gateway, and the checkpoint repository adapter.
- **Security boundary:** Job scope and evidence references bound every graph. Keep independently authorized analysis contexts, memory and checkpoints isolated, including all supplementary evidence; do not carry restricted history into another scope.
- **Forbidden responsibilities:** Direct business SQL, KPI or chart-data calculation, `ChartSpec` construction, ECharts option construction, publication, or decision confirmation.
- **Failure behavior:** Persist a bounded failure and resumable checkpoint where allowed.
- **Idempotency:** Job attempt and checkpoint state control replay.
- **Observability:** Record graph, node, job, attempt, model calls, and trace ID with redaction.
- **Related ADRs:** ADR-0005, ADR-0008, ADR-0019, ADR-0020, ADR-0028.
- **Open issues:** Report graph, Analyzer/Writer, supplementary tool, hybrid validation and partial-failure design are accepted; implementation/verification remain pending. IB-32, IB-34, IB-37 and IB-38 remain open; detailed non-report graphs remain separate.

<a id="agent-job-runner"></a>

### Agent Job Runner

- **DSL identifier:** `agentJobRunner`;
- **Display name:** Agent Job Runner.
- **Purpose:** Claim leased jobs and persist a candidate or terminal failure.
- **Responsibilities:** Poll or accept a hint, claim a job, invoke the graph, persist generation/review outcomes, submit them to Backend Output Validator, route bounded review/correction requests under IB-35, and settle the attempt. Apply [ADR-0019](../adrs/0019-use-postgresql-durable-agent-jobs-and-limited-runtime-access.md) for durable state and [IB-36](../adrs/0031-scoped-insight-brief-and-report-generation.md#report-job-graph-ib-36) for report graph routing.
- **Inputs:** PostgreSQL Ready job or optional internal job-ID wake-up under [Doc 04](04-security-and-trust.md#internal-service-trust-mvp).
- **Outputs:** Persisted candidate, terminal failure, attempt, and validation request.
- **Owned state:** Job lease, attempt, and candidate state in PostgreSQL.
- **Dependencies:** PostgreSQL, Bounded Agent Orchestrator, and Backend Output Validator.
- **Security boundary:** A wake-up is a hint and grants no scope.
- **Forbidden responsibilities:** Execute an unclaimed job, carry evidence in a wake-up, or publish.
- **Failure behavior:** Persist attempt failure and allow lease recovery under policy.
- **Idempotency:** Claim and lease rules prevent concurrent execution.
- **Observability:** Record job, lease, attempt, outcome, and linked trace context.
- **Related ADRs:** ADR-0008, ADR-0011, ADR-0019, ADR-0020.
- **Open issues:** Shared evaluation job lifecycle is accepted (ADR-0019); workload deadline allocation and production dead-letter policy remain open.

<a id="conversation-service"></a>

### Conversation Service

- **DSL identifier:** `conversationService`;
- **Display name:** Conversation Service.
- **Purpose:** Store manager-scoped sessions and validated turns.
- **Responsibilities:** Append validated turns and return a bounded authorized history window.
- **Inputs:** Manager scope, session ID, validated turn, and history limit.
- **Outputs:** Stored turn receipt and bounded history.
- **Owned state:** `ConversationSession` aggregate with `ConversationTurn[]` entities in PostgreSQL.
- **Dependencies:** PostgreSQL.
- **Security boundary:** Sessions are manager-scoped and contain only validated content; history is truncated to a bounded window. This component owns conversation state; the Backend commits the job and pins the conversation reference but does not own the history.
- **Forbidden responsibilities:** Treat chat as business evidence or cross manager scope.
- **Failure behavior:** Return explicit storage or scope failure and omit unvalidated turns.
- **Idempotency:** Turn ID prevents duplicate append.
- **Observability:** Record session, turn ID, result, window size, and trace ID without full content.
- **Related ADRs:** ADR-0005, ADR-0008, ADR-0011, ADR-0019.
- **Open issues:** Retention remains open.

<a id="model-gateway"></a>

### Model Gateway

- **DSL identifier:** `agentModelGateway`;
- **Display name:** Model Gateway.
- **Purpose:** Apply token, time, retry, and cost limits to every model call.
- **Responsibilities:** Reserve against the applicable evaluation-day budget, redact and send bounded input, call the provider, settle cost, and return completion or failure. [Evaluation cost contract](15-implementation-contract.md#3-llm-provider-cost-and-secrets)
- **Inputs:** Authorized prompt, evidence subset, model policy, and budget.
- **Outputs:** Completion metadata and content or explicit failure.
- **Owned state:** Cost reservation and settlement metadata in PostgreSQL.
- **Dependencies:** PostgreSQL and Language Model Provider.
- **Security boundary:** Do not send secrets, full documents, or unauthorized business context.
- **Forbidden responsibilities:** Select unapproved scope, bypass limits, or treat a completion as validated product output.
- **Failure behavior:** Enforce the 30-second timeout and at most two bounded-backoff retries. Return an explicit failure or budget-exhausted result for durable outcome persistence; for report workloads Backend validates the preserved deterministic report under [ADR-0009](../adrs/0009-publish-manager-reports-independently.md). The Runtime does not invent substitute causes or decision cards.
- **Idempotency:** Call ID and reservation state prevent duplicate settlement.
- **Observability:** Record model metadata, tokens, cost, latency, status, and trace ID with redaction.
- **Related ADRs:** ADR-0008, ADR-0019, ADR-0020, ADR-0022.
- **Open issues:** Other generation parameters remain implementation configuration. The evaluation model is `deepseek/deepseek-v4.1-flash-1017` with temperature zero; `LLM_API_KEY`, `LLM_BASE_URL`, and `LLM_MODEL` are injected at run time (ADR-0022). For ad-hoc SQL generation, the model names only approved semantic views and never supplies a number (ADR-0023).

## Consolidation log (implementation model)

The following former component is intentionally absent from the implementation model. See `16-domain-model.md` §6 for the reasoning.

| Removed component | Disposition |
|---|---|
| PostgreSQL Checkpoint Store | Demoted to `ICheckpointRepository` adapter; `Checkpoint` is resume state, not an aggregate or a component |

`ModelCallReceipt` is likewise an append-only audit record inside Model Gateway, not an aggregate or a component. The job claim/lease/attempt contract is shared with the Worker stage runner through one specified durable-job contract (doc 16 §0.1), so the two runners do not duplicate that semantics.

## Container-level Open Issues

- Python PostgreSQL driver, workload deadline allocation, production dead-letter policy and detailed non-report LangGraph wiring remain open. ADR-0019 owns shared lifecycle, ADR-0031 owns report graph, ADR-0022 owns model-call controls and ADR-0009 owns fallback.
