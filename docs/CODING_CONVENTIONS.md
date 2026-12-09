# Coding conventions

Apply these conventions to new code and use them when refactoring existing code. The accepted architecture, domain model, and implementation contracts in `Analytics/` remain authoritative for responsibilities and behavior.

## Repository and service directories

- Keep repository organization directories lowercase, such as `src`, `docs`, and `deploy`.
- Under `src`, use short PascalCase names for each top-level application or service directory, such as `BackendApi`, `AgentRuntime`, and `WebApp`. The repository already identifies the product, so source directories do not repeat the product prefix.
- Keep Docker Compose service identifiers, container names, and other deployment identifiers lowercase kebab-case, independently of source directory names.
- When renaming source directories, update solution references, Docker build paths, and documentation together.

## .NET naming

| Item | Convention | Example |
|---|---|---|
| Project and project directory | PascalCase; project and assembly names use the product namespace, directories use the short service name | `BackendApi/OrgPilot.BackendApi.csproj` |
| Internal directories and namespaces | PascalCase | `Modules/IdentityAccess`, `OrgPilot.BackendApi.Modules.IdentityAccess` |
| Source files and types | PascalCase; file name matches its primary type | `FoundationDbContext.cs` |
| Methods, properties, and public members | PascalCase | `ConfirmDecisionAsync` |
| Parameters and local variables | camelCase | `businessDate` |
| Private fields | camelCase with a leading underscore | `_repository` |
| Interfaces | PascalCase with an `I` prefix | `IBusinessClock` |
| Asynchronous methods | `Async` suffix when the method returns an awaitable | `StoreAsync` |

Keep project names aligned with their responsibilities: `OrgPilot.BackendApi`, `OrgPilot.BackgroundWorker`, `OrgPilot.SchedulerReplay`, and `OrgPilot.Foundation`.

Name application components, persistence objects, commands, configuration, logs, traces, and errors after the operations or data they represent. Development milestone numbers belong in the roadmap and verification records. A runtime workflow stage, such as an order picking step, can appear in code when it is part of the business model. Keep published migration IDs stable and use a compatibility migration when an existing database identifier must change.

### Backend module directories

Group backend code by its owning capability under `Modules/<Module>`. Keep small modules flat when the files are easy to find. Add directories when they clarify a responsibility. Common names are `Application` for use cases and their ports, `Domain` for business rules and types, `Endpoints` for HTTP adapters, `Persistence` for database adapters, and `Infrastructure` for other adapters or a small group of related adapters. Existing module namespaces can span these directories. Keep the dependency direction defined in the domain model.

