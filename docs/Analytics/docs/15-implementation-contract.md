# 15. Evaluation implementation contract

This is the authoritative evaluation contract. It records accepted instructor clarifications and the [Project Lead-confirmed requirements](../adrs/0025-implementation-contract-authority.md#decision). Where an older brief statement disagrees with this document, **this document wins**. It closes `ISSUE-V3-02`, `DOC-GAP-V3-04`, and `ISSUE-V3-09` for the Evaluation profile. `ISSUE-V3-01` remains open only for the access projection matrix entries required by `04-security-and-trust.md`.

Status: **Accepted for implementation**. Every rule below is testable by the Acceptance Test Harness.

## 1. KPI numbers and SQL parity

- The reference number of every evaluation KPI is produced by executing the metric-dictionary SQL on **SQLite**. A different engine is allowed only if results are identical.
- SQLite `median()` is equivalent to PostgreSQL `percentile_cont(0.5)`, **not** `percentile_disc`.
- `julianday(b) - julianday(a)` is in **days**; PostgreSQL `EXTRACT(EPOCH FROM b - a)` returns seconds and must be converted explicitly to the KPI unit (hours or days).
- Percentages use `100.0 *` to avoid integer division.
- Rounding, date types, and timezone (`Asia/Tehran`) can move a record to another day. Per-KPI rounding follows the KPI dictionary.
- Compare output with the reference SQL on the dev dataset. **±1% is the accepted KPI-parity/evaluation tolerance.** The brief's "zero tolerance" applies only to matching a number in the report text to a `value`/`query_id` pair in JSON, not to KPI computation.
- A Parity Receipt is required before a translated KPI is accepted.

## 2. Reference machine, network, and determinism

| Item | Required value |
|---|---|
| CPU | 4 cores |
| RAM | 16 GB |
| GPU | None |
| Network | **Only the LLM API**; all other internet egress is closed |
| Data mount | `/data` read-only |
| Time budget | **At most 5 minutes per processing day** |
| Dependencies | All installed at image build time; no install at run time |
| Local LLM | Not permitted (no GPU, would exceed the time budget) |
| Model calls | Retry with bounded backoff and a finite timeout; on failure emit the report with correct numbers and no LLM narrative |
| Temperature | `0` for stable text |
| Repeated runs | The container is executed **twice**; numbers and discovered signals must be identical across runs |

Determinism rules: no host clock in product time, no unordered iteration affecting output, no random sampling, pinned input hashes and configuration, stable sort keys, and LLM text never used as a source of numbers or signal status. Apply semantic and computational determinism as amended in [ADR-0026](../adrs/0026-deterministic-double-run-contract.md); exact equality of complete JSON is not required.

## 3. LLM provider, cost, and secrets

- Provider is free as long as it is reachable through an API. The model and version are declared in ADR-0022.
- **The LLM cost ceiling is USD 5 per evaluation day.** The Project Lead confirmed this limit.
- For each call, divide logged input tokens by the number of tokens in the provider's input pricing unit and multiply by the input rate. Calculate output cost in the same way with the output pricing unit and rate. Add the two amounts. Use the provider's official rates for the model on the evaluation day. For example, with rates per million tokens, divide each token count by 1,000,000 before multiplying by its rate. Log provider, model, both token counts, latency, status, and trace context. Sum the call costs for each evaluation day and reconcile with the provider dashboard.
- No API key in the project or repository. Only `.env.example` with `LLM_API_KEY`, `LLM_BASE_URL`, `LLM_MODEL`. The key is injected as an environment variable, delivered to the instructor over a private channel, and revoked after Demo Day.
- The initial Model Gateway uses the pinned replay run as the daily budget account. Every transport attempt reserves its configured upper-bound cost before dispatch, including retries, corrections and review; unknown usage retains the reservation. Completed step receipts are recovered instead of repeated. The transport completion is retained as untrusted recovery content, not a validated candidate or telemetry log. The project lead approved a configurable daily cap for both replay and product work on 2026-12-08. The product account aggregates all non-replay question and document reservations by UTC day; replay keeps its isolated business-day account. Both use `ModelBudget:DailyUsd` (default USD 5, configurable from 0 to 5 under the existing evaluation ceiling), applied by the trusted migration process. The runtime cannot change that policy. Configure `LLM_INPUT_TOKEN_LIMIT`, `LLM_OUTPUT_TOKEN_LIMIT`, `LLM_INPUT_USD_PER_MILLION` and `LLM_OUTPUT_USD_PER_MILLION` from the official provider/model billing and token contract before enabling calls. Limits must include provider framing and reasoning tokens; the byte admission guard is not a tokenizer. Unknown or invalid settings fail closed for model work, not deterministic processing. A provider exceeding its declared bounds records a breach and blocks further calls for that day; actual provider limits/rates and dashboard reconciliation remain required to certify the cost ceiling. These are provisional allocation settings under IB-37, not new model identity decisions.
- Langfuse/OTLP export is disabled in the graded Evaluation profile because outbound network is closed. Telemetry is optional and fail-open.

## 4. Docker entrypoint and paths

- `/data`: hidden data with the same structure as `arka_dataset`, read-only.
- `/submission`: writable; contains `briefs/day_XXX/<manager_id>.json` and `qa/<question_id>.json`.
- Use the existing single Docker build and run. Process `day_000` as the initial CRM load, `day_001` through `day_060` as history and baseline, and `day_061` through `day_090` as evaluation days. Official morning reports cover `day_062` through `day_091`. Apply each manager input on its own day. Run without manual or interactive steps.
- Keep the existing input and output contracts. Organization changes arrive through manager inputs. Reference KPI definitions and SQL use the existing dataset files.
- Development fixture evidence only. M11 becomes active on day 75 and receives the first official report on morning 76. Derive recipients from the applicable organization revision.
- Read paths from `DATA_DIR` and `OUTPUT_DIR` environment variables; never hardcode them.
- Exit code must be zero on success. The internal database, logs, and dashboard remain inside the container; nothing is written outside `OUTPUT_DIR`.

## 5. Data issues

`data_issues` entries carry `type` and `source` with these exact literal values:

| Situation | Required behavior |
|---|---|
| File missing on first morning | One `data_issues` entry with `type: "missing"`; dependent KPIs are `null`, never `0` |
| File still missing | Repeat `missing` every morning until arrival; never in `items`; no penalty for repetition |
| File arrives | On the next morning, exactly one entry with `type: "late_arrival"`; recompute that day's KPIs; if recomputation creates a signal, include it in that same morning's report |
| Duplicate export row | Deduplicate first; same morning `data_issues` with `source: "orders"`, `type: "duplicate"`; the apparent order-count/revenue jump must not become an `item` |

Canonical deduplication keys: `order_id`, `ticket_id`, `lead_id`, `task_id`. Event tables use the composite key `(entity_id, event_type, event_time)`. Duplicate rows are byte-identical.

A data issue is not a business signal. The only exception is a genuine KPI signal created by recomputation after a late arrival, which is published that same morning.

## 6. Lead lifecycle and KPI populations

- A lead with no progress after first contact is **abandoned**, not a bottleneck. CRM records no "rejection" event.
- `K_WF3_SLA_7D` and `K_ENT_WINRATE_30D` count only **closed** leads (won or lost).
- `K_ENT_PIPELINE` counts only opportunities for which a proposal was sent.
- Adopted rule: no progress after **14 days** = abandoned.
- The absence of a rejection event is reported once as a data-quality note, not as a daily signal.

## 7. Signal lifecycle and direction

- Signal types: target deviation, abnormal trend, sudden change, workflow slowdown, backlog, monthly-target risk.
- Importance criteria: deviation size, customer impact, financial impact, cross-unit effect, statistical confidence, manager-declared priority.
- Every signal has one owner, assigned to the lowest level able to resolve it. At most five items per manager report.
- `dow_baseline`: only deviation in the **unfavorable** direction is a signal. The KPI dictionary `direction` column defines favorable direction: `1` = more is better, `-1` = less is better. `K_SUP_TICKETS` has `direction = -1`: a decrease is not a signal; an increase beyond N% is. A large favorable deviation is not an alert and may be shown outside `items`.
- Rule R5, exact text: «انحراف بیش از N٪ در جهت نامطلوب (طبق direction) سیگنال است.»
- A KPI that crosses `crit` on its first day is `new` for the owner and `escalated` for the higher manager the same morning. If it passes `warn` first and then `crit`: day one is `new`, then `ongoing` with escalation history; on the day it becomes `crit`, or when time above `warn` exceeds `escalate_after_days`, it is `escalated`.
- A workflow KPI or organization-level KPI crossing `warn` is also `escalated` for the Senior Manager. Co-cause signals are aggregated into one Senior Manager item.
- A signal without meaningful change must not reappear as `new`; repetition is penalized. Escalation is allowed only with explicit history and reason.
- Escalation defaults live in the KPI dictionary and are editable: team supervisor 2 days, unit manager 3 days.

## 8. Workflow stage ownership

`workflow_definitions.csv` `owner` is the whole-workflow owner (Senior Manager). A stage's owner is the owner of the KPI measuring that stage.

| Workflow | Stage | Owner |
|---|---|---|
| WF1 order-to-delivery | registration → payment | U_SAL (M02) |
| WF1 | payment → picking | T_WH (M07) |
| WF1 | picking → handover to shipping | T_SHP (M08) |
| WF1 | shipping → customer delivery | T_SHP (M08) |
| WF1 | follow-up and complaint | T_RSP (M09) |
| WF2 complaint-to-resolution | registration → first response | T_CMP (M10) |
| WF2 | first response → warehouse inspection | T_WH (M07) |
| WF2 | inspection → resolution | T_CMP (M10) |
| WF3 lead-to-contract | lead generation | T_DIG (M06) |
| WF3 | first contact, qualification, proposal, close | T_ENT (M05) |

A stage bottleneck goes first to the stage owner. If the whole-workflow KPI (`K_WF*`) crosses `warn`, it escalates to the Senior Manager.

## 9. Scoped monthly target (Q03)

- The monthly revenue target belongs to `U_SAL`; the corrected `config/monthly_targets.csv` contains `scope = U_SAL` rows with the same value as the organization target. Replace the file with the corrected version. Hidden evaluation data has the same structure.
- The sales manager has access to this target. Q03 answer = net monthly revenue up to yesterday plus proportional target attainment percentage.
- `refused_out_of_scope` means the data exists but is outside the manager's scope. `data_unavailable` means the data is not in the system, is not ingested, or has not arrived (salaries, USD price, tickets for a missing-day file). The Persian answer states explicitly that the data does not exist in the system sources; no guessing and no external source.

## 10. Decision effect and success metrics

- Measure effect with the decision's own success metric, but account for concurrent factors. A simple before/after comparison is insufficient when a campaign coincided. Use either workload normalization (e.g. orders per picking staff) or comparison with a similar case without the decision.
- Every effect result states: whether the success metric was met; the effect estimate with method and assumptions; confidence level and confounding factors. If data cannot separate the effect, say «اثر قابل جدا کردن نیست» — not "no effect".
- The system proposes a success metric on the decision card; the manager confirms it at decision time. "10% improvement" is only a fallback default when no better metric exists.
- Success metric components: target KPI and target value (preferably return below the `warn` threshold or reach the dictionary `target`, not an arbitrary percentage); measurement window (3–5 days); guardrail KPI with its limit.
- Track both target and guardrail on following days. `decision_followups` reports effect direction as `improved`, `worsened`, `no_change`, or `too_early`. A guardrail breach is itself a business signal.

## 11. Output contract

The read-only `docs/arka_dataset/output_contract/brief_schema.json` file is the field-level source of truth. Do not redefine or extend that schema in architecture documents. Each manager-day JSON requires `report_day`, `manager_id`, `items`, `numbers`, `data_issues`, and `text_fa`. Optional fields, including `open_items`, `decision_followups`, and `mentioned_staff_ids`, are used only as the schema permits. Item statuses are exactly `new`, `escalated`, and `ongoing`. Reports and UI are Persian and RTL. Internal chart specifications and narrative-generation state are not new submission fields. Each reported probable cause requires at least two independent authorized evidence references. Apply [ADR-0009, IB-39](../adrs/0009-publish-manager-reports-independently.md#partial-failure-and-replay-continuation-ib-39) for partial failure and deterministic fallback using the same official schema, preserving canonical facts and already accepted authorized analysis. Validate before publication/export; incomplete required artifact coverage is not waived.

## 12. Design quality bar

Backend API, Background Worker, and Agent Runtime follow the scoping rule in `16-domain-model.md`, section **Scoping rule (read first)**. Full tactical DDD applies only to an atomic, acceptance-tested invariant that is mutated from more than one place. Other concepts remain entities, value objects, commands, derived read models, append-only records, or functions inside an owning component. This contract does not require a new component, service, broker, or deployment boundary. Performance budget, determinism, row-level security, and fail-open behavior are acceptance gates, not tuning items.
