# 19. Use PostgreSQL durable Agent Jobs and limited runtime access

Date: 2026-11-19

## Status

Accepted

## Context

Agent work can continue after the Backend API request ends. A process failure or a lost wake-up must not lose accepted work. The Agent Runtime also needs checkpoint and candidate state, but it must not receive unrestricted access to business data.

## Decision

PostgreSQL is the source of truth for durable Agent Jobs, leases, attempts, dependencies, checkpoints, conversation state, candidates, failures, and job-scoped evidence references. The evaluation envelope is fixed: at most 5 minutes per processing day, 4 CPU / 16 GB / no GPU, outbound network to the LLM API only, and identical numbers and discovered signals across two runs (ADR-0026). The Agent Runtime follows the DDD model in `docs/16-domain-model.md` (ADR-0024).

The Backend API creates the Agent Job and its trusted actor, scope, policy, context, and evidence references in one committed transaction. The Backend API returns the `job_id` only after the commit. It can then send an authenticated wake-up that contains the `job_id`. This wake-up is optional and is only a hint.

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
- The authenticated wake-up is rejected as a queue or source of truth because it can be delayed or lost.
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
- A ready job can be claimed only after its prerequisites succeed. PostgreSQL grants one 30-second lease at a time. The runner renews it every 10 seconds while it owns the attempt. An expired or superseded attempt cannot commit a result.
- Poll and reconcile every 2 seconds. A transient failure or expired lease can retry once after 2 seconds, within the original deadline. A permanent failure, elapsed deadline, or exhausted attempt budget records an immutable terminal failure and blocks dependent jobs. Independent results are retained. The evaluation profile does not automatically requeue terminal jobs.
- Use the pinned input version, day, and logical job identity for idempotency. Persist each attempt and the immutable result reference. The separate model-call timeout and retries continue to follow ADR-0022.

This policy applies to the durable Worker runner and defines the shared semantics for the later Agent Job runner. Agent workload deadline allocation and production dead-letter operations remain open.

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
