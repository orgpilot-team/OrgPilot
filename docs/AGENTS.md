# DIDRAH documentation governance

Read the [repository instructions](../AGENTS.md) and the instructions for each affected path. Use this policy for work in `docs/` and for project documentation changes in other directories. Apply the authority for the subject of the change.

## Directory ownership

### Protected project reference dataset

Treat [`docs/arka_dataset/`](arka_dataset/) as strictly read-only. This rule applies to every file and subdirectory. There are no exceptions.

- Read, inspect, query, and analyze the dataset as necessary.
- Do not create, edit, delete, rename, or move files or directories in this tree. This rule includes CSV, JSON, SQL, Markdown, and schema files.
- Do not reformat, normalize, or correct the supplied data or contracts.
- Put transformed data, generated files, caches, temporary files, and processing outputs outside this tree.

### Architecture documentation

Use [`docs/Analytics/`](Analytics/) only for architecture. This includes architecture specifications, ADRs, Structurizr and C4 models, architecture-level contracts, domain and security architecture, component responsibilities and boundaries, architecture validation and export procedures, and their generated artifacts.

Keep feature implementation plans, roadmaps, task lists, progress reports, general test reports, temporary analysis, feature functional specifications, and screenshots or other UI review evidence unrelated to architecture outside this directory. Follow the [Structurizr guide](Analytics/README.md) for generation and Git rules.

### Backend verification

Use [`docs/verification/`](verification/) for Backend stage and implementation verification, including replay, KPI parity, test results, and recorded limitations. Preserve the existing evidence. Keep Frontend validation and approvals in their existing owning documents.

Verify the physical database schema against the applicable migrations and checked-in persistence models. The [PostgreSQL ERD](Analytics/ERD.pgerd) is an optional reference; its reconciliation or maintenance is not a development completion or acceptance criterion.

## Ownership inventory

