# Durable replay implementation and review

The durable job lifecycle and evaluation identity are implemented. Scripted manager commands use an opt-in provisional profile. The [Stage 4 exit gate](../BACKEND_DEVELOPMENT_STAGES.md#4-durable-execution-and-replay) stays open while the final grants decision and the remaining acceptance checks are pending.

## Replay day and pinned inputs

The Scheduler sequences drop days `000` through `090`. Morning `R` has access to drops and scripted changes through `R-1`, with the previous calendar date as the inclusive business cutoff in `Asia/Tehran`. The initial load is a bootstrap drop with no manifest business date. Simulated business time comes from the pinned dataset calendar. Keep the operational timestamps for leases and deadlines out of business calculations and content hashes.

The checked-in dataset contains 90 consecutive calendar days, 91 matching manifests, and 23 scripted inputs whose dates match the corresponding drop dates. The initial CRM load contains no records after the cutoff derived from the day 1 calendar date. The script array is out of day order. Replay must group by business day and preserve original order within each day, retaining the input ID and original position. Questions, uploads, and decision inputs remain available for their later handlers.

The current snapshot builder already rejects a future drop or canonical fact. The durable runner also needs to reopen the same archived inputs after a restart. Build the day from the archived batch references in earlier receipts plus that day's intake result, and bind the versioned calendar, configuration, policy, and organization to the plan. `DailyKpiProcessor.PrepareAsync` has an overload that consumes an explicit batch prefix. The CLI overload rereads the source prefix and is unsuitable for recovering a pinned run. Reuse persisted KPI results for `DailyAnalyticsProcessor.BuildAsync`. The current `RunAsync` entry point calculates the snapshot KPIs again.

## Ownership

1. Backend Run Coordinator validates the control principal, resolves the day and its inputs, and atomically commits the pinned run and its dependency graph before returning a run ID. The Worker receives read access to the assigned plan and narrowly scoped write access for claim, attempt, and outcome operations. PostgreSQL remains the source of truth.
2. Worker Run Stage Coordinator claims ready deterministic work and invokes the existing intake, snapshot, KPI, and daily analytics use cases. Outcomes refer to immutable stage results. A lease generation must fence stale heartbeat and outcome writes. If a process stops between committing a stage result and its receipt, re-execution must reuse or verify the same immutable result.
3. Scheduler Replay Command derives the simulated day and orders the run. Its Run Status Client uses the Backend API for start and status, resumes using the same pinned run identity, and stops at a failed or incomplete day. The day sequence and prior analytics result must be checked against durable receipts. Only the Worker executes deterministic stages, and only the Acceptance Test Harness uses SQLite.
4. Backend Configuration Service remains the entry point for authorized typed configuration operations. It applies validation, approval, parity eligibility for KPI definition versions, and D+1 activation. A deterministic payload for each approved scripted change must come from versioned evaluation input.

## Run lifecycle and identity

| Decision | Implementation |
|---|---|
| Job lifecycle | Apply the 300-second evaluation envelope to the complete processing day. Jobs have a finite deadline capped by the applicable day or operation deadline. Use a 30-second lease, a 10-second heartbeat, and 2-second polling and reconciliation. Allow one retry for a transient failure or expired claim after 2 seconds if time remains. Terminal failures stay recorded and immutable. Mark dependents blocked when a required prerequisite fails and preserve independent successes. Use pinned input, day, and logical job identity for idempotency. Keep the model-call retry policy in ADR-0022 separate. |
| Control and manager identities | Give the authenticated Scheduler service only start and status access for its replay. For a scripted manager request, bind the replay, pinned source version, day, and event ID to the active manager resolved by the Backend. Require the same command authorization and validation path used for an interactive request. |

## Provisional command grants

The opt-in development and evaluation profile pins the script hash, preserves event identity and order, and binds each payload to its actor and resource. Submission and approval remain separate operations and records. The manager named in each of the three grants may perform both operations within that grant.

| Event | Actor and provisional operation | Typed payload |
|---|---|---|
| `IN01` | M01 submits and approves their own priority. | Rank on-time delivery (`K_ORG_ONTIME`) before customer satisfaction (`K_ORG_CSAT`). |
| `IN05` | M01 submits and approves the Marketplace organization revision. | Add team `T_MKT` to `U_SAL`, supervisor `M11`, and staff E25 and E26. |
| `IN06` | M04 submits and approves the response-team KPI warning revision within `U_SUP`. | Change the warning threshold for `K_RSP_FRT_MED` from 3 to 4 hours. Require an independently verified parity receipt for the revised KPI definition. |

The baseline manager, team, and staff rows put the Marketplace change at day 75. In replay, the morning report uses the previous night's organization cutoff, and `IN05` activates on morning 76 under ADR-0014. The existing direct reporting command still uses its snapshot's original baseline selection unless the snapshot carries the replay cutoff.

**Product follow-up.** The final product grants remain open. Review them after Backend Stage 8 and frontend completion. [Post-delivery frontend follow-up](../FRONTEND_DEVELOPMENT_STAGES.md#post-delivery-frontend-follow-up)

## Verification on 2026-11-29

| Check | Result |
|---|---|
| Build and regression | Release solution build passed on .NET SDK 10.0.303 with zero warnings and errors. Thirty daily analytics rule checks passed, including the initial-load cutoff. The development dataset regression reported zero failures and 223,558 canonical facts. |
| Migrations and formatting | API and Worker migrations passed on a fresh PostgreSQL database and on repeat. EF reported no pending replay model changes. The C# whitespace and Docker Compose configuration checks passed. |
| KPI parity | PostgreSQL and SQLite agreed within the accepted tolerance for 56 definitions on the checked-in day-91 fixture, including the warning revision for `K_RSP_FRT_MED`. |
| Authenticated control | Unsigned and forged requests were denied. A signed request could access only its configured replay. Starting a day before its predecessor finished returned a conflict. |
| Durability and recovery | A run committed without a Worker or a wake-up. The test terminated the first Worker during intake and started two Workers. PostgreSQL stored one expired attempt and one successful attempt, and the run kept its original ID. Repeating the range produced no duplicate stage attempts or results. |
| Scripted changes | A compact four-drop fixture exercised all three provisional commands through the Backend and verified D+1. Marketplace received an internal report on the morning after its change. The fixture also verified missing and late tickets and excluded future KPI dates. |
| Terminal failures | A fifth drop with a mismatched manifest date stopped the replay, recorded one permanent failure, and blocked the three dependent stages. |
| Database permissions | The Backend can close runs and cannot insert Worker attempts. The Worker cannot create or close runs. |

The compact fixture uses the first five development drops and the checked-in configuration. It moves the three scripted changes to adjacent days and introduces a late source and an invalid manifest. This lets the authorization and activation paths run without requiring the full calendar. Test logs and the fixture are in `test-results/durable-replay-check/`.

## Local upgrade and module layout

The main local `orgpilot` database on port 5432 applied `20261129090000_DurableReplay` and `20261129090100_EligibleKpiWarningVersions`. The four run-control tables and the KPI warning view are present. There were four snapshots and 219 KPI runs both before and after the upgrade. The final migration commands found no pending local migrations, and the main API readiness check returned HTTP 200.

Backend API migrations are stored with their owning Configuration and Run Control modules. The Worker keeps the existing shared contexts for Intake, Snapshots and KPIs, and for Daily Analytics. The layout preserves the original migration IDs and context mappings. EF reported no pending model changes in all four affected contexts. The module structure keeps small capabilities flat and groups separate responsibilities where it helps navigation. [Coding conventions](../CODING_CONVENTIONS.md#backend-module-directories)

The replay API resolves its error details from module-owned resource files. HTTP verification returned Persian for `fa` and `fa-IR`, and English for `en-US`, an unsupported language, and an omitted language header. The API preserved the HTTP status in each case.

After extracting the replay transaction port, an isolated four-day replay committed the three scripted command receipts. Repeating the range reused the same run IDs and attempts. The forced-interruption test passed in the earlier run. Automatic approval review reached its usage limit before the follow-up forced-interruption run could start.

## Architecture and skill review

- `architecture` and `code-review` guided module boundaries, concurrency review, and failure handling. The Backend owns planning and terminal day state, the Worker owns attempts and stage results, and the Scheduler calls the Backend. Lease writes check attempt number and lease expiry. Domain output can be written again under the same immutable identity when retry follows a missed receipt.
- `aspnet-core`, `entity-framework-core`, and `microsoft-extensions` guided authenticated minimal endpoints, migration ownership, one transaction for approved scripted changes and the plan, scoped application components, the hosted Worker, and the Scheduler's typed HTTP client.
- `modern-csharp` guided compatibility with the pinned .NET 10 SDK. `run-tests` guided the executable acceptance checks. `docker-compose-patterns` guided development service wiring and read-only input mounts.
- `project-setup` guided the module layout follow-up within the existing projects. The Run Coordinator now uses an application port for the transaction that commits its run plan and scripted configuration changes together.
- Not applicable to this change are `web-api` (controller APIs), `project-setup` (solution scaffolding), `docker-build-strategies` and `docker-project-foundations` (image construction and initial container setup), `test-anti-patterns` (test-suite audit), `didrah-component-workflow`, `vercel-react-best-practices`, and `web-design-guidelines` (frontend), and `langchain-build-agent`, `langfuse`, and `pydantic` (Python and AI runtime). Session skills for external research, account tools, UI and visual assets, document artifacts, and skill management were outside the repository backend scope.

## Independent manager report persistence

The daily analytics stage reuses the pinned KPI results and computes the shared workflow observations and signals once per attempt. The Worker commits that shared result first. Each manager's internal candidate and evidence then commit together in a separate PostgreSQL transaction. A manager write failure leaves earlier commits intact and the Worker attempts the remaining managers unless the job is canceled. A failure in the shared calculation or report assembly still fails the stage. The [independent reports ADR](../Analytics/adrs/0009-publish-manager-reports-independently.md) also governs the downstream publication work in Stage 6.

`ContentHash` still fingerprints the full deterministic result, including all intended reports. It is a content check rather than a coverage count. Existing daily, report, and evidence IDs and stored JSON formats remain compatible. Retry checks the shared hash, inserts any missing manager row, and compares the stored candidate and evidence as JSONB when the manager row already exists. The existing keys serialize competing inserts and prevent duplicates. A content mismatch is reported and the original row is preserved. No migration is needed.

After attempting the managers, the Worker records a failed report-evidence attempt with the failed manager IDs and reasons. Transient write failures are eligible for the existing bounded retry. A permanent failure or exhaustion of the retry policy leaves the replay day `incomplete`. The Scheduler still stops at that day. The direct report-evidence command can rebuild from the same snapshot and predecessor to fill a gap without rewriting committed reports. That command does not change the recorded terminal replay outcome.

### Manager persistence verification on 2026-11-29

| Check | Result |
|---|---|
| PostgreSQL regression | The Acceptance Test Harness passed all 10 checks under `--check-manager-report-persistence`. The fixture blocked M02 with the report ID uniqueness constraint and verified that M01 and M03 committed, the shared day remained readable, and concurrent retries added M02 exactly once. It compared the stored candidates and evidence, rejected a mismatched evidence row, and verified that successful PostgreSQL row versions stayed unchanged. |
| One-day Worker and replay | In the isolated replay database, a temporary constraint rejected M02 only for the fixture Worker. The replay API returned day state `incomplete` with `manager-reports-incomplete:M02=write-failed`. M01 and M03 were still stored. After the constraint was removed, rebuilding evidence from the same snapshot added only M02. |
| Existing output | Rebuilding a previously completed compact fixture day reproduced the original daily result ID and content hash. All 10 existing report and evidence IDs and PostgreSQL row versions matched before and after. |
| Build and deterministic rules | The .NET Release solution build passed with zero warnings or errors. All 30 daily analytics rule checks passed. |

## Open verification

Final scripted command grants remain open. Replay runtime measurement, including a heavy-day spot check, is deferred to [Stage 8](../BACKEND_DEVELOPMENT_STAGES.md#8-full-replay-acceptance-and-evaluation-deployment). Stage 8 will measure all 91 drops and verify the 300-second daily limit across the full pipeline. The existing execution deadline remains in force. The historical timing of about 201 seconds covers the Stage 2 path alone.
