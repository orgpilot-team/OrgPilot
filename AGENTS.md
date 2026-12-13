# OrgPilot repository instructions

- Follow Coding conventions when introducing or changing code. Start with its [design, implementation, and completion workflow](docs/CODING_CONVENTIONS.md#completion-criteria).
- Follow the accepted [implementation contract](docs/Analytics/docs/15-implementation-contract.md), [domain model](docs/Analytics/docs/16-domain-model.md), and applicable ADRs for architecture and behavior.
- Follow the scope and completion criteria of the current [backend development stage](docs/BACKEND_DEVELOPMENT_STAGES.md). Do not turn an open architecture decision into an accepted one through implementation.
- Read [documentation governance](docs/AGENTS.md) before you add, change, move, rename, or remove project documentation in any directory.
- For changes to durable jobs, leases, dependencies, checkpoint recovery, or Agent Runtime database permissions, use the [OrgPilot durable jobs skill](.agents/skills/orgpilot-durable-jobs/SKILL.md) with the applicable specialized skills.
- Use the applicable migrations and persistence models to verify the database schema. The [PostgreSQL ERD](docs/Analytics/ERD.pgerd) is optional reference material.

## ECC development workflow

- Use the applicable installed ECC `orch-*` skill for standard and large development tasks. Keep simple tasks in the main thread. Reuse applicable findings and use only the workflow steps the task needs.
- Delegate only when specialist work or independent review is necessary. Use existing ECC specialist agent definitions with native Codex subagents. Prefer fresh subagents with short briefs that state the task, scope, and expected result.
- Use VS Code chat by default for plan review. Use ECC Plan Canvas when it helps with a complex plan or architecture review, or when the user requests it.
- Before planned implementation, get explicit human approval through VS Code chat or ECC Plan Canvas (Gate 1). Approval applies to the scope you presented. Get new approval for each material scope change. Assign one writer per approved path.
- Follow the DIDRAH architecture, accepted ADRs, project-specific skills, and coding conventions referenced in these instructions.
- Run applicable repository checks and get an independent review. Get separate approval before you commit.
- Do not create custom infrastructure when existing ECC or Codex capabilities are sufficient.

### Subagent Model Routing

- **Orchestrator.** Keep the primary model and reasoning effort that the user selected.
- **Default subagent.** Use `gpt-6-luna` with `medium` effort.
- **Simple tasks.** Use `gpt-6-luna` with `low` effort for bounded exploration, test execution, documentation, and straightforward operations.
- **Complex tasks.** Use `gpt-6.2-sol` with `medium` effort for complex implementation, planning, and independent code reviews.
- **Critical tasks.** Use `gpt-6.2-sol` with `high` effort for architectural decisions, security reviews, and high-risk technical problems.
- Select the model and effort for each task based on its complexity, uncertainty, and risk, independent of the agent role. Use a stronger model when the lower-cost model cannot meet the acceptance criteria.
- Pass `model` and `reasoning_effort` explicitly when you spawn native subagents. If a model or override is unavailable, report the limitation before you use an alternative.
- Prefer `fork_turns="none"` and give each subagent a short, self-contained task brief. Fork conversation history only when necessary.
- Use existing ECC specialist definitions and orchestration skills. Use only the subagents, discovery, context, and reviews that the task needs.

## Frontend work

- Before work in `src/WebApp`, read the [frontend instructions](src/WebApp/AGENTS.md). Apply them to WebApp work.
- For component design, implementation, or validation in WebApp, use the [DIDRAH component workflow](.agents/skills/didrah-component-workflow/SKILL.md).
