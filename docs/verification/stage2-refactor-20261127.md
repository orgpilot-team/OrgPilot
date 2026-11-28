# Stage 2 refactor verification

Verified on 2026-11-27 for the supplied development dataset. The evaluated snapshot is `8d3d4cf2902c3a81deed4d5802c74948bf9b8dc6a2fb507af0b185fa48e967cc` for report day 91. Its 91 batches produced 223,558 deduplicated facts.

| Check | Evidence |
|---|---|
| Build and deployment | Solution build completed with zero warnings and errors. Both changed EF Core contexts reported no pending model changes. Compose validation and final image builds passed. Both dedicated migration containers exited 0. |
| Data migration | Rehearsed on an isolated restore of the previous database. `ConfigurationMetadata` and `RelationalStage2` applied to the development database. The original three snapshot IDs and their evidence survived. The new snapshot has 55 passing receipts, 55 query runs, and 6,002 typed result points. |
| Regression and parity | 91 development checks, all 55 baseline KPI comparisons, 16 focused SQL boundary cases, and six D+1 configuration checks passed. Fixture candidates and approvals rolled back. |
| Worker runtime | The Worker computed all 55 KPI results from the new day and replayed all 55 from prior snapshot `11911b19bb2444b950ca83c998159e75514607a6f3a4931c7f262487809b5264`. Persisted result identities matched. All eleven archive objects for the new snapshot verified against their hashes inside the Worker. |
| Release timing | Two passes took **47.260 s** and **45.323 s**, against a 300 s budget. The clone started without query results, so the first pass wrote them and the second checked repeatability. The result hash matched across both passes (`b22e726e2f1299056ccfce8234af5592fe09b59fb161b07cbcf9a6dbfbe3f859`). |

Timing used four shared logical CPUs, 14 GiB of combined container memory, no additional swap or GPU, and an internal Docker network. It covers Stage 2 processing with historical intake and parity already available. It uses local limits equivalent to the reference resource allowance. `K_WH_DAMAGE_BY_CAT_7D` took 2.466 s and 2.149 s, down from 51.271 s and 41.974 s in the prior run.

## Architecture and skills

The Stage 2 application service prepares and reloads pinned days for both Worker and acceptance. Its ports separate persistence and SQL execution from the application workflow. PostgreSQL stores fixed KPI and configuration fields, canonical source rows, snapshot-to-batch links, and result points in typed structures. Snapshot version metadata and variable configuration requests retain their document representation. Configuration approval and Worker calculation consume the KPI-owned eligibility contract. A read-only configuration-owned view exposes approved version references to the Worker. The database audit confirmed denied cross-module base-table reads and denied receipt insertion by the Worker role.

| Skills reviewed | Application in this change |
|---|---|
| `architecture`, `code-review` | Checked module ownership, application ports, archive and snapshot boundaries, immutable version history, and the product path separate from the SQLite oracle. |
| `entity-framework-core`, `modern-csharp`, `dotnet` | Checked typed mapping, keys and indexes, parameterized writes, transaction boundaries, async disposal, model snapshots, and a migrated-data replay. |
| `aspnet-core`, `microsoft-extensions` | Checked composition and lifetimes at the API and Worker entry points, scoped contexts, configuration selection, and runtime role separation. |
| `docker-compose-patterns`, `docker-build-strategies` | Verified migration ordering, shared archive, read-only input mount, optional acceptance service, and the resource limits in running containers. |
| `run-tests`, `test-anti-patterns` | Used the existing acceptance runner and independent boundary expectations. Tested missing data with a declared count, first writes, replay, and a previously accepted snapshot. |
| `project-setup`, `docker-project-foundations`, `web-api` | Outside this change. It uses the existing solution, container topology, and API style. |
| `pydantic`, `langchain-build-agent`, `langfuse` | Outside this change. Agent Runtime and model or evaluation telemetry integrations belong to later work. |
| `didrah-component-workflow`, `vercel-react-best-practices`, `web-design-guidelines`, session UI and website skills | Outside this change. There is no frontend deliverable. |
| Session documentation lookup, media, artifact authoring, Pages, application integrations, and skill administration skills | Outside this change. The repository contracts, existing code, and local executable evidence were the sources for this work. |

When a manifest supplies the original row count, partial late coverage retains the missing issue. For manifests without that count, valid observed rows provide arrival evidence under the supplied dataset convention.

Raw evidence is under `test-results/stage2-refactor-20261127/`. It includes `acceptance.log`, `dev-regression.log`, `worker-product-day.log`, `worker-replay-legacy.log`, `database-audit.log`, `archive-audit.log`, and `performance.log`. The migrations are forward data migrations. A pre-migration backup was retained locally for recovery.
