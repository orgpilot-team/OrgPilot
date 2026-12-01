# Internal evidence correlation

## Implemented behavior

The Worker writes a W3C `TraceId` on each new `report_evidence.internal_reports` row in the same transaction as the manager's candidate and evidence package. The row already identifies the manager, entity scope, organization version, report, and evidence. The trace is correlation metadata and does not enter deterministic IDs, the shared result hash, or the stored report JSON. The Worker preserves the active W3C trace or starts one when it has no W3C parent. This follows the [trace correlation rules](../Analytics/adrs/0020-use-opentelemetry-and-langfuse.md) and [independent manager persistence](durable-replay-design.md#independent-manager-report-persistence).

The first committed row keeps its trace. A retry that fills a missing row records the trace of the retry and leaves earlier rows intact. The PostgreSQL check requires a nonzero, 32-character lowercase hexadecimal trace for new writes. Historical rows retain their content and have a null trace because their original manager transaction trace is unknown. The existing Worker role owns the insert path. The migration adds no roles or permissions. Deploy it with the updated Worker because older Worker binaries omit the required trace on inserts.

The Worker warning and exception message contain the result reference and failure count. The authenticated evaluation replay status still uses the existing failure detail so the Scheduler can report the affected managers. The persisted trace column contains only the correlation ID.

## Verification on 2026-11-29

- Solution build succeeded with zero warnings and errors.
- An isolated PostgreSQL 18 database accepted the fresh migration chain, rollback of the correlation migration, and upgrade with an existing internal report. The historical row kept its evidence and a null trace. PostgreSQL rejected null, malformed, and all-zero trace IDs on new rows. The Worker retained insert access without update or delete, and the API could not read internal reports. The EF Core model matched its snapshot.
- The Acceptance Test Harness reported `Passed: 12, Failed: 0, Skipped: 0` for `--check-manager-report-persistence`. It forced a middle-manager failure, verified the first and last managers' traces, retried concurrently under a second trace, and verified that only the recovered manager recorded it. Repeating the write preserved all row versions and trace IDs. The exception message excluded the affected manager ID. The daily analytics rules check also passed.
- On the checked-in dataset, the day 91 snapshot passed SQLite/PostgreSQL parity for all 55 baseline KPI definitions. The Worker ran its existing `--build-report-evidence` command against that snapshot and wrote 11 internal manager reports. A PostgreSQL query confirmed that all 11 report and evidence rows had a valid trace matching the shared result from that operation. The logs are in `test-results/orgpilot-evidence-check-81fb9280e240/`.

## Architecture and skill review

- `architecture` and `code-review` guided the review of ownership, transaction boundaries, retries, and disclosure. Reporting owns its PostgreSQL write, the trace commits with the candidate and evidence, and the restricted replay failure retains its existing detail. The change adds no API or source of authority.
- `dotnet` and `modern-csharp` guided project selection and use of the project's .NET 10 toolchain. The change uses the existing diagnostics API and repository C# conventions.
- `entity-framework-core` guided the scoped transaction, model snapshot, and backwards-compatible migration. `run-tests` guided execution through the repository's console Acceptance Test Harness.
- `aspnet-core` and `microsoft-extensions` informed the review of the existing replay boundary and Worker log. The authentication pipeline, host configuration, and dependency registration required no edits.
- Not applicable: `web-api` covers controller work. `project-setup` covers solution scaffolding. `docker-build-strategies`, `docker-compose-patterns`, and `docker-project-foundations` cover container configuration. `test-anti-patterns` covers auditing existing tests. `langchain-build-agent`, `langfuse`, and `pydantic` cover model, telemetry-export, or Python work. `didrah-component-workflow`, `vercel-react-best-practices`, `web-design-guidelines`, and the other UI skills cover frontend work. The remaining session skills cover external research, artifacts, tool or account management, and interactive app use.

## Open decisions

The read projections have temporary approval for implementation and evaluation as of 2026-11-30. The dataset provides example entity assignments for the three manager levels. [Access Projection Matrix](../Analytics/docs/04-security-and-trust.md#access-projection-matrix) · [Dataset access fixture](../arka_dataset/org/access_matrix.csv)

The fixture supplies positive and negative test inputs, including `Q06` for company scope, `Q10` and `Q11` for individual workload, and `Q13` for a sibling team. The contract already specifies the `U_SAL` target for `Q03`. [Scripted questions](../arka_dataset/manager_inputs/scripted_inputs.json) · [Q03 implementation contract](../Analytics/docs/15-implementation-contract.md#9-scoped-monthly-target-q03)

Product identity, credential and session handling, trusted service identity, and the restricted PostgreSQL role for Agent Runtime remain open. The final grants for the three Stage 4 commands also remain open. The registered evaluation reads and their receipts are tracked in the [scoped evidence evaluation](scoped-evidence-evaluation.md). Production authorization, evidence delivery, and the product Audit Service remain pending.
