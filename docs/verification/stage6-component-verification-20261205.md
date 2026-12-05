# Stage 6 component verification — 2026-12-05

The checks below ran against the code tree of commit [`1f232e1`](https://github.com/orgpilot-team/OrgPilot/commit/1f232e14af4aead8a111e641e992b8a1d5c10af6) on [PR #45](https://github.com/orgpilot-team/OrgPilot/pull/45). The [Stage 6 exit gate](../BACKEND_DEVELOPMENT_STAGES.md#6-bounded-agent-runtime-decisions-publication-and-submission) remains open.

| Substage | Verified increment | Remaining integration |
| --- | --- | --- |
| 6.3 | Bounded Analyzer graph tests passed. Structural and semantic rejection receipts were verified with isolated PostgreSQL-engine fixtures and the product integration job at [`cacc7e2`](https://github.com/orgpilot-team/OrgPilot/actions/runs/47533240992/job/145714895386). | Writer input and acceptance, deterministic report fallback, and authorized planning and dispatch. |
| 6.4 | Four checks verified exact value and query lineage, distinct refusal and unavailable states, and rejection of invalid answer evidence. | Durable conversation and question routing, full reference QA coverage, and accepted treatment of execution failures. |
| 6.5 | Six checks verified deterministic parsing of archived Markdown and CSV, strict UTF-8, configured bounds, and failure without fragments. | Authorized upload admission, persisted parse receipts, and durable analysis and revision jobs under the approved upload policy. |
| 6.6 | Six checks verified exact card revision and scope, complete confirmation criteria, immutable review receipts, and distinct edit and reject transitions. | Persisted review commands and revisions, authorized confirmer and evidence-of-execution policy under [ADR-0010](../Analytics/adrs/0010-require-human-decision-control.md), manual decision handling, and signal dispositions. |
| 6.7 | Eight checks verified pinned KPI windows, current guardrails, workload normalization, comparable cases, and explicit insufficient and unisolatable outcomes. | Read confirmed decisions and comparison evidence, store versioned effect assessments, and supply report and signal inputs. |
| 6.8 | Formal report tests verified exact decimal, query, scope, date and dimension before export. | Validate rendered narrative and its numeric mappings, complete the final report acceptance receipt, and publish immutable versions. |
| 6.9 | Submission tests verified formal schemas, path containment, atomic writes, exact retry, and receipt recovery. Export receipt migration, replay and role restrictions passed in isolated PostgreSQL-engine fixtures. The combined 6.8 and 6.9 check passed nine assertions. | Connect validated report and QA outcomes to replay and verify coverage, ordering, and day closure. |

## Reproduction

From the repository root, provide the read-only dataset path in `DATA_DIR`. The .NET build passed with zero warnings and errors. The five selected acceptance commands passed 33 checks. The four Python modules ran 18 tests successfully with the pinned runtime requirements installed.

```text
dotnet build src/SchedulerReplay/Acceptance/OrgPilot.Acceptance.csproj -m:1 -p:UseSharedCompilation=false
dotnet src/SchedulerReplay/Acceptance/bin/Debug/net10.0/OrgPilot.Acceptance.dll --check-question-answer
dotnet src/SchedulerReplay/Acceptance/bin/Debug/net10.0/OrgPilot.Acceptance.dll --check-document-parser
dotnet src/SchedulerReplay/Acceptance/bin/Debug/net10.0/OrgPilot.Acceptance.dll --check-decision-review
dotnet src/SchedulerReplay/Acceptance/bin/Debug/net10.0/OrgPilot.Acceptance.dll --check-decision-effects
dotnet src/SchedulerReplay/Acceptance/bin/Debug/net10.0/OrgPilot.Acceptance.dll --check-submission-export
```

Include `src/AgentRuntime` and `src/AgentRuntime/tests` in `PYTHONPATH`.

```text
python -m unittest -q test_report_analysis test_report_contract test_report_generation test_semantic_review
```

The follow-up precision regression passed in the submission check after the code-tree run. A JSON number whose excess precision would round to an approved `decimal` value is rejected before export.

## Decision follow-up and scheduled report increments

The Home worklist and PostgreSQL decision records were added in [the 6.6 commit](https://github.com/orgpilot-team/OrgPilot/commit/c08043f2de985f27f925640ebce31ccba78e2db9). The new local 6.3 checks cover the Writer, report assembly and replay publication handoff. Earlier results above reflect their original tree.

| Substage | Checks executed | Remaining verification or integration |
| --- | --- | --- |
| 6.6 | Twelve decision checks covered exact review, unit and cross-unit authority, worklist visibility, prerequisites, overdue tasks, executed actions and the measurement anchor. The WebApp production build passed. The PostgreSQL-engine fixture exercised migration, rollback, append-only history and rejection of Agent access. | Authenticated browser review using a configured product calendar. Admission of report-generated cards into the worklist, signal dispositions, and consumption of persisted execution by the effect evaluator. |
| 6.3 | Twenty Python checks covered the report graphs, generation, schemas and the runner. Backend acceptance verified exact Writer binding, fallback and nine export checks. All nine migration contexts applied on an isolated PostgreSQL engine. Scoped Writer admission, exact correction and semantic receipt, stale fence denial, terminal output and export receipt coverage passed with isolated fixtures. | Full replay with a configured provider, measured reserve and actual costs. Reauthorization and mapping of supplemental numeric references to the formal report, complete manager report context and optimal selection remain open. |

Scheduled publication is opt-in for evaluation replay. The model path additionally needs the existing provider settings and the Agent Runtime profile. Set the publication reserve from a measured run. The release gate still requires representative replay and live provider evidence.

The 6.7 increment connects product execution receipts to versioned effect assessments and scoped report evidence. The Worker reads completed execution events recorded before the snapshot cutoff. The decision's pinned KPI definitions determine which observations can be used. Ten focused effect checks, twelve review checks, the Writer binding checks, and the WebApp production build passed. The isolated PostgreSQL-engine checks covered all migrations, cutoff isolation for late execution records, denial of direct decision-history reads to the Worker, and persisted assessment status. Evaluation replay uses its own inputs. Selecting approved workload or untreated-case evidence for new product executions remains open, and missing comparison evidence yields an explicit limitation.

The subsequent 6.6 increment opens complete, scoped Analyzer options as pending worklist cards. Admission preserves the accepted validation receipt and pinned criterion definitions, requires the manager to declare the affected scopes, and routes confirmation through the same human review policy. The report evidence builder also pins and scopes the reference decision-history archive by recipient and cutoff. The accepted Analyzer projection exposes only the applicable historical action. The legacy archive remains separate from the actual execution clock and structured effect measurements. Focused decision, daily analytics, effect and Writer checks covered the new projections. The isolated PostgreSQL fixture confirmed that accepted proposal rows are unavailable to a different manager, scope or organization revision.

The subsequent 6.3 increment reauthorizes supplementary observations from accepted analysis blocks through the scoped registered metric read. Both Writer input and formal publication bind the original scope, observation date, value, dimension, query and KPI version. The Writer receives the manager's pinned priorities and the recipient's canonical signal eligibility and opening day. Focused Writer and formal export checks passed. The isolated PostgreSQL fixture verified that accepted supplementary proofs remain inside the scheduled report's job and replay. Docker's engine and live model settings were unavailable in the verification environment. Live-provider replay, final deadline and budget measurements remain required for release.

The [CI run for the checked code tree](https://github.com/orgpilot-team/OrgPilot/actions/runs/47534786934) was still running when the local results were recorded. The existing fresh-install HTTPS Preview Gateway exception remains documented in the PR.

## Exit-gate evidence still required

Run the approved durable report, conversation and document paths end to end once connected. Verify shared LLM budget and deadline behavior with the configured provider, authorization and recovery across the full flow, publication and restatement, and complete replay artifact coverage. The component checks use isolated fixtures and establish neither provider cost nor end-to-end coverage.
