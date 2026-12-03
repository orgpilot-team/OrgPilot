# 9. Publish valid manager reports independently

Date: 2026-11-14

## Status

Accepted

## Context

One manager report can fail model use, validation, or artifact publication. That failure must not remove valid work for other managers.

## Decision

Each manager report is an independent publication unit. The system preserves and publishes valid reports when another manager report fails. If a required report fails, the final day status is `incomplete`. This status does not remove valid reports for that day.

A language-model API failure does not stop deterministic calculation or valid canonical JSON production.

### Report fallback amendment (approved 2026-12-03; partial failure clarified by IB-39 below)

Report Evidence Builder persists one manager-scoped canonical report and evidence package independently of the model. Preserve all authorized numbers and query lineage, selected signals and their owner/status/escalation, available evidence, data issues, open items and recorded decision follow-ups. No deterministic rule-based cause-analysis engine is added in Stage 6 ([Issue #39](https://github.com/orgpilot-team/OrgPilot/issues/39)). Each reported probable cause requires at least two independent authorized supporting evidence references.

### Partial failure and replay continuation (IB-39)

Accepted 2026-12-04. Keep valid independent work at the smallest already accepted unit (AnalysisBlock or manager report); never salvage unvalidated fragments from a rejected candidate. Use the persisted canonical report as the immutable foundation. Backend, not the model or LangGraph, owns final fallback assembly, validation and delivery. The graph and dependency policy are in [ADR-0031, IB-36](0031-scoped-insight-brief-and-report-generation.md#report-job-graph-ib-36).

| Outcome | Required behavior |
|---|---|
| Analyzer fails for an occurrence/context | Keep other accepted and authorized AnalysisBlocks; retain the canonical item and mark analysis unavailable in safe Persian prose. Use empty causes and omit/null an unsupported new decision card for the unanalyzed item. |
| Insufficient evidence | Accept only content satisfying IB-29/IB-35; no fabricated cause. Preserve valid limitations and any independently supported content from an accepted block; no incomplete card presented as complete. |
| Supplementary evidence unavailable/denied/limited | Continue with existing authorized evidence only if sufficient; otherwise record limitation or failure. No guessing, scope widening or unbounded retries. |
| Candidate/review fails or correction exhausted | Follow IB-35; reject unvalidated output. Independent accepted blocks remain eligible. |
| Some analysis succeeds | Writer receives only the frozen, reauthorized accepted subset and the canonical facts/unavailability context. Preserve all required report items, do not hide an unanalyzed signal or weaken the graded cause/card requirements. |
| Writer fails, is skipped or review is unavailable | Discard unaccepted Writer prose; deterministically render Persian text from canonical facts and already accepted, reauthorized analysis, copying only valid causes/options and preserving uncertainty and numeric references under IB-31. No fresh analysis, model-generated substitute causes/cards or unreviewed content. |
| All analysis unavailable or no compatible block | Canonical-only deterministic Persian report; causes empty for unanalyzed items, unsupported new decision_card omitted or null; preserve existing authorized decisions/follow-ups. |
| Model budget/cutoff exhausted | Stop new model work, settle affected jobs under ADR-0019, use accepted blocks and deterministic rendering within reserved time. If required work cannot complete by the original deadline, record incomplete coverage. |
| Security violation | Hard reject and quarantine affected output/context under IB-35; reauthorize all surviving content and never use tainted evidence or leak failure details. Use only independently safe canonical facts/accepted blocks; reject report if safety cannot be established. |
| Final validation, publication or export fails | Attempt only allowed bounded recovery; retain explicit missing/failed coverage, preserve immutable successful results for other managers. Do not overwrite or report success for missing required artifacts. |

The Submission Exporter writes the validated report to the formal submission path. A transient file write failure can be retried within the original processing-day deadline and the approved recovery limits. Retry the export of the same validated version. Preserve the report and record missing export coverage if the file still cannot be written.

All enriched, partially enriched and fallback reports must pass the same official read-only brief schema, authorization, evidence, exact numeric-lineage and final output checks before publication/export. Deterministic rendering must preserve the approved meaning and approved number mapping; distinguish unavailable analysis from an actual zero or absence of business problems. Preserve item selection/order/status/owner, chart isolation, existing decisions and follow-ups. For unchanged ongoing items preserve required JSON without a new warning. A valid published/exported fallback satisfies report coverage, not the graded cause-discovery requirement. Record model degradation internally, not as new formal Submission fields or signal statuses.

#### Day outcome and replay

Keep three distinct internal outcome dimensions:
- Computational status: validity of committed deterministic intake/snapshot/KPI/workflow/signal history and other required state used by dependent work.
- Report/evaluation coverage: whether every required manager report and applicable QA/export artifact has a successful validation/publication/export receipt.
- Model degradation: unavailable, rejected or incomplete analytical/narrative work, even if a valid report was delivered.

The day is successful only when required deterministic work and required artifact coverage are complete. A valid fallback is not by itself a failed day. Keep the existing externally meaningful `incomplete` day state when required work or artifacts are missing; internal detail distinguishes the cause. Never convert a real artifact failure into success merely to advance the replay.

Continue the ordered replay after a purely publication/export failure only if the previous day's required deterministic predecessor results and all state required for the next day's scripted inputs/decision follow-ups are valid, committed and available. Preserve incomplete artifact coverage and return a nonzero overall evaluation result at the end if required outputs remain missing. Stop dependent computation when required predecessor state is missing, invalid or cannot be proven safe; do not skip a failed deterministic day or fabricate history. If a failure affects a scripted input/decision dependency, apply its hard prerequisite rather than treating it as purely publication-related.

Implementation must change the current `ReplayCommand` early return on every incomplete day, `ReplayRunStore.ReadHistoryAsync` filtering only globally succeeded runs, and run-closure calculation to distinguish these cases. Include committed plan completion, deterministic receipts, accepted Agent Job outcomes and required publication/export coverage in reconciliation; do not close a run merely because its initial fixed stages are terminal or all model jobs failed. Model failure with a valid fallback must not become an incomplete day solely through the job status. Keep the fixed Worker hard-dependency semantics and preserve all previous successful artifacts. This is an approved behavior change, not existing implementation.

Test mixed analysis success in one report, Writer failure with accepted blocks, canonical-only fallback, review rejection, time/budget exhaustion, security isolation, one manager's publication failure, export failure, missing deterministic predecessor, continued later days after artifact-only failure, and final overall nonzero status for incomplete required coverage. Verify immutable publication, idempotent recovery and both independent replay comparisons under ADR-0026. Do not claim Stage 6 passes until measured under the existing evaluation limits.

## Consequences

Run status and report status are separate. The system needs manager-level job state, validation state, publication receipts, and daily coverage records. Publication must be atomic for the artifacts of one manager.

Model-call controls remain owned by ADR-0022; shared durable job lifecycle and recovery remain owned by ADR-0019. Production dead-letter operations and measured workload allocation remain open.

## Related requirements

- A failure for one manager must not remove valid output for another manager.
- A model failure must not stop deterministic calculation or valid canonical JSON output.
