---
name: orgpilot-durable-jobs
description: "Implement or review OrgPilot durable job execution across Backend, Worker, PostgreSQL and Agent Runtime. Use for Agent Job storage, dependency planning, claim/lease fencing, reconciliation, checkpoint recovery, scoped runtime permissions, and lifecycle conformance tests. Do not use for general EF Core, model prompts, LangGraph reasoning, Docker, or unrelated CRUD."
---

# OrgPilot durable jobs

This repository-local workflow complements, rather than replaces, the existing architecture, EF Core, ASP.NET Core, LangChain, Pydantic, Docker and test skills. It owns the cross-process job-lifecycle review seam only. Accepted ADRs and repository instructions win; do not copy their constants or introduce new policy in this skill.

## Before editing

Read the root AGENTS.md, coding conventions, stage scope and the relevant sections of:

- [ADR-0019: durable jobs](../../../docs/Analytics/adrs/0019-use-postgresql-durable-agent-jobs-and-limited-runtime-access.md)
- [ADR-0031: report job graph](../../../docs/Analytics/adrs/0031-scoped-insight-brief-and-report-generation.md#report-job-graph-ib-36)
- [ADR-0009: partial failure and replay continuation](../../../docs/Analytics/adrs/0009-publish-manager-reports-independently.md#partial-failure-and-replay-continuation-ib-39)
- [Domain model](../../../docs/Analytics/docs/16-domain-model.md) and [implementation contract](../../../docs/Analytics/docs/15-implementation-contract.md).

Inspect the current migration owner, schema grants, runtime role, shared DurableJobPolicy and actual claim/renew/finish/reconcile code. Follow the dependency graph from commit through claim and terminal result. Identify which party owns each state mutation. Read the relevant existing specialized skills in full; use EF Core for migration mechanics, LangChain for graph APIs, Pydantic for external payload validation, and Docker skills for packaging only when those concerns are touched.

## Implementation workflow

1. Choose one small, independently verifiable increment. Preserve existing replay tables and behavior; extend the accepted Agent-specific state through its owning module. No parallel scheduler, broker, generic repository framework, or additional deployment boundary.
2. Trace the transaction and trust boundary for each operation. Inspect PostgreSQL predicates, constraints, unique keys, dependency eligibility, indexes and grants. Use parameterized operations; distinguish worker identity and current attempt from user-provided identifiers.
3. For each attempt-owned mutation, check that the lease and deadline are valid at the write boundary. Treat recovery/reconciliation as an explicit privileged transition, not an expired runner's write. Keep accepted results immutable and link candidates/checkpoints to their originating attempts. Do not grant the runtime arbitrary reads or the ability to accept its own candidate. Do not expose a claimable plan before its dependencies are sealed.
4. Keep operational clock/lease logic separate from pinned business time. Reuse the shared lifecycle limits and conformance fixtures; keep model retries, job attempts and correction counts distinct. Preserve counters and committed references when recovering a job.
5. Check interruption windows: commit before wake-up, concurrent claims, lost response after a committed write, expired owner versus new attempt, and restart after a persisted candidate. A checkpoint is a resume pointer, never a business-data authority. Do not claim exactly-once provider execution.
6. Verify through the repository's existing acceptance harness and PostgreSQL on an isolated database. Include both dependency kinds, stale fencing, terminal immutability, scope/role denial, retry exhaustion, migration reconciliation, and actual resume behavior as applicable to the increment. Do not use mocks to assert database locking or privileges.
7. Record the design boundaries, behavior evidence and skill-conformance checks in the change review or verification record. Distinguish implemented, statically reviewed, executed and pending checks. Keep incomplete increments open if a build, migration, security or runtime check cannot run.

## Done for an increment

Only call an increment complete after the relevant behavior, architecture and skill gates in coding conventions pass. For storage-only increments, keep runtime grants closed until scoped operations and negative tests exist. Do not infer stage completion from migration creation, compiling code, or a successful happy-path claim alone.
