# Product frontend wiring — integration checkpoint

Base: 1885a50a29308b19779717eb8ace5eeba283c4db (main, workflow integration accepted).

Keep the existing feature structure and UI design system; replace development adapters with authenticated, contract-validated product reads. Backend owns KPI computations, scope and snapshot fences. Never synthesize missing observations or widen access. Group dashboard reads by scope, not individual KPI HTTP fan-out. Use the existing workflow adapter and preserve its accepted regressions.

## Implementation submitted for CI

- Shared product HTTP transport, anti-forgery and response validation.
- Pinned scalar KPI catalog, batched dashboard histories/comparisons, historical date and scope selection, team-only workload, unit sales-target and real senior/unit/team adapters.
- Assistant report/version reads, bounded durable job status polling, manager-owned persistent question history, admission fence, existing document/decision flow and validated chart renderer.
- Initial setup inspection and confirmation, existing Home commands through product transport, management route and preview/confirm forms for organization, KPI, SQL and scoped preferences.
- Contract artifacts and new restricted SQL functions, contract/transport tests and isolated browser acceptance additions.

## Pending acceptance / known limits

The changes are not verified before CI. Do not equate wiring the main routes with closing every item of Stage 7. Check generated OpenAPI equality and TypeScript build first; fix failures in the minimum number of follow-up commits. Real browser and acceptance fixtures must verify senior/unit/team KPI values against independent sources, historical revisions, access denials, empty and unavailable states, actual report and question/document lifecycle and configuration preview/confirmation. No paid model calls or production deployment.

Some existing backend contracts do not expose all UI semantics: supporting populations, baselines, all threshold rules, freshness, non-scalar breakdowns, unbounded/custom historical periods, and shared additional-KPI visualization need further review. The scalar history read is bounded to 366 days and comparisons to 7/14/30 days. Missing values are not substituted. The assistant does not analyze a historical pin as if it were current; multi-turn context, rename/delete, complete report and document acceptance remain separate checks. Subsequent account provisioning and full visual acceptance of the setup/management forms remain open. No policy change for issue 28/30 and no change to the already accepted workflow data projection is included.

Keep this checklist open until the actual CI evidence and each outstanding item are reviewed. Do not merge a failing or incomplete draft.

## Follow-up after initial CI failure

