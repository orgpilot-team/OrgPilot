# Risks and open issues

The active risk and decision record is this document together with the ADR Status sections. An open issue does not change an accepted decision. A proposed value must not be recorded as `Accepted`.

## Architecture risks

| Risk | Boundary owner | Required control |
|---|---|---|
| SQLite and PostgreSQL KPI results differ | Scheduler and Replay Runner | Parity check in Acceptance Test Harness and Parity Receipt |
| Scoped query leaks rows or columns | Backend API security boundary | Query Gateway controls and negative leakage tests |
| Agent Runtime reads unrestricted business data | Backend API and PostgreSQL boundary | Restricted role and Evidence Service path |
| Source content or an upload injects instructions | Document and agent boundary | Enforce the [untrusted-content boundary](04-security-and-trust.md#prompt-injection-protection) in the Backend |
| A lost wake-up loses accepted work | Backend API and Agent Runtime | PostgreSQL durable job and reconciliation |
| Compromised internal service impersonates another | Trusted internal deployment | Accepted residual MVP risk; separate service authentication deferred; preserve private network and existing data/operation boundaries ([Doc 04](04-security-and-trust.md#internal-service-trust-mvp)) |
| Model latency or cost exceeds the evaluation limit | Agent Runtime and Model Gateway | Bounded calls, 30-second timeout, 2 retries, cost receipt, and two-run acceptance tests |
| A data-quality issue becomes a business signal | Background Worker | Separate issue and signal contracts |
| Output is schema-valid but semantically incomplete | Backend API | Output Validator and evidence checks |
| Export escapes `OUTPUT_DIR` or leaves a partial file | Backend API | Path containment and atomic rename |
| Telemetry exposes restricted information | All instrumented services | Data minimization and telemetry leakage tests |
| Observability failure stops core work | Runtime operations | Optional fail-open collector and Langfuse path |
| Browser cache exposes data after an identity or scope change | Web Application and Backend API security boundary | Scope-keyed cache, invalidation, request cancellation, stale-response rejection, and leakage tests |
| Unsafe report, label, tooltip, or assistant content executes in the browser | Web Application | Text-first rendering, fixed local renderers, runtime validation, length limits, and production security headers |
| Frontend wire types drift from Backend responses | Backend API and Web Application | Versioned OpenAPI authority, generated TypeScript types, runtime validation, and contract-drift checks |
| An unsupported or oversized chart changes or hides validated content | Backend API and Web Application | Finite allowlist, accepted limits, explicit unavailable state, and visualization failure isolation |
| UI framework defaults replace OrgPilot identity or weaken RTL and accessibility | Web Application | Central Design System, semantic tokens, RTL tests, accessibility gates, and UX review |
| Deferred Modern code increases Classic load or creates a hardware dependency | Web Application | No first-release Three.js dependency, lazy loading, visibility-aware rendering, resource disposal, and complete Classic fallback |
| Hardcoded behavior fails on hidden data | All deterministic services | Contract-driven processing and hidden-data tests |
| Replay reads future data | Scheduler and Replay Runner | Pinned cutoff and ordered replay tests |
| Retention or restore evidence is incomplete | Operations | ADR-0011 accepted for evaluation; production retention open |

### Post-implementation risk verification

Revisit these pending checks during integrated validation after the Backend and Frontend implementations are in place.

- **Sales target access.** The current policy requires the Unit Manager's scope to be `U_SAL`. Validate the approved `SalesTarget` access rules with a dataset whose sales unit has a different identifier. Check both the sales manager's access and denial for managers outside the authorized scope. [Access policy](../../../src/BackendApi/Modules/IdentityAccess/Application/AccessPolicy.cs)
- **Replay command grants.** The optional development profile pins the script hash and grants for `IN01`, `IN05`, and `IN06` on days 62, 75, and 78. During full replay acceptance with a different dataset, verify rejection of a profile whose script hash differs and check how replay handles commands without applicable grants. [Development profile](../../../deploy/replay-command-grants.json) · [Replay profile loading](../../../src/BackendApi/Modules/RunControl/Infrastructure/ReplayDataset.cs) · [Grant matching](../../../src/BackendApi/Modules/RunControl/Application/ScriptedConfiguration.cs)
- **Classic Mode loading.** The current `@xyflow/react` imports are reachable through the development-only Design System Lab. Inspect the production build and the network requests for Classic routes to determine whether the library and its stylesheet appear in the build output or load during normal Classic navigation. [Dependency declaration](../../../src/WebApp/package.json) · [Lab route registration](../../../src/WebApp/src/app/AppRouter.tsx) · [Workflow specimen](../../../src/WebApp/src/app/design-system-lab/WorkflowSpecimen.tsx) · [Workflow node](../../../src/WebApp/src/shared/visualization/workflow/WorkflowNode.tsx)

## Open decisions

| Decision | Status | Decision location and evidence |
|---|---|---|
| Evaluation packaging: single image vs Compose | Resolved for evaluation: one image, one `docker run` | ADR-0021 |
| Ad-hoc Text-to-SQL contract | Resolved | ADR-0023 |
| Decision confirmer and evidence of execution (`ISSUE-V3-05`) | MVP policy accepted 2026-12-05. Implementation and end-to-end verification remain pending. | [ADR-0010 amendment](../adrs/0010-require-human-decision-control.md#decision-authority-and-execution-follow-up) |
| Final authority and ownership effects for signal close and referral | Open. Review delegation, eligible referral recipients and when ownership may transfer. Stage 6 uses the interim policy and can proceed while this review is open. | [ADR-0010 interim policy](../adrs/0010-require-human-decision-control.md#interim-signal-disposition-policy-2026-12-06) · [Stage 6 exit gate](../../BACKEND_DEVELOPMENT_STAGES.md#6-bounded-agent-runtime-decisions-publication-and-submission) |
| Scheduler as .NET Console or Worker Service | Resolved in the current implementation. The Scheduler is a .NET console executable using the Generic Host. `--check` performs a readiness check and exits, and `--replay FIRST_DROP LAST_DROP` runs the requested range and exits. With no arguments it waits for shutdown after the readiness check. The formal process choice remains open in ADR-0018. | [ADR-0018](../adrs/0018-adopt-modular-monolith-and-compose-runtime.md#open-decisions), [Scheduler project](../../../src/SchedulerReplay/OrgPilot.SchedulerReplay.csproj), [Scheduler entry point](../../../src/SchedulerReplay/Program.cs) |
| Python PostgreSQL driver | Open | This document |
| Langfuse managed or self-hosted | Development only; export disabled in Evaluation (closed network) | ADR-0020, ADR-0027 |
| OTLP/gRPC or OTLP/HTTP for backend services | Resolved as the current default. Trace export is opt-in. When enabled without a protocol override, `AddOtlpExporter()` uses the OpenTelemetry .NET 1.21.0 gRPC default on .NET 10. The example environment and Compose point to port `4317`. The protocol remains configurable per deployment. | [Optional observability profile](06-deployment-and-operations.md#optional-observability-profile), [Exporter setup](../../../src/Foundation/Observability/FoundationObservability.cs), [Environment example](../../../.env.example), [Compose](../../../compose.yaml), [SDK default](https://github.com/open-telemetry/opentelemetry-dotnet/blob/core-1.21.0/src/OpenTelemetry.Exporter.OpenTelemetryProtocol/OtlpExporterOptions.cs) |
| Model and provider | Selected: `deepseek/deepseek-v4.1-flash-1017` | ADR-0022 |
| Model call timeout | Accepted: 30-second hard limit | ADR-0022 |
| Agent Job deadline allocation by workload | Open. The evaluation job deadline and processing-day cap are defined. | ADR-0019 |
| Model call retry count | Accepted, at most 2 retries with bounded backoff | ADR-0022 |
| Production dead-letter operations and reconciliation | Open. Evaluation uses persisted terminal failure and 2-second reconciliation. | ADR-0019 |
| Noninteractive Replay configuration | Dataset-independent authority and independent command verification are required. The command interpretation, validation, and confirmation mechanism remains open. Fixture-specific grants exist in the development implementation. | [Replay identity](04-security-and-trust.md#evaluation-replay-identity), [Issue #20](https://github.com/orgpilot-team/OrgPilot/issues/20) |
| Configuration Service and Semantic Registry communication | Resolved for the implemented Replay path. `ConfigurationService` calls `ConfigurationValidator` in the Backend process. The validator calls `IKpiVersionCatalog`, which the Backend binds to `PostgreSqlKpiCatalog`. The cross-container contract for validation, controlled preview, and registration with the Worker-owned Semantic Registry remains open. | [Configuration Service boundary](10-backend-api-components.md#configuration-service), [Replay caller](../../../src/BackendApi/Modules/RunControl/Application/ScriptedConfiguration.cs), [Service](../../../src/BackendApi/Modules/Configuration/Application/ConfigurationService.cs), [Validator](../../../src/BackendApi/Modules/Configuration/Application/ConfigurationValidator.cs), [Backend catalog binding](../../../src/BackendApi/Program.cs) |
| First-install organization and Senior Manager bootstrap | Backend implementation and targeted empty-install acceptance passed (2026-12-03). The first Account Administrator has a one-time bootstrap capability; the initial organization and separate Senior Manager are established without analytical snapshots. Provider recovery and restricted grants passed. The Web setup form now exists and separate HTTP bootstrap plus authenticated account provisioning checks pass. Full empty-install Web recovery/visual acceptance, production calendar/publication and session deployment remain open. [Verification](../../verification/first-install-20261203.md) | [ADR-0030 first-install amendment](../adrs/0030-configure-organization-kpis-and-management-access.md#first-install-bootstrap-amendment-2026-12-03), [Product setup](../../PRODUCT_SETUP.md#5-create-the-initial-organization-and-senior-manager), [Delivery plan](../../BACKEND_DEVELOPMENT_STAGES.md#first-install-bootstrap-delivery) |
| Local HTTPS preview gateway and protected interactive preview | Deferred by the project lead (2026-12-03); diagnose in a local environment. The local gateway passed the OIDC challenge and browser redirect but failed at the subsequent browser request; the exact cause is unconfirmed (local TLS trust is a hypothesis). The external protected preview separately failed authentication-challenge verification and no link was published. Keep both failures visible; do not bypass authentication or TLS. This does not block the scoped Backend first-install PR review. | [Local gateway failure](https://github.com/orgpilot-team/OrgPilot/actions/runs/47096281598/job/144218229522), [External preview failure](https://github.com/orgpilot-team/OrgPilot/actions/runs/47084696732), [Verification](../../verification/first-install-20261203.md) |
| Management Center design gate | Open. Organization Management interaction and renderer are open. React Flow is a candidate. | [Management Center UI](09-web-application-components.md#management-center-ui) |
| Senior Dashboard design gate (`MD-D02.3-A`) | Resolved. The Senior Dashboard design is approved. The organization-scope Dashboard renders the Senior composition with development fixtures when mock analytics is enabled. Production data delivery remains open. | [Dashboard design approval](../../FRONTEND_DEVELOPMENT_STAGES.md#md-d023--role-based-dashboard-content), [Dashboard page](../../../src/WebApp/src/features/dashboard/DashboardPage.tsx), [Senior Dashboard](../../../src/WebApp/src/features/dashboard/senior/SeniorDashboard.tsx) |
| Additional KPI and detailed Unit and Team Dashboard visuals | Partially resolved. The delivered Unit and Team compositions and Team Workload have project-lead manual acceptance for the development-fixture scope. Additional KPI visuals and deferred visual refinements still require separate approval; production data integration remains open. | [Dashboard delivery and approval record](../../FRONTEND_DEVELOPMENT_STAGES.md#dashboard-delivery-and-approval-record-2026-12-03), [Dashboard design](../../FRONTEND_DEVELOPMENT_STAGES.md#md-d023--role-based-dashboard-content) |
| Dynamic organizational levels and Dashboard Session contract | D06 defines the configurable hierarchy and limits the MVP to the three default levels and Dashboard compositions. Stage 7 delivered `managedLevelId` and `presentationClassification` as optional Session fields. The three current managedScopeType-based compositions passed live-session integration; Frontend use of the optional classification and expanded hierarchy verification remain open. | [ADR-0030 Stage 7 amendment](../adrs/0030-configure-organization-kpis-and-management-access.md#stage-7-mvp-amendment-2026-12-08) · [Stage 7 acceptance](../../verification/stage-7-frontend-handoff.md#final-acceptance--2026-12-09) · [Issue #30](https://github.com/orgpilot-team/OrgPilot/issues/30) |
| Advanced Agentic Configuration and delegation | Final-stage consideration. The MVP boundary for advanced Agentic KPI and Organization Configuration remains open. Advanced delegation and revocation are post-MVP. | [ADR-0030](../adrs/0030-configure-organization-kpis-and-management-access.md#decision) |
| Model-call fallback | Resolved: preserve accepted authorized analysis and canonical facts; use deterministic rendering when Writer fails, under IB-39; same official schema | [ADR-0009](../adrs/0009-publish-manager-reports-independently.md), [ADR-0022](../adrs/0022-llm-provider-and-configuration.md) |
| Semantic and computational determinism | Approved 2026-12-03; exact full JSON equality no longer required. Semantic comparator implementation remains open. | [ADR-0026](../adrs/0026-deterministic-double-run-contract.md) |
| Rule-based cause analysis without LLM | Deferred; not required for Stage 6 | [Issue #39](https://github.com/orgpilot-team/OrgPilot/issues/39) |
| Scoped Insight Brief architecture, contracts, persistence, hybrid validation, durable graph and partial failure (IB-01–IB-31, IB-33, IB-35, IB-36, IB-39) | Accepted through 2026-12-04; implementation/verification pending; IB-32, IB-34, IB-37 and IB-38 remain open | [ADR-0031](../adrs/0031-scoped-insight-brief-and-report-generation.md) |
| LangGraph node boundaries | Report graph, internal review/correction and durable dependency design accepted (IB-36); detailed non-report graphs remain open | [ADR-0031](../adrs/0031-scoped-insight-brief-and-report-generation.md) |
| Retention and backup frequency | Open | ADR-0011 |
| RPO and RTO | Open | ADR-0011 |
| Frontend authentication product and protocol | Stage 7 architecture accepted 2026-12-08 (D05): retain Keycloak, OpenID Connect Authorization Code with PKCE, Backend session and same-origin access. Prototype verified; production provider deployment remains open. | [Security and trust](04-security-and-trust.md#browser-session-and-scope-isolation) · [Prototype login](../../verification/prototype-login.md) |
| Frontend credential and token storage | Stage 7 architecture accepted (D05): retain secure HttpOnly Backend session, no stored provider tokens and antiforgery checks. Existing local defaults remain. Production session operational settings and Content Security Policy remain open. | [Security and trust](04-security-and-trust.md#browser-session-and-scope-isolation) · [Prototype HTTP contract](../../verification/prototype-login.md#exercise-the-http-contract) |
| Access Projection Matrix entries (`ISSUE-V3-01`) | Resolved for the temporarily approved evaluation read scope. `AccessPolicy` implements scoped `Metrics`, `WorkloadTotals`, Senior-only `Workflow`, Team Supervisor-only individual `Workload`, Sales Unit Manager `SalesTarget`, own-scope `ReportPackage`, and Senior-only `ArchiveReference`. Evaluation review and final production projections remain open. Configuration authority is accepted in ADR-0030. | [Access Projection Matrix](04-security-and-trust.md#access-projection-matrix), [Policy implementation](../../../src/BackendApi/Modules/IdentityAccess/Application/AccessPolicy.cs), [ADR-0030](../adrs/0030-configure-organization-kpis-and-management-access.md#decision) |
| Exact OpenAPI Presentation wire schema, artifact path, schema version, and compatibility policy | Stage 7 delivered the Backend-owned 42-operation `web-v1` OpenAPI artifact, generated TypeScript, and runtime validation under D02. Use a new major version for breaking changes. The retirement schedule for superseded versions remains open. | [Doc 17 §11–13](17-chart-presentation-contract.md#11-openapi-wire-contract-and-typescript-generation) · [Stage 7 acceptance](../../verification/stage-7-frontend-handoff.md#final-acceptance--2026-12-09) |
| Initial chart-type allowlist and report chart policy | Stage 7 delivered the initial versioned Backend chart policy under D03. The allowlist contains `line`, `bar`, `grouped_bar`, `stacked_bar`, and `donut`. Frontend renderer integration remains open. | [Doc 17 §12](17-chart-presentation-contract.md#12-chart-type-policy-structures-and-limits) |
| Chart series, point, label, and response limits | Stage 7 delivered bounded chart responses under the configurable policy. Enforce the applicable limits and return an explicit state when a chart exceeds them. Frontend integration remains open. | [Doc 17 §12](17-chart-presentation-contract.md#12-chart-type-policy-structures-and-limits) |
| Approved numeric display contract for chart labels and tooltips | Stage 7 delivered and verified lossless decimal strings and nullable chart points in `web-v1` under D07. Verify label and tooltip display during Frontend integration. | [Doc 17 §6](17-chart-presentation-contract.md#6-web-rendering-boundary) · [Stage 7 acceptance](../../verification/stage-7-frontend-handoff.md#final-acceptance--2026-12-09) |
| Presentation response validation and chart failure isolation | Stage 7 delivered schema-derived validators under D07. The validators reject invalid envelopes, content, or scope. They isolate an independently invalid chart and preserve valid content and charts. Verify the integrated UI behavior, including `ChartHost` renderer failure handling. | [Doc 17 §7](17-chart-presentation-contract.md#7-security-and-validation) · [Stage 7 acceptance](../../verification/stage-7-frontend-handoff.md#final-acceptance--2026-12-09) |
| Frontend measurement profile and numeric performance budgets | Partially resolved. The approved default is 30 scheduled redraws per second per chart during motion for the two luminous Classic Mode sales charts. The product-wide measurement profile and numeric budgets remain open. | `07-quality-attributes.md`, `18-ux-and-design-system.md` |
| Accessibility conformance target | Deferred for this stage. Practical accessibility requirements remain mandatory. The project currently makes no formal WCAG compliance claim. | `18-ux-and-design-system.md` |
| Design System tokens and detailed component specifications | Partially resolved. The existing baseline has approval within the scope recorded in Doc 18. Further token extensions and specifications for future component families remain open. | `18-ux-and-design-system.md` |
| Production Workflow Control Room renderer | Open. Evaluate the renderer for Backend-supplied workflow state. The Design System Lab uses React Flow for its current specimen. | `09-web-application-components.md`, ADR-0029 |
| Workflow Control Room production read and evaluation contract | The authorized versioned MVP aggregate read and twelve-stage historical browser scenarios passed model-independent integration. Outstanding Issue #46 policy/lifecycle matters remain subject to their existing decisions. The current Senior Manager Workflow grant covers aggregates. Record-level drill-down and its separate projection, authorization, and field allowlist are Post-MVP. | [Issue #46](https://github.com/orgpilot-team/OrgPilot/issues/46) · [Production dependencies](../../WORKFLOW_CONTROL_ROOM.md#6-production-dependencies-and-joint-acceptance) · [Post-MVP supporting records](../../WORKFLOW_CONTROL_ROOM.md#post-mvp-supporting-records) · [Access Projection Matrix](04-security-and-trust.md#access-projection-matrix) |
| Supported desktop viewport matrix | Open. The desktop-only scope is approved. The product-wide viewport matrix remains open. | `07-quality-attributes.md`, `18-ux-and-design-system.md` |
| Modern renderer, hardware profile, asset format, and activation policy | Deferred until Classic is complete | ADR-0029 |
| Combined Text and Document Request Orchestration | Open for the broader combined-request semantics. Existing scoped text and supported document admission/revision paths pass model-independent integration; that evidence does not settle combined text/multiple-attachment orchestration. | [ISSUE-V3-12](#combined-text-and-document-request-orchestration) |
| Multi-Manager Concurrency, Job Scheduling & Resource Control | Open | [ISSUE-V3-13](#issue-v3-13) |

### Combined Text and Document Request Orchestration

ISSUE-V3-12 came from the CA-D04 discussions. The project lead approved a single Chat Composer for text-only, file-only, and combined text and file submissions. The approval includes multiple attachments in the mock UX.

The Backend architecture defines separate question-answering and document parsing and analysis flows. Orchestration for combined requests remains open. [Question flow](05-runtime-flows.md#interactive-question-and-manager-decision-flow) · [Document flow](05-runtime-flows.md#document-decision-flow)

- Choice of a unified submission API contract or separate submission API contracts.
- Rules to classify and route text-only, file-only, and combined requests.
- Document validation and parsing prerequisites for combined requests.
- Dependencies between question-answering and document-analysis jobs.
- Transfer of validated document content into the Agent Runtime context.
- Correlation between conversations and jobs.
- Composition of the combined response.
- Handling of partial failures and recovery.
- Authorization, scope isolation, and idempotency for combined requests.
- Supported file formats, maximum attachment count, and size limits.

Production integration of combined requests requires a joint Frontend and Backend architecture review. Frontend mock UX may proceed while the production API contract remains open.

Q09 already has a trusted replay route that binds one previously parsed document to the manager, run, snapshot, and question. Its reference file has relative week labels without date boundaries or a sales definition.

**Provisional MVP scope, 2026-12-13.** A product question may reference one previously uploaded and validated document through its document-analysis job. Resolve it in the Document Processing Runner, seal the reference as a successful prerequisite, and recheck the reference before Runtime input and answer delivery. Keep broader orchestration open. After MVP delivery and evaluation, the operator can return the decision to review and close it once the retained scope is approved.

### Assistant calendar-week target comparison

The product week and matching target interval are provisionally approved for MVP under [ADR-0023](../adrs/0023-adhoc-text-to-sql-contract.md#product-current-week-target-comparison-amendment-approved-2026-12-12). Verify the trusted product date and applicable valid data cutoff, the registered period calculation and target, and result/query lineage. Distinguish missing target from missing or incomplete observations, genuine question ambiguity, denied access, and execution failure. After MVP delivery and evaluation, the operator can return the decision to review and close it once the retained policy and supported sources are approved.

<a id="issue-v3-13"></a>

### Multi-Manager Concurrency, Job Scheduling & Resource Control

ISSUE-V3-13 came from the CA-D05 discussions. The project lead approved one active Assistant submission per manager for the mock Frontend. While a submission is pending, the manager can switch conversations, create conversations, and edit drafts. The Frontend disables further submissions from that manager until the active submission reaches a terminal state.

The Frontend associates execution state with the conversation and job identifiers. The policy allows for future concurrent requests in different conversations. Keep durable Backend jobs independent of navigation away from the Assistant. The production Backend concurrency contract remains open.

In the reference scenario, six managers submit requests at the same time. The group has three Team Supervisors, two Unit Managers, and one Senior Manager. Each manager can submit an analytical question or upload multiple documents.

The existing PostgreSQL job architecture provides durable job storage, claims, leases, and scope isolation. Concurrent execution capacity and resource scheduling remain open. [Agent Job lifecycle](05-runtime-flows.md#agent-job-lifecycle-and-persistence)

#### Request admission and concurrency

- Active submission limits per manager.
- Concurrency limits per conversation.
- Global concurrency limits for Agent Runtime.
- Atomic Backend enforcement of admission limits across browser tabs, devices, and simultaneous requests.
- Future support for concurrent requests across different conversations.

#### Job scheduling

- Scheduling and queue order.
- Fair access to execution capacity and prevention of job starvation.
- Whether to assign priority by manager role.
- Scheduling interactions between morning brief jobs, interactive questions, document analysis, and revision jobs.
- Job isolation, lease recovery, and prevention of duplicate execution under concurrent load.

#### Document processing

- Independent concurrency limits for the Document Processing Runner.
- Workloads from uploads and parsing of multiple files.
- CPU, memory, storage, and disk I/O constraints.
- Effect of concurrent uploads and parsing on combined request processing. [ISSUE-V3-12](#combined-text-and-document-request-orchestration)

#### Resource management

- Backpressure and admission control.
- PostgreSQL connection and query capacity.
- Agent Runtime execution capacity.
- LLM API rate limits, token budgets, and cost controls across concurrent jobs.
- Configuration of concurrency limits based on measured deployment capacity.

Measure deployment capacity before setting numerical concurrency limits.

#### Execution lifecycle

- Recovery and discovery of active jobs after a manager navigates, refreshes the page, or reconnects.
- Authorized retrieval of job status.
- Rules for job cancellation.
- Retry, timeout, and partial failure behavior.
- Isolation of conversation context and response order.

#### Validation

- Simultaneous analytical questions from all six managers.
- Simultaneous uploads of multiple documents from all six managers.
- Mixed workloads with report jobs, interactive questions, and document analysis.
- Resource saturation and recovery from failures.
- Scope isolation across managers.
- Capacity testing in the evaluation environment with 4 CPU cores and 16 GB RAM. [Evaluation environment](15-implementation-contract.md#2-reference-machine-network-and-determinism)

### Insight Brief open design decisions

Accepted report decisions (IB-01–IB-31, IB-33, IB-35, IB-36, IB-39) are recorded in [ADR-0031](../adrs/0031-scoped-insight-brief-and-report-generation.md), [ADR-0019](../adrs/0019-use-postgresql-durable-agent-jobs-and-limited-runtime-access.md) (durable lifecycle) and [ADR-0009](../adrs/0009-publish-manager-reports-independently.md) (partial failure). Executable schemas, migrations, graph integration and verification remain implementation work. The four remaining decisions have tracked issues; initial required security/coverage/budget/prompt baselines are not deferred.

| ID | Open decision | Tracking |
|---|---|---|
| IB-32 | Exact analysis reuse matching and invalidation algorithm; conservative exact-match baseline required | [#44](https://github.com/orgpilot-team/OrgPilot/issues/44) (P3) |
| IB-34 | Selection and prioritization of signals for the single deep-analysis mode; reconcile required probable-cause coverage for report items and decision-card obligations with daily cost/time limits | [#41](https://github.com/orgpilot-team/OrgPilot/issues/41) (P2) |
| IB-37 | Internal budget allocation between Analyzer and Writer | [#42](https://github.com/orgpilot-team/OrgPilot/issues/42) (P2) |
| IB-38 | Prompt engineering, versioning and management | [#43](https://github.com/orgpilot-team/OrgPilot/issues/43) (P2) |

## Decision rules

- An open decision does not stop work that does not depend on its value.
- Documentation states the boundary without selecting an unapproved value.
- A configuration decision remains configurable until approval selects one value.
- ADR-0011 is `Accepted` for the evaluation profile; production retention, backup, audit access, restore, RPO, and RTO remain open.
- The authoritative implementation contract is `docs/15-implementation-contract.md` (ADR-0025); DDD model is `docs/16-domain-model.md` (ADR-0024).
