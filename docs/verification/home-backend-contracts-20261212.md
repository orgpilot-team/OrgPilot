# HM-INT-06.2 Home Backend contracts

The starting checkpoint was `365b4a8f` on `feature/home-integration`. This record covers the Backend read contracts. The Senior Home components still use presentation data. The authenticated operational worklist remains at `/`. [Home checkpoint](../FRONTEND_DEVELOPMENT_STAGES.md#home-integration-checkpoint)

## Endpoints and readiness

| Stage and section | Read contract | Ready now | Unavailable or deferred |
|---|---|---|---|
| A · HM-S01 Organizational Health Map | `GET /api/account/home/health?expectedSnapshotId=…` | Authorized hierarchy, KPI counts, verified scalar catalog coverage, Snapshot and cutoff | No authoritative display name or full applicable-KPI count in this projection. Score and overall classification belong to HM-INT-06.3. |
| B · HM-S02 Priorities & Signals | `GET /api/account/home/signals?expectedSnapshotId=…&limit=…` | Recipient-ranked items before the published brief cap. Authorized lifecycle totals, grouped members, severity, optional priority position and matching evidence. | Prose explanations, combined group readings and missing labels or units. A missing or ambiguous source produces unavailable coverage. |
| C · HM-S03 Decision Worklist | `GET /api/account/decisions` and `GET /api/account/decisions/{id}` | Authorship, decision state, criteria, plan and review history. Exact report or document provenance when authorized and recorded. | Display names, free-form fields without authoritative records, creation when revision 1 is outside the returned history, and version links for publications without exact stored provenance. |
| D · HM-S04 Action Tracking | Authorized `tasks` on the worklist and decision detail | Task action, owner ID, scope, status, due time, overdue, prerequisite visibility, parent entry, history and recorded execution evidence. | Separate descriptions and unrecorded schedule events. Parent content and prerequisite details withheld by policy. |
| E · HM-S05 Decision Impact | `GET /api/account/decisions?includeHomeImpact=true&expectedSnapshotId=…` and `GET /api/account/decisions/{id}/impact?expectedSnapshotId=…&assessmentId=…` | Batched latest summary and selectable authorized history. Exact measurement windows, target, guardrail, outcome, effect and available observations. | Assessments and chart evidence absent from the source. Confounder details outside the permitted adjustment reference. History outside the existing 30-day eligibility window. |
| F · Shared contract | `web-v1.openapi.json` and `account-contract.ts` | Generated API, repository contract verification, and the documentation links below. | Authenticated browser integration and production data coverage remain outside this verification. |

[Home endpoints](../../src/BackendApi/Modules/IdentityAccess/Endpoints/ProductDashboardEndpoints.cs#L44) · [Decision endpoints](../../src/BackendApi/Modules/ManagerInteraction/Endpoints/DecisionFollowUpEndpoints.cs#L9) · [OpenAPI](../../src/WebApp/src/shared/api/web-v1.openapi.json) · [TypeScript](../../src/WebApp/src/shared/api/account-contract.ts)

## Field mappings

`→` maps response fields to approved presentation fields. The mappings describe the integration work that remains.

| Presentation model | Field mapping |
|---|---|
| `OrganizationalHealthNodeData` | `nodes[].id → id`. `displayName` or the actual `id → name`. `parentId → children` by joining returned nodes. `evidence.score → score`. `warningKpiCount → warningCount` and `criticalKpiCount → criticalCount` independently. Read `classification`, `healthyKpiCount`, `evaluableKpiCount`, `applicableKpiCount`, `catalogKpiCount`, `availability` and `coverage` directly. Keep the response `snapshot` and `cutoff` with these inputs. |
| `SignalItemData` | `items[].id/title/scopeId/explanation/reading/unit/lifecycle/severity → id/title/scope/explanation/value/unit/lifecycle/severity`. Format exact decimal strings at presentation time. Preserve nulls. Use `rank` for row order and `priorityPosition` for saved manager priority. Use `counts.total/new/ongoing/escalated` for filter badges. The row list can be bounded. `members[]` supplies episode, actual scope, owner, KPI and definition IDs, observation date, suppression state and evidence references. `recipientId` identifies the audience separately from the owner. |
| `DecisionWorklistEntry` list | `decisions[].id/action/status/affectedScopes/deadline → id/title/status/scope/deadline`. Preserve the exact status values `Pending`, `RevisionRequested`, `Confirmed`, and `Rejected`. Use `isAuthor` for My Decisions across states. Use authorized `approverId`, `cardVersion`, and `feedback` when needed. |
| `DecisionWorklistEntry` drawer | `authorDisplayName` or permitted `authorId → proposer`. `createdAt → createdOn`. `source.type/reference/reportId/reportVersionRef/documentRef → source` and exact source links. `source.problemStatement/selectedOptionId/rationale → problem/selectedOption/rationale`. `source.expectedImpact/cost/risk/confidence → impact.estimate/cost/risks/confidence`. `decision.criterion.target/guardrail/measurementDays → execution.targetKpi/targetCondition/guardrail/measurementPeriod`. Use only the visible `decision.tasks[].assigneeId` and `visibleTaskCount` with `planCoverage` for owner and plan. `source.evidenceRefs/documentFragments → evidence` as recorded; generic references do not establish KPI or signal labels. `history[].recordedAt/reviewAction/cardVersion/status/feedback → history[].date/event/version/status/detail`; use the recorded status when a transition has no review action. |
| `ActionTrackingEntry` | `tasks[].id/action/scopeId/assigneeId/status/dueAt/overdue/waitingForPrerequisite → id/title/scope/assignee/status/deadline/overdue/waitingForPrerequisite`. Filter overdue independently of `Scheduled`, `InProgress`, and `Executed`. `prerequisiteVisibility` carries `none`, `visible`, or `withheld`. `prerequisite.id/action/status → prerequisite.id/title/status` for visible items. `parentDecision.id/action/approverId → decision.id/title/approver`; use detail `authorId` for `decision.proposer` only when available. `history[].update.status/actorId/recordedAt → history[].status/actor/timestamp`. `executedAt/executionEvidenceRef → executedAt/evidenceRef`. `description` is unavailable. |
| `DecisionImpactEntry` list and timeline | `homeImpact.latest.outcome → outcome`. Preserve `improved`, `worsened`, `no_change`, `too_early`, `insufficient_data`, and `not_isolatable`. Derive the presentation label for execution from the measurement anchor and execution state. `measurementAnchor → measurement.start` for actual execution time. `latest.evaluatedThrough → measurement.latest`. `selected.measurementDays → measurement.period`. `selected.baselineWindow/measurementWindow → measurement.baselineWindow/postWindow` using inclusive `from` and `through`. `history[].evaluatedThrough/outcome/id → history[].date/outcome` and assessment selector. Read the selected version to show its observed value or limitation. |
| `DecisionImpactEntry` KPI and chart | `selected.target.label/unit/direction/limit/comparison → kpi.name/unit/direction/target.threshold/target.operator`. The Backend supports `GreaterThan`, `AtLeast`, `LessThan`, and `AtMost`. The current model needs strict operator labels before UI integration. `selected.chart.baseline/after → kpi.baseline/observed`. `selected.targetMet → kpi.achievement` when set. `selected.observedChange → kpi.change` uses the difference of the recorded aggregates and the KPI unit. Keep `estimatedEffect` and `estimateUnit` separate. `selected.chart.observations[].date/value → kpi.observations`. Use `chart.target` and `chart.measurementStartsOn` for the chart reference marks. The latter is the calendar-day boundary. Use `aggregateAvailability` and `observationCoverage` for chart state. |
| `DecisionImpactEntry` guardrail and methodology | `selected.guardrail.label/unit/limit/comparison → guardrail.name/unit/condition`. `guardrailObservation → guardrail.observed`. Derive compliance from a non-null `guardrailBreached`. Keep actual pending and unavailable target or guardrail states distinct. `selected.method/evidenceQueryIds/chart.observationCoverage/limitation → methodology.method/evidence/coverage/limitations`. Use `confidence`, `assumptions` and `confounders` with the recorded outcome for methodology and isolation. |

[Health model](../../src/WebApp/src/features/home/components/organizational-health/OrganizationalHealthNode.tsx#L4) · [Signal model](../../src/WebApp/src/features/home/components/priorities-signals/PrioritiesSignals.tsx#L12) · [Decision model](../../src/WebApp/src/features/home/components/decision-worklist/DecisionItem.tsx#L14) · [Action model](../../src/WebApp/src/features/home/components/action-tracking/ActionItem.tsx#L14) · [Impact model](../../src/WebApp/src/features/home/components/decision-impact/DecisionImpactItem.tsx#L20) · [Impact chart](../../src/WebApp/src/features/home/components/decision-impact/DecisionImpactChart.tsx#L20)

## Reuse, access, and persistence

- Health reuses Dashboard hierarchy and current and pinned metric grants. It applies the existing scalar catalog bounds and consumes the recorded threshold states. Signals reuses the saved Signal Engine ranking, suppression and recipient context, and the transaction-bound report-package grant. Senior Manager analytics exclude team-level data. Unit Manager and Team Supervisor use the existing scope grants.
- Decision and Follow-Up applies decision review and assignment rules independently of analytics. It reuses existing revision records, task events, deterministic adoption identity, publication selections, and document validation receipts. Assignment-only viewers receive the permitted parent ID and status plus their authorized tasks. Unknown or wholly hidden decisions return 404. The authorization restrictions apply to each returned transition and prerequisite.
- Impact reuses the Decision Effect Evaluator and verified metric history. It checks full task-plan visibility and the applicable analytical scope for the decision, target, guardrail, and configured comparator. A historical assessment has its own verified Snapshot. The current Snapshot and authorized prior dates share organization and policy versions. The timeline returns up to 100 assessments from the existing eligibility window. Use the same `expectedSnapshotId` for the list and drawer. An explicit `assessmentId` requires this fence. Empty, unavailable, withheld, and incomplete coverage are distinct. A changed projection returns 409. An invalid limit or assessment request returns 400.
- The three additive migrations create narrow read functions. `ScopedHomeSignals` returns the complete authorized canonical source independent of publication. `DecisionProposalSourceRead` looks up the exact accepted receipt without the live proposal menu limit or deadline. `ScopedHomeDecisionImpact` reads persisted assessments using the existing transaction grant and exact recorded execution and window. Each function has a fixed search path and explicit API execute permission. It grants no new table access.

[Approved access and health policy](../Analytics/docs/10-backend-api-components.md#home-monitoring-reads) · [Health and signal service](../../src/BackendApi/Modules/IdentityAccess/Application/ProductDashboardService.cs#L36) · [Signal ranking](../../src/BackgroundWorker/Modules/Signals/SignalRanking.cs#L12) · [Decision projection](../../src/BackendApi/Modules/ManagerInteraction/Application/DecisionFollowUpService.cs#L103) · [Report provenance](../../src/BackendApi/Modules/PublicationDelivery/Application/ReportDecisionProposals.cs#L61) · [Document provenance](../../src/BackendApi/Modules/ManagerInteraction/Application/DocumentProcessingRunner.cs#L212) · [Impact service](../../src/BackendApi/Modules/ManagerInteraction/Application/DecisionImpactService.cs#L6)

## Verification commands

The cached SDK image used .NET 10.0.405. The isolated PostgreSQL 18 instance used temporary storage and an internal network. The repository was mounted read-only for compilation and data fixtures. The contract generator wrote only the OpenAPI and TypeScript artifacts to the repository. The test process used isolated database connection variables, `DATA_DIR`, and `WEB_API_CONTRACT_PATH` for schema checks. Existing provisioning scripts `scoped-evidence-reader.sql` and `agent-runtime-role.sql` ran only against the isolated fixture. The extended evidence suite simulated model receipts locally.

```text
dotnet build src/SchedulerReplay/Acceptance/OrgPilot.Acceptance.csproj -c Release --no-restore -o /tmp/acceptance
dotnet /tmp/acceptance/OrgPilot.BackendApi.dll --migrate
dotnet /tmp/acceptance/OrgPilot.BackgroundWorker.dll --migrate
dotnet /tmp/acceptance/OrgPilot.BackendApi.dll --migrate-report-analysis
dotnet /tmp/acceptance/OrgPilot.Acceptance.dll --check-manager-identity
dotnet /tmp/acceptance/OrgPilot.Acceptance.dll --check-daily-analytics-rules
dotnet /tmp/acceptance/OrgPilot.Acceptance.dll --check-decision-review
dotnet /tmp/acceptance/OrgPilot.Acceptance.dll --check-home-decisions --isolated-database
dotnet /tmp/acceptance/OrgPilot.Acceptance.dll --check-decision-effects
dotnet /tmp/acceptance/OrgPilot.Acceptance.dll --check-home-evidence --isolated-empty-database
dotnet /tmp/acceptance/OrgPilot.Acceptance.dll --check-report-writer
dotnet /tmp/acceptance/OrgPilot.Acceptance.dll --check-extended-evidence
dotnet build src/BackendApi/OrgPilot.BackendApi.csproj -c Release --no-restore -o /tmp/web-contract
node src/WebApp/scripts/account-contract.mjs /tmp/web-contract/OrgPilot.BackendApi.dll --write
node src/WebApp/scripts/account-contract.mjs /tmp/web-contract/OrgPilot.BackendApi.dll --check
node --experimental-strip-types --test src/WebApp/scripts/tests/product-contract.test.mjs src/WebApp/scripts/tests/workflow-backend-api.test.mjs src/WebApp/scripts/tests/product-frontend-wiring.test.mjs
npm.cmd run typecheck
git diff --check
```

## Verification results

| Checklist | Result |
|---|---|
| A · Health inputs | Verified. Manager identity and health checks passed 23 assertions. The PostgreSQL fixture verified the authorized hierarchy, the Senior team exclusion, and serialization. |
| B · Signals | Verified. Daily analytics checks passed 40 assertions. The tests cover ranking, recipient lifecycle, priority, suppression, grouping, and totals beyond the result limit. The PostgreSQL fixture verified recipient grants and serialization. |
| C · Decisions | Verified. Decision review passed 28 assertions. Home decision details passed five PostgreSQL assertions. Extended evidence covered exact accepted report option and publication provenance, original and revised document provenance, legacy publication behavior, and adoption retries. |
| D · Tasks | Verified in decision review and PostgreSQL. The checks cover assignment-only visibility, hidden versus absent prerequisites, history, actual execution, and independent overdue state. |
| E · Impact | Verified. The evaluator passed ten assertions across all existing outcomes. The dedicated PostgreSQL Home evidence run passed 72 assertions, including exact history and Snapshot selection, chart compatibility, scoped batch summaries, and actual response serialization. |
| F · Contracts and documentation | Both Docker builds succeeded with zero warnings and zero errors. The isolated extended evidence suite passed 280 assertions. The report Writer passed four assertions. Fresh migration and upgrade checks passed on isolated PostgreSQL. OpenAPI generation and drift checks passed. All 29 Web contract tests, TypeScript compilation, and the Git whitespace check passed. |

The first extended evidence run needed the local model-budget seed. The next attempts identified two absent fields in the synthetic report recipient context. The successful run used the local seed and the complete fixture. Verification exercised Backend service and database reads and serialized responses. The suite did not use a live authenticated browser or production data.

## Changed files

- `docs/` contains the added `verification/home-backend-contracts-20261212.md`. Updated files are `FRONTEND_DEVELOPMENT_STAGES.md`, `BACKEND_DEVELOPMENT_STAGES.md`, `Analytics/docs/05-runtime-flows.md`, `Analytics/docs/09-web-application-components.md`, `Analytics/docs/10-backend-api-components.md`, `Analytics/adrs/0015-decision-effect-evaluator.md`, and `Analytics/adrs/0017-signal-episode-contract.md`.
- `src/BackendApi/Modules/IdentityAccess/` contains `Application/IDashboardEvidencePort.cs`, `Application/HomeHealthResponse.cs`, `Application/HomeSignalsResponse.cs`, `Application/ProductDashboardService.cs`, `Endpoints/ProductDashboardEndpoints.cs`, `Endpoints/ProductLogin.cs`, `Endpoints/WebProductOperations.cs`, and `Persistence/PostgreSqlScopedQuery.cs`.
- `src/BackendApi/Modules/ManagerInteraction/` contains `Application/DecisionDetails.cs`, `Application/DecisionFollowUpService.cs`, `Application/DecisionImpactResponse.cs`, `Application/DecisionImpactService.cs`, `Application/DocumentProcessingRunner.cs`, `Application/IReportDecisionProposals.cs`, `Endpoints/DecisionFollowUpEndpoints.cs`, and `Persistence/PostgreSqlDecisionFollowUpStore.cs`.
- `src/BackendApi/` also contains `Program.cs`, `Modules/PublicationDelivery/Application/ReportDecisionProposals.cs`, and `Modules/PublicationDelivery/Persistence/InsightBriefMigrations/20261212121000_DecisionProposalSourceRead.cs`.
- `src/BackgroundWorker/Persistence/DailyAnalytics/Migrations/` contains `20261212120000_ScopedHomeSignals.cs` and `20261212122000_ScopedHomeDecisionImpact.cs`.
- `src/SchedulerReplay/Acceptance/` contains `DailyAnalyticsRuleChecks.cs`, `DecisionReviewChecks.cs`, `ExtendedEvidenceChecks.cs`, `HomeDecisionReadChecks.cs`, `HomeImpactChecks.cs`, `ManagerIdentityChecks.cs`, `Program.cs`, and `RestatementPublicationChecks.cs`.
- `src/WebApp/` contains `scripts/account-contract.mjs`, `src/shared/api/account-contract.ts`, and `src/shared/api/web-v1.openapi.json`.

## Remaining work

HM-INT-06.3 completes the score and card contracts. See the [completion record](#hm-int-063-completion) below.

Senior Home integration must map the five response projections into the approved components. It must handle loading, authorized empty results, bounded collections, missing evidence, withheld data, and stale Snapshots. It must support strict comparisons in the existing Impact display. Verify the three manager roles against a real authenticated session at integration time. Keep operational access available until Assistant parity. [Frontend handoff](../FRONTEND_DEVELOPMENT_STAGES.md#home-integration-checkpoint)

## HM-INT-06.3 completion

| Home section | Final MVP fields and use |
|---|---|
| Organizational Health | `evidence.score` now carries the decimal score for the individual scope. Use `classification` before rounding the score for display. `applicableKpiCount` remains null. |
| Decision Worklist | `decisions[].authorId` supplies the recorded author identifier. `sourceType` supplies `manual`, `document`, or `report` when permitted and established from the recorded card. Use `isAuthor` for My Decisions. Assignment-only items withhold the author and source fields. |
| Decision Impact | `homeImpact.targetKpiId`, `targetLabel`, `unit`, `baseline`, `observed`, `targetValue`, `observedChange`, and `targetMet` supply the card KPI. Use `latest.outcome` for the persisted outcome. Use `measurementState` for execution and measurement progress. `assessment_unavailable` means that the window has ended, with no completed assessment available. A prior `too_early` outcome can still appear in `latest`. An `insufficient_data` outcome is a persisted assessment. The target value comes from the approved criterion. Comparable values require the exact definition and a verified query run in the selected assessment Snapshot. |

[Score calculation](../../src/BackendApi/Modules/IdentityAccess/Application/HomeHealthResponse.cs) · [Decision projection](../../src/BackendApi/Modules/ManagerInteraction/Application/DecisionFollowUpService.cs) · [Impact projection](../../src/BackendApi/Modules/ManagerInteraction/Application/DecisionImpactService.cs)

| HM-INT-06.3 verification | Result |
|---|---|
| Cached Docker SDK | Backend and Acceptance builds passed with zero warnings and zero errors. |
| `--check-manager-identity` and `--check-decision-review` | Passed 30 and 28 assertions. These include the health boundaries, role visibility, and operational worklist rules. |
| `--check-home-evidence --isolated-empty-database` and `--check-home-decisions --isolated-database` | Passed 78 and 9 assertions on isolated PostgreSQL 18. The checks include exact Snapshot evidence, missing assessment states, source visibility, assignment-only redaction, and the generated wire contract. |
| Web contracts | OpenAPI and TypeScript generation, contract drift, 29 Node contract tests, and TypeScript compilation passed. |

HM-INT-06.3 adds no migration. Before Frontend integration, use the standard migration pipeline if the target database still needs the three HM-INT-06.2 read functions. Build the Backend and WebApp with the updated contracts. Live authenticated role checks remain part of Frontend integration.

## HM-INT-06.4-R01 verification

The cached Docker SDK built the Backend API, Background Worker, and Acceptance harness with zero warnings and zero errors. Fresh Backend, Worker, and report-analysis migrations passed on isolated PostgreSQL 18. The manager identity checks passed 30 assertions. The daily analytics rule checks passed 40 assertions. The Home evidence checks passed 86 assertions. These checks verified the effective hierarchy before and after the reference Marketplace revision, the Home health boundaries for all three roles, isolation between `home-health` grants and detailed KPI reads, and the Signal policy correction. The Marketplace team is part of the effective organization of the current Snapshot. The Home read uses the recorded hierarchy and makes no change to it. OpenAPI and TypeScript contract drift checks passed. [Home health checks](../../src/SchedulerReplay/Acceptance/HomeHealthChecks.cs)

The project lead confirmed that the development migration services applied `20261212130000_ScopedHomeHealth` and `20261212131000_HomeSignalAccessPolicy`. The Backend API was healthy after the rebuild and restart. The authenticated Senior Home displayed the expected hierarchy and two escalated signals from stored Backend evidence. Live team-level BI denial remains an acceptance check. [Project lead's Senior Home review](../FRONTEND_DEVELOPMENT_STAGES.md#home-integration-checkpoint)
