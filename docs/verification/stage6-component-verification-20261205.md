# Stage 6 component verification — 2026-12-05

The checks below ran against the code tree of commit [`1f232e1`](https://github.com/orgpilot-team/OrgPilot/commit/1f232e14af4aead8a111e641e992b8a1d5c10af6) on [PR #45](https://github.com/orgpilot-team/OrgPilot/pull/45). The [Stage 6 exit gate](../BACKEND_DEVELOPMENT_STAGES.md#6-bounded-agent-runtime-decisions-publication-and-submission) was open at this historical checkpoint. See the [final verification](#final-model-independent-technical-verification--2026-12-08) for the current disposition.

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

## Local Compose verification — 2026-12-06

The local Docker Desktop Linux engine built the Backend, Worker, Scheduler, Agent Runtime and acceptance images from `b436932`. Two isolated Compose projects used fresh PostgreSQL volumes, loopback ports and the read-only `docs/arka_dataset` mount. The existing local product project was left untouched.

| Check | Result |
| --- | --- |
| PostgreSQL and durable Agent integration | Migration reconciliation passed 37 checks. The Agent Gateway check passed with real Backend and Runtime database roles, including duplicate admission, lease recovery and checkpoint recovery. The Agent Runtime health check passed. |
| Report and manager-interaction components | The internal HTTP and scoped-evidence fixture passed 144 checks. The Writer check passed. Submission export, decision review, decision effects, question-answer assembly and document parsing passed 9, 15, 10, 4 and 6 checks respectively. |
| Python Agent Runtime | The Docker test image passed all 30 tests, including the simulated model budget and recovery cases. |
| Development KPI parity | A fresh database with no eligible versions stopped at `day_000/kpis`. The exploratory parity run for report day 2 passed 42 of 56 candidates. The documented day-91 baseline run passed all 56 candidates, including the scripted warning revision, in 110.08 seconds and supplied the receipts used for the replay. |
| Scheduled deterministic publication | With the model disabled and a 10-second publication reserve for this smoke test, replay of drops 0–2 exited 0 in 19.17 seconds. It exported all 30 expected reports for mornings 1–3. The export receipts matched the SHA-256 hashes of all 30 files. Replaying the same range preserved the receipt hashes and timestamps. |
| Live model latency and cost | Blocked. The local environment had no provider endpoint, key, or billing and token-limit settings for the model selected in [ADR-0022](../Analytics/adrs/0022-llm-provider-and-configuration.md). The deterministic replay recorded zero model calls. The live-model publication reserve and cost ceiling remain unverified. |
| Signal commands | Blocked on implementation. The checked-out Backend has decision review and task commands. The `CloseSignal` and `ReferSignal` use cases documented in the [domain model](../Analytics/docs/16-domain-model.md) have no executable command handlers or persisted disposition path in this revision. |

| Replay drop | Intake queued to last export | Evidence complete to last export |
| --- | ---: | ---: |
| `day_000` | 1.177 s | 0.624 s |
| `day_001` | 3.098 s | 2.368 s |
| `day_002` | 2.924 s | 2.189 s |

The durations use the persisted intake availability, report-evidence completion and last successful export timestamps. The 19.17-second command duration also includes scheduler startup and polling. The sample covers the first three development drops. The Stage 6 exit gate stays open for the live-provider replay, its measured latency and cost, and the signal commands.

## OpenRouter replay — 2026-12-06

The next development drop (`day_003`) used `deepseek/deepseek-v4.1-flash-1017` through OpenRouter with explicit authorization for the scoped dataset evidence. The smoke test set per-call input and output bounds of 131,072 and 8,192 tokens. The local ledger used conservative reservation rates of USD 0.60 and USD 2.40 per million tokens, the highest listed input and output rates on the model's routes at the time of the test. The OpenRouter key usage delta provides a separate provider-side measurement. [Model route limits and pricing](https://openrouter.ai/api/v1/models/deepseek/deepseek-v4.1-flash-1017/endpoints) · [Key usage endpoint](https://openrouter.ai/docs/api/api-reference/api-keys/get-current-key)

The first live replay completed in 52.04 seconds and exported 10 of 10 expected briefs. The last export followed report-evidence completion by 43.664 seconds. OpenRouter returned 11 successful completions, with 18,881 input tokens, 19,791 output tokens and a key usage increase of USD 0.000576270. The ledger charged USD 0.0588227 at the conservative rates. The Writer accepted zero narratives, and all 10 briefs used deterministic text. The Analyzer ended with `evidence-selection-failed` and the 10 Writer jobs ended with `review-failed` before there were any semantic review calls.

The exact prompt binding failed on Windows checkouts because Python reads the shared prompt with LF line endings and the Backend preserved CRLF in the embedded resource. The Backend now canonicalizes CRLF and CR to LF before binding. The updated `--check-report-writer` passed in the rebuilt Compose image and failed on the LF-normalized prompt check when run offline against the original Backend assembly. The second live replay stopped at the OpenRouter key preflight with zero remaining budget, before sending any model requests. A successful live review and acceptance after the fix still require verification.

## Free model verification — 2026-12-06

The [Stage 6 local verification scope](../BACKEND_DEVELOPMENT_STAGES.md#6-bounded-agent-runtime-decisions-publication-and-submission) permits a free model. The approved DeepSeek evaluation profile and its billed-cost verification are scheduled for Stage 8. OpenRouter had no active route for the free variant of the approved model. Synthetic requests to Gemma and Particle AI returned HTTP 429. A synthetic request to `baidu/ernie-5.5-flash-preview:free` returned a completion and reported USD 0 usage. [Free ERNIE model](https://openrouter.ai/baidu/ernie-5.5-flash-preview:free)

For `day_004`, the local Compose network hosted the preinstalled CPU-only Qwen2.5-Coder-1.5B-Instruct GGUF through llama.cpp. The HTTPS connectivity probe generated a completion. In the actual report path, all 18 transport attempts timed out. The local model server supplied no authoritative token usage and the ledger charged USD 0 at the local rates. The run exported all 10 deterministic briefs. The command took 290.62 seconds and the last brief was exported 280.947 seconds after evidence completed. The exported files contained zero model summaries. [Local model](https://huggingface.co/Qwen/Qwen2.5-Coder-1.5B-Instruct)

For `day_005`, ERNIE completed 7 calls across generation, correction and one semantic review. Six more responses reached the 4,096-token output cap and failed completion validation. Nine attempts returned a provider HTTP error. The validation path accepted zero Writer narratives, and the 10 exported briefs used deterministic text. The command took 260.27 seconds and the last brief was exported 250.078 seconds after evidence completed. The local ledger and OpenRouter key usage delta both reported USD 0. This run reached correction and semantic review after the prompt-binding fix.

The three initial ERNIE candidates sent for correction failed the schema check twice (`DV-01`) and used a number without an approved reference once (`DV-08`). The semantic review of a corrected candidate returned `needs_correction` on preserving authorized claims and meaning (`SV-07`). Its correction attempt had already been used.

Flint 1.1 and LFM3-1.7B both returned valid Persian JSON with the required numeric placeholder in synthetic checks. The initial comparison used synthetic inputs on both routes because their free hosted services can use submitted prompts for training. The official LFM3-1.7B Q4_K_M weights were downloaded for local execution and matched the published SHA-256. [Flint hosted terms](https://recursive.com/legal/model-terms) · [LFM hosted model](https://openrouter.ai/liquid/lfm-3-1.7b:free) · [Local weights](https://huggingface.co/LiquidAI/LFM3-1.7B-GGUF/blob/main/LFM3-1.7B-Q4_K_M.gguf)

For `day_006`, local LFM3 returned one complete generation just under 24 seconds. Nine transport attempts ended without authoritative usage, and no Writer narrative was accepted. The run exported all 10 deterministic briefs. The command took 293.27 seconds and the last brief was exported 282.104 seconds after evidence completed. Model charges were USD 0.

For `day_007`, the free hosted LFM3 route received the scoped report inputs after the user approved this test with knowledge of the provider's data-use policy. All 10 generation responses with reported usage consumed the configured 3,072-token output cap and failed completion validation. Three other attempts returned provider HTTP errors. The run exported all 10 deterministic briefs in 154.34 seconds, with 142.515 seconds from completed evidence to the last export. OpenRouter and the local ledger reported USD 0. No Writer narrative was accepted.

A provider probe replayed one authorized Writer input from `day_007` with the same prompt and a 5,120-token output cap. The provider reported a `length` finish after 27.90 seconds, with all 5,120 output tokens attributed to reasoning and no Writer JSON. Separate attempts requesting a 512-token reasoning cap and low reasoning effort each reported 3,072 reasoning tokens and a `length` finish. All three probes cost USD 0. Increasing the overall cap or requesting those two reasoning settings did not yield report text on this route.

A request to disable reasoning on the same LFM3 route returned HTTP 400. The free Flint route also received the same authorized Writer input. It returned `length` with no Writer JSON and charged USD 0. The direct Flint request took 93.87 seconds, beyond the application's 30-second per-call deadline. The free test verified deterministic publication on provider failure and reached live semantic review with ERNIE. Publication of a validated model narrative remains open.

## Final model-independent technical verification — 2026-12-08

PR [#45](https://github.com/orgpilot-team/OrgPilot/pull/45), checked commit [`47d505e`](https://github.com/orgpilot-team/OrgPilot/commit/47d505e5e1aa17c73fc78dfef74ba52183a9638e). All four GitHub Actions jobs passed on 2026-12-08:

| Job | Evidence |
|---|---|
| Product integration | [PASS — 147469668800](https://github.com/orgpilot-team/OrgPilot/actions/runs/48064156702/job/147469668800) |
| Bootstrap HTTP | [PASS — 147469668806](https://github.com/orgpilot-team/OrgPilot/actions/runs/48064156702/job/147469668806) |
| Local HTTPS preview | [PASS — 147469668172](https://github.com/orgpilot-team/OrgPilot/actions/runs/48064156702/job/147469668172) |
| Web API contract | [PASS — 48064156701](https://github.com/orgpilot-team/OrgPilot/actions/runs/48064156701) |

Integration output: **52 Python tests; 203 extended evidence checks, 0 failed, 0 skipped**. Additional historical reconstruction checks passed. The preceding `0e50cb5` run passed 196 extended checks but failed to read the reference drop manifest; `cc3e296` corrected the CI mount by using a disposable readable copy. The tracked reference dataset remained unchanged. The `3570309` integration passed the decision/reconstruction gates; the then-remaining HTTPS failure was corrected by `47d505e`.

- Independent product question and document jobs share the UTC-day budget; exact settlement and recovery pass. The independent document revision keeps the original verified archive, root, parent, feedback and accepted result. Conversation history, concurrency, current authorized reads and manager isolation pass.
- The synthetic replay decision integration rejects unauthorized approval and premature/cross-replay reads; stores exact pinned criteria, task prerequisites, execution time and effect receipts, without leaking product state. The explicit observed series does not justify unsupported causal attribution.
- Worker reconstructs a historical day using the actual reference inputs plus synthetic late and current-day orders. The new late order enters the historical count, the future order does not, and the original snapshot remains immutable. Fourteen initially unpopulated definitions are certified on the reference cutoff; all pinned definitions pass independent SQLite/PostgreSQL parity. The actual reconstruction receipt produces corrected publications for all ten managers; original formal exports and bytes remain unchanged and retry is idempotent.
- The local HTTPS preview authenticates a real administrator, verifies session and antiforgery, and denies unbound evidence access. Chromium's trust and the Playwright Node driver's trust are both tested. No TLS bypass or external protected tunnel is used.

**Disposition:** Stage 6 model-independent technical scope is complete under the project lead's dated deferrals. No paid model call was made in these final CI runs. Actual provider quality, cost, latency, complete reference scenarios and full 90-day replay, integrated product acceptance and external protected preview are not certified by this record. Prior results remain historical. [Current stage status](../BACKEND_DEVELOPMENT_STAGES.md#6-bounded-agent-runtime-decisions-publication-and-submission).
