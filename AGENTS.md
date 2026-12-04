# OrgPilot repository instructions

- Follow Coding conventions when introducing or changing code. Start with its [design, implementation, and completion workflow](docs/CODING_CONVENTIONS.md#completion-criteria).
- Follow the accepted [implementation contract](docs/Analytics/docs/15-implementation-contract.md), [domain model](docs/Analytics/docs/16-domain-model.md), and applicable ADRs for architecture and behavior.
- Follow the scope and completion criteria of the current [backend development stage](docs/BACKEND_DEVELOPMENT_STAGES.md). Do not turn an open architecture decision into an accepted one through implementation.
- Read [documentation governance](docs/AGENTS.md) before you add, change, move, rename, or remove project documentation in any directory.
- For changes to durable jobs, leases, dependencies, checkpoint recovery, or Agent Runtime database permissions, use the [OrgPilot durable jobs skill](.agents/skills/orgpilot-durable-jobs/SKILL.md) with the applicable specialized skills.
- Use the applicable migrations and persistence models to verify the database schema. The [PostgreSQL ERD](docs/Analytics/ERD.pgerd) is optional reference material.

## Frontend work

- Before work in `src/WebApp`, read the [frontend instructions](src/WebApp/AGENTS.md). Apply them to WebApp work.
- For component design, implementation, or validation in WebApp, use the [DIDRAH component workflow](.agents/skills/didrah-component-workflow/SKILL.md).
