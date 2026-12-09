# 19. Use PostgreSQL durable Agent Jobs and limited runtime access

Date: 2026-11-19

## Status

Accepted

## Context

Agent work can continue after the Backend API request ends. A process failure or a lost wake-up must not lose accepted work. The Agent Runtime also needs checkpoint and candidate state, but it must not receive unrestricted access to business data.

## Decision

PostgreSQL is the source of truth for durable Agent Jobs, leases, attempts, dependencies, checkpoints, conversation state, candidates, failures, and job-scoped evidence references. The evaluation envelope is fixed: at most 5 minutes per processing day, 4 CPU / 16 GB / no GPU, outbound network to the LLM API only, and identical numbers and discovered signals across two runs (ADR-0026). The Agent Runtime follows the DDD model in `docs/16-domain-model.md` (ADR-0024).

The Backend API creates the Agent Job and its trusted actor, scope, policy, context, and evidence references in one committed transaction. The Backend API returns the `job_id` only after the commit. It can then send an internal wake-up that contains the `job_id` under the [approved MVP internal service trust boundary](../docs/04-security-and-trust.md#internal-service-trust-mvp). This wake-up is optional and is only a hint.

The Agent Runtime claims a ready job from PostgreSQL. The claim uses a restricted database role and a concurrency-safe PostgreSQL operation. The Agent Runtime reloads the pinned actor, scope, policy, context, and evidence references before it runs the graph. It updates the lease and attempt state and records a candidate or an explicit failure.

Direct Agent Runtime database access is limited to:

- Agent Job
- Lease
- Attempt
- Dependency state needed by the claimed job
- LangGraph checkpoint
- Conversation state
- Candidate and failure state
- Job-scoped Evidence views

The Agent Runtime has no direct access to Orders, Customers, Organization, KPI fact tables, or unrestricted report data. It obtains business evidence through the Backend API Evidence Service and Query Gateway. It does not run arbitrary business SQL. It does not perform schema migration or policy changes.

## Alternatives rejected

- An in-memory queue is rejected because it cannot provide durable job state.
- The wake-up is rejected as a queue or source of truth because it can be delayed or lost.
- An unrestricted Agent Runtime database role is rejected because it would bypass scope and evidence controls.
- Direct arbitrary SQL from the Agent Runtime is rejected because it would bypass the Query Gateway.

## Consequences

Committed Agent Jobs survive process and wake-up failures. The Agent Runtime can resume bounded work from durable state. The Backend API remains the business-data and authorization boundary. PostgreSQL permissions and job-claim behavior require dedicated security and concurrency tests.

## Security impact

The Agent Runtime uses a restricted PostgreSQL role. Relation, column, row, purpose, and job-scope controls apply to its allowed state. Negative tests must prove that the role cannot read business tables or change database policies.

The dedicated privilege role is `orgpilot_agent_runtime`. Database initialization creates it without login or object grants. The Agent Job schema will grant access through job-scoped operations when those operations are available. For an existing installation, the database administrator can apply the [idempotent role script](../../../deploy/postgresql/agent-runtime-role.sql).

## Operational impact

Operators must monitor job age, lease state, attempt state, terminal failures, and unclaimed committed jobs. Wake-up failure must not stop claim and reconciliation behavior.

### Evaluation job lifecycle

- The run gives the complete processing day a 300-second operational deadline. A job inherits the earlier of the day deadline and its operation deadline where applicable. Business time remains pinned to the input calendar.
- A ready job can be claimed only after its declared prerequisites are satisfied (see dependency kinds below). Existing deterministic stages require success. PostgreSQL grants one 30-second lease at a time. The runner renews it every 10 seconds while it owns the attempt. An expired or superseded attempt cannot commit a result.
- Poll and reconcile every 2 seconds. A transient failure or expired lease can retry once after 2 seconds, within the original deadline. A permanent failure, elapsed deadline, or exhausted attempt budget records an immutable terminal failure and blocks only hard-success dependent jobs. Independent results are retained. The evaluation profile does not automatically requeue terminal jobs.
- Use the pinned input version, day, and logical job identity for idempotency. Persist each attempt and the immutable result reference. The separate model-call timeout and retries continue to follow ADR-0022.

This policy applies to both durable runners. Workload deadline allocation and production dead-letter operations remain open.

### Durable Agent Job storage and dependency contract (IB-36, approved 2026-12-04)

Keep the existing deterministic replay stage tables and Worker behavior; extend the shared lifecycle contract, not the fixed replay-stage primary key. Agent Jobs have independent logical identities and may exist outside a replay run (interactive/document workloads). Use Agent-specific relational state in the same PostgreSQL database, owned by Backend and accessed through restricted job-scoped operations. These are logical table names; physical naming, migrations, indexes and grants must be realized and tested with the existing persistence conventions. Do not introduce a broker, independent scheduler service or second lifecycle policy.

| Logical table | Responsibility and identity |
|---|---|
| `agent_jobs` | JobId primary key; JobType, nullable RunId, unique LogicalKey, immutable trusted input/scope/version references, status, DeadlineAt, AvailableAt, LeaseUntil, AttemptNumber, ResultRef, FailureCode, TraceId, CreatedAt and terminal timestamp |
| `agent_job_dependencies` | (JobId, PrerequisiteJobId) unique edge, dependency kind; referential integrity, no self-edge or cycle |
| `agent_job_attempts` | (JobId, AttemptNumber) unique, start/end, outcome, lease/fencing identity and trace |
| `agent_checkpoints` | Durable versioned graph resume state tied to job, attempt, graph/schema versions, trusted context and completed step references |
| `agent_candidates` | Immutable CandidateRef, producing job/attempt, candidate kind (generation, review, correction), revision and predecessor reference, input provenance, payload/hash, timestamp and trace |

Persist trusted job scope (actor, resource, purpose, scope fingerprint, pinned snapshot, policy/organization/configuration/contract/prompt versions and authorized evidence references) with the committed job. Do not duplicate source data or validated AnalysisBlock content. Reuse existing ownership of conversation state, Validation Receipt, ModelCallReceipt and evidence read receipts. A job-scoped input context may grow by immutable supplementary-evidence references; retain the exact reconstructable input mapping for every model call as required by [IB-30/IB-33](0031-scoped-insight-brief-and-report-generation.md). Bind generated SQL read receipts to the actual job, attempt and request, not an invented interactive question; extend the existing receipt contract compatibly with ADR-0023.

The logical idempotency key includes workload identity, the pinned input/version context and required scope. For report analysis use the persisted occurrence (ResultId, EpisodeId) and compatible authorized context; for Writer use the canonical manager-report identity and frozen input plan. Reuse an existing job only if its trusted identity matches. Distinct scopes, input revisions and deliberate reanalysis receive distinct identities. Exact advanced reuse/invalidation is IB-32; conservative compatible matching and full reauthorization are mandatory. Interactive/document identity remains workload-specific.

#### Dependency and terminal semantics

| Kind | Eligible prerequisite state |
|---|---|
| `RequiresSuccess` | succeeded with a committed valid result |
| `RequiresCompletion` | succeeded, failed or blocked (terminal); never a ready or leased prerequisite |

All dependencies must be satisfied before claim. Failed or blocked hard prerequisites block the dependent; completion dependencies do not propagate failure and grant no access to failed or rejected content. Existing deterministic replay dependencies remain RequiresSuccess. Backend establishes cross-workload prerequisites and commits the complete applicable Agent Job plan/edges before exposing claimable dependent work; a replay-stage prerequisite may be represented by its committed authoritative stage receipt rather than an artificial Agent Job. Seal each manager's analysis dependency set before its Writer is eligible. Reject cycles and incomplete plan references.

Preserve the five shared states: ready, leased, succeeded, failed, blocked. Ready means claimable only after dependency, availability and deadline checks. Review, tool use, validation and correction are internal graph phases, not extra job states or independently queued jobs. A persisted candidate alone is not success: the accepted result and successful receipt must be durable and bound to the exact candidate. For analysis this is the accepted AnalysisBlock; for writing this is accepted Writer content for final Backend assembly. A valid insufficient-evidence AnalysisBlock can be a succeeded analysis result with explicit limitation, not a fabricated cause. Failed/blocked jobs retain immutable failure receipts; publication and day coverage are distinct under ADR-0009.

Claim atomically with the existing concurrency-safe PostgreSQL locking semantics (row locking/skip locked or equivalent). For attempt-owned writes and transitions, verify the current job and attempt, unexpired lease, and remaining time at the commit boundary. This applies to checkpoints, candidates, Backend validation acceptance, results, and terminal transitions requested by the attempt. A stale attempt cannot install an accepted result, change a newer attempt's state, or release dependencies. Persist accepted result/receipt and terminal success consistently and idempotently; if interrupted, recover by the committed result identity rather than creating duplicate validated revisions. Backend, not Runtime, authorizes the result. Grant only the operations and rows needed by the claimed job; no broad grants on replay or business tables. Revalidate authorization on claim/resume, tool reads and final delivery.

Backend reconciliation records terminal failure when a job reaches its deadline or when an expired lease has no permitted retry under the lifecycle rules above. Check the current persisted job status, attempt, lease, and deadline in the same transaction that records the failure. Preserve terminal results. This transition can close a job without a valid lease or a current attempt. The `failed` state satisfies `RequiresCompletion`. Apply the [report fallback policy](0009-publish-manager-reports-independently.md#partial-failure-and-replay-continuation-ib-39) within the original processing-day deadline.

#### Recovery and shared implementation

Resume only compatible committed checkpoints in the same authorized job context. Checkpoint after committed evidence results, generation/correction candidates, deterministic validation responses and semantic review results. Reconcile checkpoint references against authoritative candidate/read/validation records; reuse persisted outcomes instead of repeating completed calls. Keep correction and supplementary-request counters and model-call budget reservations durable across retry; a new lease does not reset them. A provider response lost before persistence may require another bounded call; do not promise exactly-once external model execution. Count reservations/actual usage through Model Gateway, including recovery; do not double-charge a settled receipt or assume an uncertain call was free.

Reuse the lifecycle policy above and common conformance fixtures across C# Worker and Python Agent Runtime; do not create divergent lease/retry rules or pretend the C# class can be imported unchanged into Python. Existing `DurableJobPolicy`, `ReplayJobStore`, `ReplayWorker`, `ReplayRunStore` and `DurableReplay` migration are implementation anchors. The current replay tables key jobs by (run_id, stage), use a fixed stage sequence and hard-success dependencies; the new Agent-specific storage must not disrupt them. Validate concurrent claim, lease renewal/expiry, fencing, restart, duplicate/lost wake-up, terminal immutability, dependency kinds/cycle prevention, scoped privileges, durable counters and receipt recovery. Report graph wiring is owned by [ADR-0031, IB-36](0031-scoped-insight-brief-and-report-generation.md#report-job-graph-ib-36); partial report outcomes and day closure are owned by [ADR-0009, IB-39](0009-publish-manager-reports-independently.md#partial-failure-and-replay-continuation-ib-39).

## Related requirements

- A job must be durable before the Backend API returns its identifier.
- Wake-up delivery must not define job durability.
- The Agent Runtime must reload and revalidate trusted scope for each claim.
- Business evidence must pass through Backend API controls.

## Related model elements

- Backend API: Agent Runtime Gateway
- Backend API: Evidence Service
- Backend API: Query Gateway
- Backend API: Authorization Service
- Agent Runtime: Agent Job Runner
- Agent Runtime: Bounded Agent Orchestrator
- PostgreSQL

## Legacy role disposition

The legacy `agent_query_reader` role is retired. The current code and deployment have no dependency on it. It was absent from both checked local PostgreSQL clusters on 2026-11-30, so those installations require no role migration or removal.
