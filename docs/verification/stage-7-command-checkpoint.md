# Stage 7.6 command implementation checkpoint

Prior Stage 7.5 commit 3e8180d0a51b546368547a1e32244bbe0a8bf018 passed all four jobs: Product integration 48300546151 and Web API contract 48300546467.

The existing Minimal API question, document, decision review, task update and signal routes reuse their application services. This increment strengthens the question admission/status assignment fence and adds real OIDC-cookie HTTP rejection cases on the isolated first-install environment, including cross-session antiforgery and unknown job references. The existing deterministic acceptance harness exercises authorized durable question/document results, repeated acceptance, revisions and cross-manager isolation with no paid model.

No command grants are expanded. ADR-0030 describes own report priorities and scoped Target/Warn for each manager, whereas current product command authorization admits only senior managers and the replay policy is distinct. Implementing those write contracts requires an explicit scoped product authorization design, separation from advanced KPI definition edits, and a trusted effective-day rule. The existing approved configuration service D+1 activation must not be bypassed. Positive HTTP lifecycle cases with a real analytical projection and configuration write operations are not certified by the fresh-install negative fixture. Final acceptance remains open.


## HTTP remediation

Commit 7c2c13a39e651e599b196b8dbcf6a930b2177c6a: account-contract, integration and preview-gateway passed; bootstrap-http failed at its first authenticated question denial (run 48303385406, job 148301316117). The loopback fixture did not configure the submission input/output directories required by question service dependency resolution. Supply real contract schemas and isolated output, and report expected/actual HTTP status without raw bodies. The test now exercises positive question admission and status, exact retry, conflicting reuse, pending conversation isolation and anonymous/unbound denial using the genuine bootstrap manager and a synthetic, data-free scoped projection in disposable CI. It deliberately never executes a model or fabricates a validated answer. Positive HTTP document/decision lifecycle with published KPI/report data and scoped configuration writes remain open. This increment is not acceptance until the new CI run succeeds.
