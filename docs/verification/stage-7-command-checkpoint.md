# Stage 7.6 command implementation checkpoint

Prior Stage 7.5 commit 3e8180d0a51b546368547a1e32244bbe0a8bf018 passed all four jobs: Product integration 48300546151 and Web API contract 48300546467.

The existing Minimal API question, document, decision review, task update and signal routes reuse their application services. This increment strengthens the question admission/status assignment fence and adds real OIDC-cookie HTTP rejection cases on the isolated first-install environment, including cross-session antiforgery and unknown job references. The existing deterministic acceptance harness exercises authorized durable question/document results, repeated acceptance, revisions and cross-manager isolation with no paid model.

No command grants are expanded. ADR-0030 describes own report priorities and scoped Target/Warn for each manager, whereas current product command authorization admits only senior managers and the replay policy is distinct. Implementing those write contracts requires an explicit scoped product authorization design, separation from advanced KPI definition edits, and a trusted effective-day rule. The existing approved configuration service D+1 activation must not be bypassed. Positive HTTP lifecycle cases with a real analytical projection and configuration write operations are not certified by the fresh-install negative fixture. Final acceptance remains open.


## HTTP remediation

Commit 7c2c13a39e651e599b196b8dbcf6a930b2177c6a: account-contract, integration and preview-gateway passed; bootstrap-http failed at its first authenticated question denial (run 48303385406, job 148301316117). The loopback fixture did not configure the submission input/output directories required by question service dependency resolution. Supply real contract schemas and isolated output, and report expected/actual HTTP status without raw bodies. The test now exercises positive question admission and status, exact retry, conflicting reuse, pending conversation isolation and anonymous/unbound denial using the genuine bootstrap manager and a synthetic, data-free scoped projection in disposable CI. It deliberately never executes a model or fabricates a validated answer. Positive HTTP document/decision lifecycle with published KPI/report data and scoped configuration writes remain open. This increment is not acceptance until the new CI run succeeds.


## Command lifecycle HTTP verification increment

The baseline c1d02e110ddd70d65563654041960594fef7bf33 passed all four jobs (48309467311, 48309467277). Document deadline retries are already protected by `agent_jobs.enqueue_document`; no duplicate implementation was added. The isolated bootstrap fixture now configures a trusted server calendar and uses two explicitly synthetic eligible definitions and a scoped internal report without numbers. It tests genuine multipart upload, parse receipt, duplicate/conflicting upload, unsupported format, pending status, denial of early adoption/revision, manual proposal, exact revision review, task assignment, in-progress and execution transitions, future execution rejection, idempotency, and persisted revision counts. Synthetic parity metadata is solely a transport/lifecycle fixture, not evidence of real KPI correctness. No model call, published report, or production deployment is performed. Completed document acceptance/revision/adoption is still covered by deterministic component acceptance, not by this HTTP fixture. No configuration command privilege has been expanded. The new checks require CI confirmation.

## HTTP lifecycle result

Commit 673f8cefc9c96acf94b90394ffe39e5c15cdd3b6: integration and preview-gateway passed (run 48311697190); web contract passed (48311697753). Bootstrap HTTP job 148330259713 passed every document admission and manual decision lifecycle assertion, including exact retries, task execution and measurement start, but the final SQL database invariant failed to parse because single quotes were escaped inside a literal shell heredoc. Remove those backslashes without weakening any assertion. Full verification remains pending the rerun.

## Remaining independent command HTTP coverage

Extend the disposable fixture to cover the accepted edit/revise/reject decision flow (including stale revision, immutable receipts, repeat calls and rejection without tasks), and Close/Refer commands against selected synthetic canonical signal references. Assertions check exact decision history and disposition counts, not just HTTP status. The positive referral fixture has only the initial root manager and thus demonstrates an authorized same-scope recipient; subordinate and cross-scope cases remain covered by the separate authorization/domain harness. No real signal detection, model completion, or expanded product permissions are implied. CI confirmation is required before marking these checks passed.
