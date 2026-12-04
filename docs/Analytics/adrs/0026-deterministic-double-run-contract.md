# 26. Deterministic double-run contract

Date: 2026-11-19

## Status

Accepted

## Context

The TA states that every container is executed twice and that a difference in numbers or discovered signals between the two runs reduces the score. The LLM is non-deterministic in general, and ambient time, unordered collections, or random sampling can silently change results. Numbers come from SQL (ADR-0002), but signal status and grouping are also graded for cross-run equality.

## Decision

Determinism is an acceptance gate, not a tuning goal:

- Product time comes from the injected simulation clock only; the host clock is never used as business time.
- All inputs are pinned by hash and version (source drops, KPI dictionary, organization, policy, configuration, event calendar).
- Iteration order that affects output is explicitly sorted by stable keys. No random sampling in detection, ranking, or grouping.
- LLM output never supplies an authoritative number, signal status, or owner. It supplies structured analytical and narrative candidates, with `temperature = 0` to reduce variation, not to guarantee equality.
- Retry and timeout are bounded; model failure or budget exhaustion follows the validated deterministic report fallback in [ADR-0009](0009-publish-manager-reports-independently.md).
- **Amendment approved 2026-12-03: semantic and computational determinism.** The Acceptance Test Harness executes the full replay twice from independent fresh state with identical pinned inputs. Compare required manager-day coverage and canonical business fields exactly: KPI values (including nulls), deterministic query lineage, data issues, signal identities, recipients, status, owner, ranking, evidence references, and deterministic decision-effect results. The separate reference-SQL parity tolerance is unchanged.
- Do not require byte-for-byte equality of complete exported JSON or identical Persian wording. Where both runs produce valid model analysis, compare the meaning of supported causal claims and preserve their evidence, scope, and numerical consistency. Wording and presentation of validated proposals may vary. Validate each export independently against its official schema and semantic rules. Model-unavailable fallback may omit model-only causes and proposals; record the degradation separately and continue comparing deterministic content. This does not waive the graded cause-detection criterion.
- The exact semantic comparison implementation and QA failure mapping remain open. The existing repeatable ad-hoc SQL contract (ADR-0023) is unchanged pending separate review.

## Consequences

- Implementations must avoid ambient state and unstable ordering; code review checks these explicitly.
- Cost and latency remain bounded because retries cannot loop indefinitely.
- Two-run computational equality and semantic consistency must be verified before Demo Day under the amended contract; full JSON byte equality is no longer the gate.

## Related

- ADR-0006 (deterministic signal lifecycle), ADR-0011 (replay evidence), ADR-0016 (parity), ADR-0022 (model configuration), `docs/15-implementation-contract.md` §2
