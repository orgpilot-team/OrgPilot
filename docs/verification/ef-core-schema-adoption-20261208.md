# EF Core schema adoption — 2026-12-08

## Scope and design

Apply the [coding convention](../CODING_CONVENTIONS.md#ef-core-modeling-and-migrations) to the existing PostgreSQL persistence model. Entity mappings, keys, foreign keys, check constraints, defaults and supported indexes are owned by their existing contexts. Cross-context references are key-only and excluded from migration ownership. SQL functions, RLS, privileges, triggers and locking protocols remain unchanged. The expression index on configuration candidate command prefixes remains SQL-managed because the provider cannot express its indexed expression directly. PostgreSQL-specific constraint behavior, including deferrability and historical NOT VALID constraints, is preserved by the original migrations.

The 58 previously unmodeled application tables are adopted using 11 metadata-only migrations. At commit `0ddfd5f`, all 78 historical migration source files (excluding snapshots) have identical Git blob IDs to the pre-refactor commit `4dcef20`. No table is recreated, no data migration is performed, and no migration history is reset.

## Executed evidence

- [Product integration, commit 0ddfd5f](https://github.com/orgpilot-team/OrgPilot/actions/runs/48008532805/job/147280544458): successful, fresh isolated PostgreSQL deployment.
- All nine contexts pass the pending model changes check. The PostgreSQL catalog check confirms ownership of 75 application tables, matching column names, types and nullability, and matching constraint and index names. This check does not claim semantic equivalence of every SQL expression.
- Migration reconciliation: 50 passed, 0 failed. Python Agent Runtime: 44 passed. Extended evidence: 145 passed. The remaining component and integration checks in that job passed.
- [Web API contract](https://github.com/orgpilot-team/OrgPilot/actions/runs/48008532890) and [bootstrap HTTP](https://github.com/orgpilot-team/OrgPilot/actions/runs/48008532805/job/147280544683): successful.
- [HTTPS preview gateway](https://github.com/orgpilot-team/OrgPilot/actions/runs/48008532805/job/147280544768): failed; remains the separately deferred exception. Its check is not disabled.

## Additional acceptance gate

The isolated upgrade check applies the original migrations in the same dependency order as the product migrators, seeds synthetic run/job/attempt/model-call rows, and upgrades to the exact adoption targets. It verifies all adoption migrations have no Up or Down operations, checks migration history, compares the seeded rows and PostgreSQL catalog before and after, and does not use the product database for its fixture. It uses a disposable database created by the GitHub-hosted integration workflow. The new check has not yet been executed at the time of recording this entry.

This verification does not certify Stage 6's remaining replay, model-independent end-to-end workflow or live-provider quality gates. The approved live-provider verification deferrals and the HTTPS exception remain in effect.

## Upgrade verification result — 2026-12-08

The [integration job at e4c510f](https://github.com/orgpilot-team/OrgPilot/actions/runs/48010359218/job/147286512135) passed all three new checks: all 11 metadata-only migrations applied to the historical schema, the existing synthetic run/job/attempt/model-call data remained unchanged, and the catalog (columns, constraints, indexes, functions, triggers, RLS and grants) was identical. All 50 migration reconciliation checks, 44 Python tests and 145 extended evidence checks passed again. Fresh installation and historical-schema upgrade are verified; HTTPS Preview Gateway remains the separately deferred failure.

## Later closure and deferred migration cleanup — 2026-12-08

The [final Stage 6 integration](https://github.com/orgpilot-team/OrgPilot/actions/runs/48064156702/job/147469668800) and [local HTTPS preview](https://github.com/orgpilot-team/OrgPilot/actions/runs/48064156702/job/147469668172) passed at `47d505e`. Earlier gateway failure records above describe their original runs. The project lead scheduled normalization of legacy handwritten schema DDL as a separate post-implementation optimization, after Backend and Frontend development and integration. Existing adoption migrations remain data-preserving and unchanged. See the [migration cleanup work package](../BACKEND_DEVELOPMENT_STAGES.md#legacy-migration-ddl-normalization-ef-core) for compatibility, security and verification gates; no historical migration rewrite has been performed.
