# Stage 7 — chart foundation implementation checkpoint (2026-12-08)

**Status:** partial implementation; Stage 7 exit gate remains open. PR [#47](https://github.com/orgpilot-team/OrgPilot/pull/47), branch `feature/stage-7-backend-presentation`. Approved scope: [Stage 7](../BACKEND_DEVELOPMENT_STAGES.md#stage-7-substages) and [Chart presentation contract](../Analytics/docs/17-chart-presentation-contract.md). No new architectural approval is implied by this checkpoint.

## Implemented

- `c21de31`: independent renderer-neutral .NET library, immutable intent/spec/evidence/presentation contracts, builder, validation, serialization, acceptance checks and build dependencies. No database, authorization, query or renderer dependency in the shared library.
- `bc99824`: policy-version hashing, pinned source, measure, snapshot and scope validation; Worker report chart policy and additional independent expected-value checks.
- `7760696`, `8716656`, `b5ac1ae`, `e6b6917`: Worker report chart assembly and separately persisted, immutable report chart sets. Actual EF scaffold produced migration `20261208144252_ReportChartSets`, designer and snapshot; restricted Worker runtime grants are explicit PostgreSQL SQL. The temporary scaffolding workflow was removed.
- `b1cedf2`: PostgreSQL acceptance assertions for pinned exact values, chart failure isolation, partial report retries, and immutable stored chart versions.

## Delegated implementation choices

- The internal schema is `1.0`. Decimal points and targets serialize as exact invariant decimal strings; unavailable points remain JSON null. This is not yet an approved/generated web-v1 wire artifact.
- Both .NET hosts bind the configured chart policy from their respective `appsettings.json`. The effective policy version includes a hash of all limits. The initial history window is 30 calendar days and the lineage reference maximum is 2,000; existing approved limits are retained. Changes require a different effective policy version.
- The initial scheduled policy prioritizes pinned manager KPI preferences, with a stable KPI-ID tie break. It selects own-scope registered KPIs with verified results, uses line charts for scalar history and bar charts for a dimension at the report cutoff. Descendant/cross-measure comparisons and unsupported result shapes are not silently manufactured.
- Worker storage owns `report_evidence.report_chart_sets`; the row binds to the immutable candidate through its composite key, source evidence, snapshot and deterministic `report-version/<report-id>`. Store content as text plus SHA-256 to preserve the exact serialized bytes; the policy is stored with its chart bundle. No historical report backfill and no replacement on retry. A chart write failure rolls back only its savepoint and leaves the canonical report available.
- No formal brief or QA schema, protected dataset, frontend UI, or approved role grant changed.

## Observed verification

| Commit/run | Observed result |
|---|---|
| `c21de31` [Web API contract](https://github.com/orgpilot-team/OrgPilot/actions/runs/48081973845) | Passed existing web-v1 build/drift check. |
| `c21de31` [Product integration](https://github.com/orgpilot-team/OrgPilot/actions/runs/48081974064) | Integration and bootstrap jobs passed; preview job cancelled. Includes initial chart acceptance checks. |
| `bc99824` [Web API contract](https://github.com/orgpilot-team/OrgPilot/actions/runs/48083035391) | Passed; product integration was cancelled before completion by later changes. |
| `7760696`, `8716656` scaffold attempts | Failed first due to missing restore assets, then due to a malformed C# constraint literal; both corrected. |
| `b5ac1ae` [Chart schema scaffold](https://github.com/orgpilot-team/OrgPilot/actions/runs/48084579777) | Passed: Worker build, EF-generated migration, no pending model differences. |
| `e6b6917` [Web API contract](https://github.com/orgpilot-team/OrgPilot/actions/runs/48084822605) | Passed existing contract; product integration superseded. |
| `b1cedf2` [Web API contract](https://github.com/orgpilot-team/OrgPilot/actions/runs/48085176443) | Passed existing contract. |
| `b1cedf2` [Product integration](https://github.com/orgpilot-team/OrgPilot/actions/runs/48085176483) | In progress at checkpoint; new persistence tests and full regression are not certified. |

## Open work / safe handoff

- 7.1: exact web-v1 HTTP schema and frontend runtime validation are still outstanding.
- 7.2: shared library implemented; latest full integration and architecture review must pass.
- 7.3: Worker construction and storage implemented; verify PostgreSQL checks and complete Backend Output Validator verification and Publisher/read association of chart sets. Do not expose chart rows before validating lineage and current authorization.
- 7.4: manager/model intent admission, accepted question chart storage, scoped result validation and durable fence tests remain.
- 7.5: report/dashboard/workflow delivery and extensible organization hierarchy remain.
- 7.6: complete typed command/status surface with existing domain services and authorization/antiforgery tests.
- 7.7: generate and test web-v1 OpenAPI and TypeScript/runtime validator from actual serialization.
- 7.8: execute all exit-gate acceptance, security, architecture and skill-conformance checks. Do not mark Stage 7 complete or merge the draft PR on this evidence.

Tests were executed using repository GitHub Actions, not the user's local system or server. The applicable architecture, .NET, modern C#, EF Core, Docker build, ASP.NET Core, dependency injection, test and review skills informed implementation. No live model calls or Stage 8 work were performed.

## Follow-up checkpoint — bundle identity validation (2026-12-08)

Parent `bb925df`: the Web API contract workflow [48085522697](https://github.com/orgpilot-team/OrgPilot/actions/runs/48085522697) passed; [Product integration 48085522550](https://github.com/orgpilot-team/OrgPilot/actions/runs/48085522550) was in progress when inspected. No result is inferred for the latter.

This increment adds shared `ValidateBundle` and uses it before the Worker stores its immutable report chart set. In addition to the existing schema, policy, bounds and source identity checks, all point and target lineage must refer to the exact pinned evidence package and a query in that package. Invalid optional chart content is isolated by the existing savepoint. Six additional acceptance assertions cover evidence identity, query membership, immutable version binding, target lineage and exact persisted decimal/null round-trip. The checks are included in the existing chart acceptance entry point. CI on this increment is not yet certified.

This is a structural/provenance guard, not independent database verification of point values or a user authorization grant. Backend Output Validator integration, narrow scoped chart reads, Publisher association and independent point-to-persisted-query verification remain open in 7.3. Do not serve a chart solely because its structure or hash is valid. Continue with these before exposing report charts; then 7.4–7.8 as listed above. No new policy, database grant, migration, dependency, UI or formal Submission schema change. Relevant architecture, modern C#, EF Core and code review skill guidance was reviewed for the touched boundary.

## Follow-up checkpoint — scoped chart-set storage access (2026-12-08)

Parent `3bd8953`. Added the Worker-owned SQL-function-only migration `20261208150000_ScopedReportChartRead` and the Backend `IReportEvidencePort.ReadChartBundleAsync` adapter. Reuses the existing transaction-bound canonical report grant and exact manager, scope, result, evidence, snapshot and immutable version association; verifies stored UTF-8 hash in PostgreSQL. No table grant, browser route, model access or new authorization policy. PostgreSQL functions require SQL migrations under the established conventions; there is no EF entity/schema-model change. Five added integration assertions exercise absent bundle, exact stored bytes, wrong recipient/identifier, unbound call and restricted privileges.

This is an internal storage read only. Do not expose its bytes as a validated response. Next: independently validate each chart point against authorized persisted verified KPI/query values (including missing values, history and category coverage); apply bundle validation and failure isolation, and associate validated chart outcome with the exact immutable publication. Finish interactive chart path, product APIs and generated frontend contracts. CI on this increment is not yet observed. No paid model, UI or formal Submission changes.

## Follow-up checkpoint — independent report chart point verification (2026-12-08)

Parent `c78ac4b`: Web API contract [48086835667](https://github.com/orgpilot-team/OrgPilot/actions/runs/48086835667) passed; Product integration [48086835587](https://github.com/orgpilot-team/OrgPilot/actions/runs/48086835587) was in progress when inspected.

Added the Worker-owned SQL-function-only migration `20261208151000_VerifyScopedReportChartPoints`, scoped query adapter, and Backend report chart validation. The existing report grant binds the canonical report and chart bytes; a separate metric grant binds each registered verified query. The database compares the complete multiset of numeric values/categories (including null) at the pinned cutoff and policy window, checks the existing query receipt and registered definition, and returns only a boolean. Backend checks exact source identity, metadata, shape, ordering and query provenance, and isolates invalid charts. The current scheduled policy emits single-series line/bar charts without targets; other semantic shapes remain disabled for this path until an explicit compatible adapter is added. Seven new PostgreSQL-backed acceptance assertions cover exact values, changed values, null substitution, wrong window/grant, persisted bytes, recipient and failure isolation. The test uses a disposable privileged fixture to simulate corrupt storage; no application write grant is added.

This increment provides the independent Backend verifier, not yet the immutable Publisher association or product route. Next wire the verifier into scheduled and restated publication with durable chart-outcome association and preserve formal payload on optional chart failure; verify current product authorization on read. Continue 7.4–7.8 thereafter. No new table grants, dependency, paid model, UI or formal Submission changes. CI on this increment is not yet certified.

## Follow-up checkpoint — Publisher schema preparation (2026-12-08)

Parent `fbbe973`: [Web API contract 48089188301](https://github.com/orgpilot-team/OrgPilot/actions/runs/48089188301) completed successfully; [Product integration 48089186484](https://github.com/orgpilot-team/OrgPilot/actions/runs/48089186484) was in progress at inspection.

The next implementation increment uses nullable, paired exact validated chart-bundle bytes/hash on the Backend-owned immutable published-version record. The Worker remains the canonical chart producer; the publication projection holds only the chart subset/outcome accepted by Backend validation. Null on a legacy/unavailable chart section preserves the formal report. No published migration or formal schema is rewritten. The temporary `.github/workflows/published-chart-scaffold.yml` applies the proposed EF model only in a disposable GitHub Actions checkout, scaffolds the actual provider migration/snapshot and checks model drift. It does not change the application model in this commit or connect to a database. Retrieve the generated files, review that only two nullable columns and their check constraint are added, commit them together with the atomic publisher association and tests, and remove the temporary workflow. Do not mark 7.3 complete until those changes and CI pass.

## Follow-up checkpoint — atomic chart publication (2026-12-08)

Parent `016fe65`: [Product integration 48089685479](https://github.com/orgpilot-team/OrgPilot/actions/runs/48089685479) passed all three jobs; [Web API contract 48089685461](https://github.com/orgpilot-team/OrgPilot/actions/runs/48089685461) passed; [EF scaffold 48089668525](https://github.com/orgpilot-team/OrgPilot/actions/runs/48089668525) passed with no pending model changes.

Committed the actual generated `20261208150808_PublishedChartBundle` migration, designer, snapshot and model changes. Reviewed generated operations: only two nullable text columns and one paired-content/hash check constraint. Added PostgreSQL publication function overloads as supported provider-specific SQL, preserving old signatures. New Backend Publisher calls the existing independent verifier before publication; exact serialized chart bundle and hash are inserted atomically with the immutable original or corrected version. Optional chart failure leaves formal content intact. First publication wins; retries never modify chart content; no backfill of legacy versions. No new table privileges or UI/Submission changes. The disposable scaffold workflow is removed. Integration assertions cover original chart points and immutable restatements without charts. The new commit's CI is outstanding, and the product-facing version read remains to be wired in 7.5. Next inspect CI, then interactive charts (7.4), product API and session (7.5–7.6), generated contract (7.7), and full acceptance (7.8).

## Follow-up checkpoint — interactive chart evidence adapter (2026-12-08)

Parent `7f3ed68`: Web API contract [48093793455](https://github.com/orgpilot-team/OrgPilot/actions/runs/48093793455) passed; Product integration [48093793266](https://github.com/orgpilot-team/OrgPilot/actions/runs/48093793266) was in progress when inspected.

Added `QuestionChartProjection` for 7.4. It consumes the already schema-validated scoped answer rows, exact receipt identity, immutable answer version, pinned cutoff and registered definitions independently resolved by the caller. It constructs a bounded, single-measure line or category-bar spec with exact decimal/null values and both receipt and registered query lineage. It rejects mixed scopes/measures/definitions, missing source IDs, unsupported shapes/targets, duplicate categories and dates outside the authorized window. It never reads a database or calculates new business values. Seven model-independent acceptance assertions cover precision, null, query and scope identity, unsupported shape, cutoff, limits and unchanged formal QA schema. This adapter is not yet invoked in production. Durable intent admission, definition authorization, atomic persisted chart acceptance and authorized status delivery are still required, including negative fencing/retry integration tests. No formal schema or runtime protocol change in this increment.

## Follow-up checkpoint — integration compile repair (2026-12-08)

At `62053e6` the [Web API contract 48094227919](https://github.com/orgpilot-team/OrgPilot/actions/runs/48094227919) passed; [Product integration 48094227595](https://github.com/orgpilot-team/OrgPilot/actions/runs/48094227595), integration job 147576064296, failed during compilation of the Acceptance project with CS7036 in ReplayRestatementChainChecks: the fixture used the old ReportPublisher constructor. Updated that fixture to pass its actual ReportEvidenceService, preserving real database validation rather than mocking or disabling it. The new run must pass before 7.3 or the interactive adapter can be certified. No test was removed.

## Follow-up checkpoint — sealed interactive chart intent and schema preparation (2026-12-08)

Parent `67ce488` repairs the Acceptance constructor. This increment adds an optional manager-supplied ChartIntent, rejects unknown intent fields, pins the exact effective chart policy with the question context, and keeps prior no-intent context identity unchanged by omitting null properties. The typed runtime claim and input accept only this bounded intent and confirm equality; the SQL route is still subject to Backend scope and evidence validation. Existing question admission prevents a retry from changing the intent. Python and PostgreSQL acceptance assertions added for the context and retry identity. The temporary question chart scaffold workflow proposes nullable paired exact chart bundle/hash columns on the existing Backend-owned question_answers table, generates the provider migration in a disposable checkout, and checks model drift. No physical model change or claim/acceptance mutation is included until the generated migration is reviewed. Next retrieve scaffold files, use existing receipt/attempt fences to persist the optional accepted chart atomically and expose it only after current status authorization; add populated and unavailable chart tests, then proceed to product read and contract work. Model-proposed optional intent beyond explicit manager intent remains open. No paid model, Submission or UI changes.

## Follow-up checkpoint — durable interactive chart acceptance (2026-12-08)

Parent `e41d84c`; the prior repaired implementation `67ce488` passed [Product integration 48094940062](https://github.com/orgpilot-team/OrgPilot/actions/runs/48094940062) (all three jobs) and [Web API contract 48094940105](https://github.com/orgpilot-team/OrgPilot/actions/runs/48094940105). On `e41d84c`, [Web API contract 48095970097](https://github.com/orgpilot-team/OrgPilot/actions/runs/48095970097) and [EF scaffold 48095970748](https://github.com/orgpilot-team/OrgPilot/actions/runs/48095970748) passed; Product integration 48095970122 was still in progress at preparation.

The generated `20261208153836_QuestionChartBundle` migration, designer, model and snapshot add only two nullable columns and one paired hash/JSON constraint on the Backend-owned immutable accepted answer. A new fenced acceptance overload preserves the prior receipt/lease/history/terminal transition and atomically inserts a separate optional chart bundle. Its SQL helper compares the chart's complete point set and lineage to the accepted answer rows and pinned intent/policy, preserving the answer when a chart fails. The scoped status projection checks the stored bytes and row binding again, and Backend rechecks current access and validates the chart response. The Worker-owned SQL-only migration `20261208153900_VerifyScopedQuestionChartRows` checks each selected row against the actual registered query, pinned snapshot, verified receipt, measure and dimension under the existing metric grant; no table grants. Explicit manager chart requests are supported; current adapters handle one measure, line or category bar only, other shapes produce an explicit unavailable state. The model remains an untrusted query proposer; model-initiated optional ChartIntent beyond a manager request remains open. Formal QA is unchanged. Added acceptance assertions for a real two-point history, one-point fallback, immutable retry, unauthorized read and corrupted stored values. Removed the temporary scaffold workflow. New commit must pass CI before certification. Next complete the remaining model intent policy, product read/command/status APIs and shared wire contract.

CI recheck before advancing the branch: the core integration jobs in [push run 48095970122](https://github.com/orgpilot-team/OrgPilot/actions/runs/48095970122) and [PR run 48095983205](https://github.com/orgpilot-team/OrgPilot/actions/runs/48095983205) both completed successfully; push bootstrap-http also passed. Preview-gateway was still in progress in both runs after the core integration had finished; PR bootstrap-http was also reported in progress. Do not infer their success. Proceed with the chart acceptance increment after preserving these observed results, and require the complete current CI before closing the stage.
