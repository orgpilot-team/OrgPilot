# 9. Publish valid manager reports independently

Date: 2026-11-14

## Status

Accepted

## Context

One manager report can fail model use, validation, or artifact publication. That failure must not remove valid work for other managers.

## Decision

Each manager report is an independent publication unit. The system preserves and publishes valid reports when another manager report fails. If a required report fails, the final day status is `incomplete`. This status does not remove valid reports for that day.

A language-model API failure does not stop deterministic calculation or valid canonical JSON production.

### Report fallback amendment (approved 2026-12-03)

Report Evidence Builder persists one manager-scoped canonical report and evidence package independently of the model. On model failure after bounded retries or budget exhaustion, use that pinned deterministic report, not a new analysis. Preserve all authorized numbers and query lineage, selected signals and their owner/status/escalation, available evidence, data issues, open items and recorded decision follow-ups. Do not generate new probable causes or decision cards: use `causes: []` for unanalyzed items and omit the optional `decision_card` or set it to `null` when no valid new card exists. Preserve existing authorized decisions and follow-ups. Produce required `text_fa` from deterministic Persian templates, explicitly indicating that analysis is unavailable; do not invent numbers or causal claims. Keep the model failure state internal, not a new submission field.

Both enriched and fallback reports must pass Output Validator against the same read-only official brief schema, scope, evidence and number-lineage rules before Publisher or Submission Exporter may consume them. A valid published fallback satisfies manager report coverage; record model degradation separately. If neither report is valid or publication/export fails, retain the explicit incomplete state and preserve other managers' successful work. Cause-detection quality remains subject to the brief's acceptance criteria.

Each reported probable cause requires at least two independent authorized evidence references. A deterministic rule-based cause-analysis engine is excluded from Stage 6 and tracked separately in [Issue #39](https://github.com/orgpilot-team/OrgPilot/issues/39).

## Consequences

Run status and report status are separate. The system needs manager-level job state, validation state, publication receipts, and daily coverage records. Publication must be atomic for the artifacts of one manager.

ADR-0022 fixes the model-call timeout at 30 seconds, permits at most two retries with bounded backoff, and requires valid deterministic JSON without LLM narrative after model failure. Agent Job deadline, dead-letter policy, and reconciliation cadence remain separate implementation decisions.

## Related requirements

- A failure for one manager must not remove valid output for another manager.
- A model failure must not stop deterministic calculation or valid canonical JSON output.