| Document or collection | Owns | Does not own |
|---|---|---|
| [DIDRAH demonstration](../DEMO_RUNBOOK.md) | Local startup, rehearsal steps, measured results and recovery limits. | Production approval or full acceptance evidence. |
| [Root README](../README.md) | Project entry points, repository navigation, and setup. | New requirements, detailed contracts, or test evidence. |
| [Product setup](PRODUCT_SETUP.md) | Chronological initial product setup, operational steps, implementation status, and identified setup gaps. | Architecture decisions, new authorization rules, or evaluation replay procedures. |
| [Repository instructions](../AGENTS.md) | Repository work rules and links to scoped instructions. | Detailed architecture or feature rules. |
| [WebApp instructions](../src/WebApp/AGENTS.md) | Frontend work rules, component workflow referral, and approval gates. | Backend permissions, wire contracts, or project-wide policy. |
| [Coding conventions](CODING_CONVENTIONS.md) | Development standards and completion checks. | Business rules or stage results. |
| [Frontend development stages](FRONTEND_DEVELOPMENT_STAGES.md) | Frontend delivery order, gates, progress, approval and validation records, and Frontend-owned Management Dashboard design decisions. | Architecture decisions, wire formats, or shared UX rules. |
| [Management Dashboard Frontend–Backend coordination](MANAGEMENT_DASHBOARD.md) | The project lead owns product scope, functional decisions, and acceptance. Frontend owns the manager experience. Backend owns data delivery, authorization, and integration feasibility. Both developers maintain the shared data, scope, delivery, integration, and acceptance requirements. | Frontend design decisions, layout, component or chart implementation, stage progress, shared UX policy, architecture rules, role grants, API fields, or KPI definitions. |
| [Workflow Control Room functional requirements](WORKFLOW_CONTROL_ROOM.md) | Approved workflow behavior, stage populations and data needs, evaluation policy, shared read requirements and acceptance, and the reference cases that support them. The project lead owns product decisions. Frontend and Backend maintain the shared requirements. | Reference KPI definitions, access grants, exact API fields, architecture decisions, visual design, or delivery progress. |
| [Backend development stages](BACKEND_DEVELOPMENT_STAGES.md) | Backend-owned delivery order, gates, progress, and evidence links. | Architecture decisions, exact contracts, or Frontend delivery. |
| [PostgreSQL ERD](Analytics/ERD.pgerd) | Optional Backend-owned reference diagram of the physical schema. | Logical domain rules or tables outside the stated scope. |
| [Structurizr workflow guide](Analytics/README.md) | Architecture model validation, link checks, and export procedures. | Architecture decisions or model definitions. |
| [Structurizr workspace](Analytics/workspace.dsl) | Intended C4 structure, relationships, views, scenarios, deployment, and layout. | Wire fields, delivery progress, or unapproved decisions. |
| [01 Purpose and scope](Analytics/docs/01-purpose-and-scope.md) | Project scope and active architecture sources. | Detailed feature behavior or delivery status. |
| [02 Architecture overview](Analytics/docs/02-architecture-overview.md) | System summary and technology map. | Independent technology decisions or exact process contracts. |
| [03 Data and processing](Analytics/docs/03-data-and-processing.md) | Intake, normalization, snapshots, and parity boundaries. | Physical table definitions or changes to reference KPI definitions. |
| [04 Security and trust](Analytics/docs/04-security-and-trust.md) | Identity, authorization, access projection, trust, and scope isolation. | Mock permissions, product wire fields, or UX. |
| [05 Runtime flows](Analytics/docs/05-runtime-flows.md) | Cross-component sequences, handoffs, and failure paths. | Wire fields or implementation history. |
| [06 Deployment and operations](Analytics/docs/06-deployment-and-operations.md) | Deployment profiles, operating constraints, and infrastructure boundaries. | Local run results or unapproved production policies. |
| [07 Quality attributes](Analytics/docs/07-quality-attributes.md) | System quality requirements and acceptance coverage. | Verification results or unapproved thresholds. |
| [08 Risks and open issues](Analytics/docs/08-risks-and-open-issues.md) | Risks and decision ownership, status, and scope. | Approval of a proposal or a second copy of an accepted rule. |
| [09 Web Application components](Analytics/docs/09-web-application-components.md) | Frontend-owned features, routes, Shell, shared modules, and integration boundaries. | Authorization grants, precise wire fields, or visual policy. |
| [10 Backend API components](Analytics/docs/10-backend-api-components.md) | Backend-owned API responsibilities, state boundaries, and delivery. | User interface composition or exact wire fields. |
| [11 Background Worker components](Analytics/docs/11-background-worker-components.md) | Backend-owned deterministic Worker responsibilities. | Publication, manager authorization, or model calls. |
| [12 Scheduler and Replay components](Analytics/docs/12-scheduler-replay-components.md) | Backend-owned replay orchestration and Acceptance Test Harness. | Worker execution ownership or test results. |
| [13 Agent Runtime components](Analytics/docs/13-agent-runtime-components.md) | Agent Runtime graph, jobs, conversation, and model gateway. | Authoritative values, access rules, validation, or publication. |
| [14 Stores and contracts](Analytics/docs/14-stores-and-contracts.md) | Store and contract access, mutability, and storage boundaries. | Copies of external schemas or physical table catalogs. |
| [15 Implementation contract](Analytics/docs/15-implementation-contract.md) | Accepted evaluation requirements and TA clarifications under [ADR-0025](Analytics/adrs/0025-implementation-contract-authority.md). | Product HTTP fields or implementation results. |
| [16 Domain model](Analytics/docs/16-domain-model.md) | Domain invariants, bounded contexts, logical ownership, and shared job semantics. | Physical table catalogs or Frontend domain logic. |
| [17 Chart presentation contract](Analytics/docs/17-chart-presentation-contract.md) | Shared Frontend and Backend rules for chart semantics, value sources, lineage, construction, and mapping. | Exact HTTP fields, renderer options, or submission shape. |
| [18 UX and Design System](Analytics/docs/18-ux-and-design-system.md) | Frontend-owned visual and interaction rules. The linked code gives exact rendering values. | Permissions, wire contracts, or stage approval history. |
| [ADRs](Analytics/adrs/) | Decisions, rationale, status, approved scope, and supersession. | Stage progress or verification results. |
| [Backend verification](verification/) | Backend-owned records of checks, versions, inputs, results, and limits. | Frontend or general project verification, or durable rules. |
| [Protected dataset](arka_dataset/), including its [guide](arka_dataset/README_FA.md) | Supplied data, chronology, configuration, and reference definitions. | Production permissions or operating policy. |
| [Brief schema](arka_dataset/output_contract/brief_schema.json) and [QA schema](arka_dataset/output_contract/qa_answer_schema.json) | Exact field shape of the formal submission. | Product HTTP or presentation contracts. |
| Approved versioned Backend OpenAPI, when available | Backend-owned product HTTP requests, responses, and compatibility rules. | Chart semantics, UI behavior, or submission fields. |
| Future approved functional specifications | Feature behavior, manager tasks, data needs, team responsibilities, and acceptance criteria. Frontend and Backend jointly maintain shared feature specifications. | Architecture decisions, role grants, API field definitions, or shared UX rules. |
| [Historical and external references](../tmp/) | Original brief, TA source material, earlier plans, and historical exports. | Current architecture or accepted requirements where later decisions apply. |
| [Generated architecture artifacts](Analytics/README.md#mermaid-generation) | Derived views and local workspace state. | Architecture source definitions or decisions. |

## Document changes and decisions

1. Identify the subject, its canonical owner, and the decision status. Use the applicable accepted ADR and specification for the architecture, Doc 15 for accepted TA evaluation requirements, and the submission schemas for field shape.
2. Identify the minimum set of affected files. Update the owning document. Update another document only if the change affects its own responsibility. Use direct section links in place of copied requirements. Preserve terminology, identifiers, formatting, and historical evidence. Keep unrelated cleanup and rewriting outside a focused change.
3. Respect Frontend, Backend, and shared ownership. Obtain the applicable approval before modifying documentation that another developer owns.
4. Mark proposed requirements and open or deferred decisions clearly. Record cross-cutting open decisions in Doc 08. Obtain authorization before recording an approved requirement or decision. Record approved architecture decisions in an ADR or an explicit amendment. Link superseded decisions to their replacements and preserve the history.
5. Report conflicts with the sources and affected scope. Refer conflicts between authoritative sources to the applicable owners for a decision. Obtain approval before changing an approved rule. Do not invent requirements, permissions, architecture decisions, or API contracts.
6. Use code, migrations, and deployment configuration to verify current implementation. Report differences from accepted architecture. Use roadmaps for delivery progress and approvals. Link dated evidence and record its scope and limits. Add new results or dated corrections separately. Do not change prior results to reflect later work.
7. Update the Structurizr DSL when an approved change affects its model or views. Follow the Structurizr guide to validate the model, links, and exports. Regenerate outputs from active sources and keep ignored workspace files and caches out of commits. For approved product wire changes, update Backend OpenAPI and regenerate the consumer types.
8. Apply only authorized changes. Update this inventory when an authored document is added, removed, renamed, or assigned a new responsibility, or when a contract becomes authoritative.
9. Check affected links, paths, anchors, and references. Use the path spelling recorded in Git. Review the Git diff and report the modified files, reasons, affected responsibilities, and unresolved issues.
