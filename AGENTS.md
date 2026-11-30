# OrgPilot repository instructions

- Follow Coding conventions when introducing or changing code. Start with its [design, implementation, and completion workflow](docs/CODING_CONVENTIONS.md#completion-criteria).
- Follow the accepted [implementation contract](docs/Analytics/docs/15-implementation-contract.md), [domain model](docs/Analytics/docs/16-domain-model.md), and applicable ADRs for architecture and behavior.
- Follow the scope and completion criteria of the current [backend development stage](docs/BACKEND_DEVELOPMENT_STAGES.md). Do not turn an open architecture decision into an accepted one through implementation.
- Read [documentation governance](docs/AGENTS.md) before you add, change, move, rename, or remove project documentation in any directory.
- Use the [PostgreSQL ERD](docs/Analytics/ERD.pgerd) for an overview of database tables and relationships. Open it in the pgAdmin ERD Tool. Use the applicable migrations to verify the schema.

## Frontend work

- Before work in `src/WebApp`, read the [frontend instructions](src/WebApp/AGENTS.md). Apply them to WebApp work.
- For component design, implementation, or validation in WebApp, use the [DIDRAH component workflow](.agents/skills/didrah-component-workflow/SKILL.md).
