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

## Open decisions

| Decision | Status | Decision location |
|---|---|---|
| Evaluation packaging: single image vs Compose | Resolved for evaluation: one image, one `docker run` | ADR-0021 |
| Ad-hoc Text-to-SQL contract | Resolved | ADR-0023 |
| Scheduler as .NET Console or Worker Service | Open | ADR-0018 |
| Python PostgreSQL driver | Open | This document |
| Langfuse managed or self-hosted | Development only; export disabled in Evaluation (closed network) | ADR-0020, ADR-0027 |
| OTLP/gRPC or OTLP/HTTP for backend services | Configuration decision | `06-deployment-and-operations.md` |
| Model and provider | Selected: `deepseek/deepseek-v4.1-flash-1017` | ADR-0022 |
| Model call timeout | Accepted: 30-second hard limit | ADR-0022 |
| Agent Job deadline allocation by workload | Open. The evaluation job deadline and processing-day cap are defined. | ADR-0019 |
| Model call retry count | Accepted, at most 2 retries with bounded backoff | ADR-0022 |
| Production dead-letter operations and reconciliation | Open. Evaluation uses persisted terminal failure and 2-second reconciliation. | ADR-0019 |
| Noninteractive Replay configuration | Dataset-independent authority and independent command verification are required. The command interpretation, validation, and confirmation mechanism remains open. Fixture-specific grants exist in the development implementation. | [Replay identity](04-security-and-trust.md#evaluation-replay-identity), [Issue #20](https://github.com/orgpilot-team/OrgPilot/issues/20) |
| Configuration Service and Semantic Registry communication | Open. Define how the Backend requests validation, controlled preview, and registration from the Worker-owned Registry and receives results across containers. | [Configuration Service](10-backend-api-components.md#configuration-service) |
| Management Center and Dashboard design gates | Organization Management interaction and renderer are open. React Flow is a candidate. Additional KPIs and detailed Unit and Team Dashboard visuals require approval. | [Management Center UI](09-web-application-components.md#management-center-ui), [Dashboard design](../../FRONTEND_DEVELOPMENT_STAGES.md#md-d023--role-based-dashboard-content) |
| Advanced Agentic Configuration and delegation | Final-stage consideration. The MVP boundary for advanced Agentic KPI and Organization Configuration remains open. Advanced delegation and revocation are post-MVP. | [ADR-0030](../adrs/0030-configure-organization-kpis-and-management-access.md#decision) |
| Model-call fallback | Resolved: valid deterministic output with no LLM narrative | ADR-0022 |
| LangGraph node boundaries | Open | This document |
| Retention and backup frequency | Open | ADR-0011 |
| RPO and RTO | Open | ADR-0011 |
| Frontend authentication product and protocol | Local prototype uses Keycloak and OpenID Connect. Production provider deployment remains open. | [Prototype login](../../verification/prototype-login.md) |
| Frontend credential and token storage | The local prototype uses a Backend session cookie. Production deployment and session policy remain open. | `04-security-and-trust.md` |
| Access Projection Matrix entries | Read projections temporarily approved for implementation and evaluation. Production projection details remain open. Configuration authority is accepted in ADR-0030. | [Access Projection Matrix](04-security-and-trust.md#access-projection-matrix) |
| Exact OpenAPI Presentation wire schema, artifact path, schema version, and compatibility policy | Open. Approval is required before production Presentation integration. | `17-chart-presentation-contract.md` |
| Initial chart-type allowlist | Open; arbitrary types forbidden | `17-chart-presentation-contract.md` |
| Chart series, point, label, and response limits | Open; silent truncation forbidden | `17-chart-presentation-contract.md` |
| Approved numeric display contract for chart labels and tooltips | Open | `17-chart-presentation-contract.md` |
| Presentation response validation and chart failure isolation | Open. Specify which validation failures reject the response and which make an individual chart unavailable. | `17-chart-presentation-contract.md` |
| Frontend measurement profile and numeric performance budgets | Partially resolved. The approved default is 30 scheduled redraws per second per chart during motion for the two luminous Classic Mode sales charts. The product-wide measurement profile and numeric budgets remain open. | `07-quality-attributes.md`, `18-ux-and-design-system.md` |
| Accessibility conformance target | Deferred for this stage. Practical accessibility requirements remain mandatory. The project currently makes no formal WCAG compliance claim. | `18-ux-and-design-system.md` |
| Design System tokens and detailed component specifications | Partially resolved. The existing baseline has approval within the scope recorded in Doc 18. Further token extensions and specifications for future component families remain open. | `18-ux-and-design-system.md` |
| Production Workflow Control Room renderer | Open. Evaluate the renderer for Backend-supplied workflow state. The Design System Lab uses React Flow for its current specimen. | `09-web-application-components.md`, ADR-0029 |
| Supported desktop viewport matrix | Open. The desktop-only scope is approved. The product-wide viewport matrix remains open. | `07-quality-attributes.md`, `18-ux-and-design-system.md` |
| Modern renderer, hardware profile, asset format, and activation policy | Deferred until Classic is complete | ADR-0029 |
| Combined Text and Document Request Orchestration | Open. Joint Frontend and Backend architecture review is required before production integration. | [ISSUE-V3-12](#combined-text-and-document-request-orchestration) |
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

## Decision rules

- An open decision does not stop work that does not depend on its value.
- Documentation states the boundary without selecting an unapproved value.
- A configuration decision remains configurable until approval selects one value.
- ADR-0011 is `Accepted` for the evaluation profile; production retention, backup, audit access, restore, RPO, and RTO remain open.
- The authoritative implementation contract is `docs/15-implementation-contract.md` (ADR-0025); DDD model is `docs/16-domain-model.md` (ADR-0024).
