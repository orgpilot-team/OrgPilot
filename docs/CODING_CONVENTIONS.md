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

1. **Before design.** Read the relevant code, stage scope, accepted contracts, domain model, ADRs, and repository instructions. Identify the owning modules, existing callers, and invariants affected by the change. Check the scope of every installed skill available in the repository, directory, and session. Read each applicable skill in full and record the requirements it brings to the design. Record `Not applicable` and a reason for every remaining skill.
2. **Before and during coding.** Design the change using that context, including the accepted Clean Architecture principles for ownership, separation of responsibilities, and dependency direction. Check the design against the applicable skill requirements before writing code, then follow those requirements throughout implementation. When a new constraint appears, revisit the affected design before proceeding with that part of the code.
3. **Before completion.** Build the affected components and verify behavior and acceptance criteria. Review the implemented structure against the accepted architecture and verify conformance to each applicable skill against the requirements recorded at the start. Record evidence for all three checks and resolve in-scope findings before closing the work.

**Passing tests alone is insufficient to mark a change, feature, or stage complete.** Keep completion open if behavior, architecture, or skill conformance fails or lacks evidence. Record the results in the change review or pull request and link the evidence from [backend development stages](BACKEND_DEVELOPMENT_STAGES.md) when closing a stage.