The initial commit `8faa0d43` passed [Web API contract](https://github.com/orgpilot-team/OrgPilot/actions/runs/48592404875). [Product integration](https://github.com/orgpilot-team/OrgPilot/actions/runs/48592405039) failed before browser acceptance: both integration and preview-gateway encountered TS18047 (nullable revision morning), TS2769 and TS2345 (pie series missing from the line-chart type guard's input union). Bootstrap HTTP passed.

The follow-up batch addresses those compile errors, preserves pinned KPI definition/source-query/point identities through the dashboard adapters and evidence tables, validates history receipt identity, passes the already authorized registered-metric catalog to the Agent Runtime, and bounds question/document polling by a real five-minute deadline including in-flight requests. It adds polling regression checks and actual browser checks for rendered evidence across the three manager roles. These are implementation changes, not successful acceptance evidence yet. All earlier pending limits remain open until individually verified. No access policy, deployment, or paid model call is introduced.

## Second follow-up: additional KPI integration

The follow-up `174f1d42` passed both Web API contract runs. Both product integration runs stopped before browser acceptance on TS2345 at the document status polling callback; bootstrap HTTP passed. The new batch gives that callback the explicit generated document-status type, connects the existing paged additional-KPI endpoint for the selected scope and snapshot, separates product-native KPIs from the specialized trends, and limits the Senior opening trend selector to the six approved organization KPIs. It uses the existing chart renderer and verifies shared chart type, exact values and point lineage against the returned verified observations. The first implementation displays a 30-day observation window; a missing/invalid chart does not create values, and independently valid observations remain visible after semantic chart rejection. Manual visual approval, real native-KPI browser acceptance, historical assistant admission and the other original pending items remain open. No new permission, OpenAPI field, paid model call or deployment is introduced.


## Consolidated remaining implementation and acceptance batch

The preceding published commit `b0542a2d` passed both Web API contract runs and both product integration runs. The following changes were assembled together without publishing intermediate commits or starting intermediate CI.

- Dashboard: server-side pinned threshold/weekday-baseline assessment and independently reproduced delivery/CSAT populations, scoped catalog contract, missing observations, grouped scalar metrics and historical selection. Existing bounds (366 days of scalar history and supported 7/14/30 comparisons) remain explicit. No replacement of unavailable observations or expansion of evidence grants.
- Assistant: explicit historical snapshot admission alongside the current authorization fence, current and historical authorization checks, immutable conversation routing and resource preservation, persisted history, scoped report metadata/numbers and document admission. A change to organization authority invalidates a prior historical authority fence; no automatic current snapshot substitution.
- Management and setup: independent configuration access, explicit loading/retry, paged catalog handling, account provisioning through the existing separate administrator capability, and real preview/confirmation.
- Acceptance: independent SQLite calculations for current senior/unit/team scope and corrected senior date, actual historical dashboard selection, report publication through the real validated publisher, actual browser report read, question submission/history reload, document upload/pending status and management registration. Existing isolated controlled backend acceptance exercises validated multi-turn completion, publication/restatement, document analysis/revision/adoption and decision worklist; the preview browser has no paid runtime and does not claim pending jobs are completed.
- The first-install HTTP confirmation and recovery tests remain separate from the empty-install browser form check. No rename/delete semantics are invented without an approved policy/API. Native KPI visualization has the existing product adapter and contract coverage; separate manual visual approval remains required.

The consolidated batch requires final contract, build and integration CI. No claim of passing new tests is made before their actual results. Keep the PR draft and do not merge on a failing or incomplete acceptance record. No paid model calls, main-branch change, or production deployment.


## Consolidated CI correction

The published batch `0e099afd` passed both Web API contract workflows and both bootstrap HTTP jobs. Both integration jobs stopped at relational reconciliation because the existing `kpi.dashboard_support` table did not have an EF migration owner. Both HTTPS browser jobs passed real account provisioning, all twelve workflow stages, independent SQLite senior/unit/team and corrected historical values, scoped evidence rendering, historical question submission/history recovery, and authorized report publication/read. Both stopped at document admission: the test uploaded a TXT file while the approved Backend parser supports Markdown and CSV only.

This batch adds a data-preserving metadata-only migration and matching EF entity/model snapshot for the existing dashboard support table; its SQL functions, physical constraints and restricted grants are unchanged. The assistant now advertises and locally validates the supported formats, rejects empty/multiple/unsupported attachments explicitly, and still relies on server-side validation. Browser acceptance verifies unsupported-format rejection without job admission and uses Markdown for successful upload. The existing upgrade checks cover the table and restricted permissions. Management browser preview/confirmation and the remaining integration checks must run to completion before acceptance. No paid model calls or production deployment.


The HTTPS fixture now completes the historical registered question through its real lease and validated acceptance, and simulates document provider selections in a guarded GitHub-hosted acceptance executable using actual scoped inputs and the real candidate/model-call/acceptance functions. The document revision remains a separate job; its first adoption is allowed to create a pending review card without confirmation or execution. Product proposal deadlines are anchored to the immutable trusted job admission timestamp (not stale analytical cutoff); replay dates are unchanged. The fixture explicitly approves an independently certified KPI version for the decision criterion. All actual UI reads remain authenticated; no paid provider or product runtime mock is introduced. CI must still verify these new checks.


## Verified integration checkpoint — 2026-12-11

Commit `d5b771d9` passed all four workflows: [PR integration](https://github.com/orgpilot-team/OrgPilot/actions/runs/48728932218), [push integration](https://github.com/orgpilot-team/OrgPilot/actions/runs/48728925699), [PR contract](https://github.com/orgpilot-team/OrgPilot/actions/runs/48728932166), [push contract](https://github.com/orgpilot-team/OrgPilot/actions/runs/48728925478). All six integration jobs passed (two each of bootstrap HTTP, integration and preview gateway). The restricted Runtime login correction and current antiforgery session probe passed both browser runs, including exact HTTP 422 and no admitted job for unsupported files. The earlier failed probe lacked HTTP diagnostics; its precise cause is not established by the successful reruns alone.

Observed evidence: real identity provisioning; independent SQLite dashboard values across all three roles and historical correction; pinned Workflow aggregates and authorization; persisted historical question and independently verified answer; actual published report and foreign-recipient denial; document parse, guarded simulated provider selection, validated revision and explicit adoption into a pending worklist; native KPI preview and confirmation. Backend integration also verified actual native KPI calculation and scoped queries, migration reconciliation, original and restated publications for ten fixture recipients, and source/permission negative cases. The logged Workflow cohort midpoint difference (63.7 vs 63.8) is retained as an explicit reference precision observation, not silently normalized.

The next acceptance increment extends only the disposable browser test: explicit human review and scheduling by M01, limited assigned-task projection to M02, denied non-assignee update, recorded start via UI, explicit execution via authenticated API using the persisted server timestamp, and persisted senior measurement anchor. No product logic, privileges, schemas, or external execution are changed. This increment is pending CI; it does not certify decision-effect replay or full visual acceptance. No paid model calls. Remaining original open policy and visual gates, native KPI chart browser coverage, scope-transition and other management forms remain open; do not mark the entire frontend or Stage 8 complete.


## Decision handoff verified; management acceptance extension — 2026-12-11

Commit `75f98871` passed [PR integration](https://github.com/orgpilot-team/OrgPilot/actions/runs/48733152413), [push integration](https://github.com/orgpilot-team/OrgPilot/actions/runs/48733146339), [PR contract](https://github.com/orgpilot-team/OrgPilot/actions/runs/48733152374) and [push contract](https://github.com/orgpilot-team/OrgPilot/actions/runs/48733146256). Both real browser jobs verified explicit senior review, scheduling for M02 in U_SAL, refusal of non-assignee execution, limited subordinate task projection, denial to unrelated M07, persistent task start and authenticated manual execution, and the senior measurement anchor tied to the actual execution receipt. No automatic execution or effect estimate is inferred.

The next increment adds management acceptance only, using the existing product UI, scoped HTTPS API, independently calculated order count and the certified K_ORG_ONTIME definition. It checks SQL preview and denied subordinate access; ordered personal priority preview, ownership denial and explicit confirmation; threshold revision from 95/90/85 to 97/92/85, exact base, ownership denial and explicit confirmation. Both configuration candidates must specify D+1 and the active catalog/version must remain unchanged on D, before and after confirmation. The existing deterministic backend lifecycle tests remain the evidence for activation on D+1; the browser test does not advance the operational clock or claim to observe future activation. This batch is pending CI. No product schema, policy, permissions, production configuration or dataset changed; remaining native KPI chart, other management forms and manual visual gates stay open.