Use domain-driven design to choose module boundaries. Apply tactical DDD where an acceptance-tested business invariant needs atomic enforcement across multiple mutation paths. Use simple domain values and application services for smaller rules. For example, starting a replay keeps idempotent plan creation and its scripted configuration changes within one application transaction boundary. [Domain-model scoping rule](Analytics/docs/16-domain-model.md#0-scoping-rule-read-first)

Put a module-owned EF Core context and its model snapshot and migrations under the module's `Persistence` and `Persistence/Migrations` directories, respectively. Put a context that spans multiple modules under the host's `Persistence/<Context>` with its own `Migrations` directory. Keep small entity mappings in the owning context and extract mapping files alongside it when they make the model easier to read. EF Core migration ownership follows the context and its transaction boundary. One context can own tables in several PostgreSQL schemas. When scaffolding, specify the owning context and its existing migrations output directory. Keep published migration IDs, CLR mappings, and history-table locations stable when moving files. Apply the Foundation and Backend API contexts before the Worker contexts through the existing migration commands. [Development migration setup](../README.md#backend-development-setup)

### EF Core modeling and migrations

#### Entity model and schema ownership

- Define application-owned relational tables through EF Core entity mappings in their owning `DbContext`. Use Fluent API (`OnModelCreating` or `IEntityTypeConfiguration<T>`) for table and column mappings, keys, relationships, indexes, defaults, and constraints wherever the provider supports them.
- Keep the EF Core model and Model Snapshot consistent with the managed database schema, including tables accessed by another runtime or through SQL functions. Mapping a table does not require using EF Core for every read or write.
- Use scaffolded EF Core migrations for supported schema changes. Do not use handwritten SQL as a substitute for supported entity mappings or migration operations.

#### PostgreSQL-specific SQL

- Use explicit SQL migrations for database functions, procedures, triggers, row-level security policies, grants, and other database-specific capabilities without a suitable EF Core equivalent. Preserve parameterized SQL and existing transaction, locking, and authorization boundaries where required by the architecture.
- Document any exception to model-managed schema definitions in the migration and its change review, identifying the unsupported capability, reason, ownership, and verification method. Convenience alone is not sufficient justification.

#### Existing schemas and verification

- Do not rewrite published migrations or reset migration history to introduce mappings for existing tables. Reconcile existing schemas through reviewed, data-preserving compatibility migrations and a matching Model Snapshot; do not recreate or drop existing tables merely to introduce EF Core mappings.
- Before accepting a persistence change, review generated migration operations, model snapshot changes, and any handwritten DDL. Verify that there are no unintended schema changes or pending model changes, and that both fresh database migration and upgrades from the affected existing schema succeed.
- Apply these checks in the relevant EF Core skill, code review, and automated CI verification. Record and review exceptions explicitly; a passing functional test does not waive the modeling requirements.

### Backend localization

Put human-facing text in `Modules/<Module>/Resources` with the owning feature. Keep a neutral `.resx` and companion culture files such as `.fa.resx` together with their resource marker. Use `IStringLocalizer<T>` at the API boundary, and use `Accept-Language` to select the response language. Preserve the feature's neutral fallback and add translations using the same keys. The internal replay API currently falls back to English and supports Persian. Domain rules, stable error codes, query results, and persisted replay state are culture independent. Product report and UI language requirements continue to follow the implementation contract.

### C# layout and readability

- Use four spaces per indentation level, one level per block, and a single space around binary operators and the lambda arrow. Remove trailing whitespace. Use one blank line between methods and between logical groups of statements. Keep the first and last lines inside a block adjacent to its braces.
- Put braces on their own lines. Give each `if`, `else`, loop, and other control-flow body braces, including a one-statement body. Start the body on a separate line. Use early exits to keep the normal path readable, and group compound conditions when grouping clarifies their meaning.
- Aim for lines of 120 characters or fewer. Break multiline conditions at logical operators. Break chains of multiple calls, such as LINQ, onto indented lines. Put the `?` and `:` branches of a long ternary on separate lines. Put each member of a multi-member object initializer on its own line.
- Keep methods focused and split a long method when its parts have distinct responsibilities that can be named clearly. Give each top-level class its own file. Closely related immutable records can share a file when they describe one contract.
- Keep `using` directives outside the namespace, alphabetize them with `System` first, and keep them together without blank groups. Remove unused imports. Use C# type keywords, such as `int` and `string`, for declarations and static member calls.
- Declare access explicitly for types and members where C# allows it, using the narrowest visibility their callers require. Define interfaces in the module that owns the contract. Put shared contracts in a shared project when they cross a process or module boundary.
- Write exception messages that identify the invalid input, missing dependency, or failed operation. Handle exceptions where the caller can recover or translate the failure. Use XML documentation for public contracts whose preconditions, effects, or failure behavior need explanation.

The repository [EditorConfig](../.editorconfig) supplies formatter settings for C# files. The line-length and readability guidance also applies during review. [Microsoft C# coding conventions](https://learn.microsoft.com/en-us/dotnet/csharp/programming-guide/inside-a-program/coding-conventions) and [IDE0011](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/style-rules/ide0011)

## Python naming

- Use short lowercase package and module names, with underscores where they improve readability, such as `model_gateway` and `job_runner.py`.
- Use PascalCase for classes and snake_case for functions, methods, parameters, and variables. Use UPPER_CASE for constants.
- The outer `AgentRuntime` service directory is a repository grouping, not an importable package name. Follow [PEP 8](https://peps.python.org/pep-0008/#package-and-module-names) for internal Python naming.

## React and TypeScript naming

- Keep internal feature and shared directories lowercase; use kebab-case for multiword feature names, such as `workflow-control`. Preserve conventional directories such as `src`, `features`, and `shared`.
- Use PascalCase for React component names and their component files, such as `ManagerDashboard.tsx`. Use camelCase for functions, variables, and custom hooks (for example, `useReport`).
- Keep the npm package name lowercase and use kebab-case for multiword package names, such as `orgpilot-web-app`. The outer `WebApp` service directory does not change that package name.

## General implementation rules

- Keep module ownership and dependencies aligned with the accepted domain model. Shared projects contain only genuinely shared contracts and infrastructure.
- Use nullable reference types and the centrally declared SDK, build settings, and package versions.
- Prefer clear names and small, focused implementations. Introduce abstractions when a real boundary or invariant requires them.
- Keep configuration and secrets outside source code. Commit environment examples only, never actual credentials.
- Preserve deterministic business time and pinned inputs. Do not use the host clock as business time.

## Completion criteria

The accepted architecture and applicable installed skills are the basis for design and implementation. Use them from the start of the work and verify conformance before closing it.

1. **Before design.** Read the relevant code, stage scope, accepted contracts, domain model, ADRs, and repository instructions. Identify the owning modules, existing callers, and invariants affected by the change. Read the skills applicable to the change in full and record the requirements they bring to the design.
2. **Before and during coding.** Design the change using that context, including the accepted Clean Architecture principles for ownership, separation of responsibilities, and dependency direction. Check the design against the applicable skill requirements before writing code, then follow those requirements throughout implementation. When a new constraint appears, revisit the affected design before proceeding with that part of the code.
3. **Before completion.** Build the affected components and verify behavior and acceptance criteria. Review the implemented structure against the accepted architecture and verify conformance to each applicable skill against the requirements recorded at the start. Record evidence for all three checks and resolve in-scope findings before closing the work.

**Passing tests alone is insufficient to mark a change, feature, or stage complete.** Keep completion open if behavior, architecture, or skill conformance fails or lacks evidence. Record the results in the change review or pull request and link the evidence from [backend development stages](BACKEND_DEVELOPMENT_STAGES.md) when closing a stage.
