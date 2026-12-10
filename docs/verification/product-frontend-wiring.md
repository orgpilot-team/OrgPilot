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
