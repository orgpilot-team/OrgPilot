# Scoped evidence evaluation

## Scope and database design

The temporary `manager-read-projections-v1` policy implements the approved read matrix. The Worker publishes one immutable read projection per snapshot after persisting its daily analytics. It publishes registered KPI points without drill dimensions at the snapshot cutoff, cross-unit workflow summaries, aggregate capacity and open-work totals, direct-member open-work counts, and the two Q03 sales-target measures. It reuses pinned organization, task events, availability, registered KPI results, and the established revenue calculation. Workload rows contain the assigned member's identifier and count. Capacity is published only as an aggregate when the availability rows cover the active roster. Missing or invalid source data may leave a requested measure unavailable. [Read matrix](../Analytics/docs/04-security-and-trust.md#access-projection-matrix)

The Backend authorizes a fixed read against the trusted manager, pinned snapshot, approved purpose, and pinned organization. Its PostgreSQL adapter inserts a derived grant in the same transaction and selects a registered semantic view as `orgpilot_scoped_evidence_reader`. The grant is bound to that database session and transaction. A foreign key binds the grant to its projection and versions. The same `has_grant` predicate supplies the row check on all three projection tables under `FORCE ROW LEVEL SECURITY`. The reader has view access and cannot read or publish projection base rows or insert grants. The adapter rolls back the read transaction and persists the scoped receipt separately before returning a result. The receipt records the registered operation, snapshot and versions, outcome, result hash, and request trace ID.

New receipts retain the requested scope when it matches a unit or team in the pinned organization. A selected measure is retained when the authorized read returns data for it. Unknown scope text and unverified measure text are omitted. The receipt still records the refusal or unavailable outcome and its trace ID.

The internal service takes a verified login and trusted snapshot reference. The acceptance harness supplies the evaluation fixture at that boundary. The local prototype HTTP identity and session were verified separately. Production identity and session deployment, Agent Runtime access, final Stage 4 command grants, and write authorization remain open. This slice uses fixed registered reads. Model-generated SQL validation, broader semantic drill dimensions, and authorization for delivery of existing full internal reports require further work. [Prototype HTTP verification](prototype-login.md#verification-on-2026-11-30)

## Manager identity mapping

Configure the verified account-to-manager binding on the Backend. Each entry has an `Issuer`, a stable `Subject` from that issuer, and a `ManagerId` from the OrgPilot organization. Provider verification takes place before this lookup. Snapshot policy still determines the manager's role and row scope. Missing bindings deny access, and malformed or duplicate bindings fail at startup.

Example configuration with placeholder identities

```json
{
  "ManagerIdentity": {
    "Bindings": [
      {
        "Issuer": "https://evaluation.invalid",
        "Subject": "warehouse-demo",
        "ManagerId": "M07"
      }
    ]
  }
}
```

The standalone evaluation stores these bindings in server configuration. The HTTP prototype uses persisted bindings managed through the account-administration flow. The Scheduler continues to use its existing control identity. [Prototype login](prototype-login.md)

The solution build and all seven `--check-manager-identity` checks passed. The focused checks run the configured binding through the evidence service, verify the manager in the receipt, reject absent, unknown, or mismatched account identities, and reject duplicate bindings. They also verify that a mapped supervisor's corporate-wide request is denied by the pinned organization policy.

## Reproduction

Run the normal Backend API and Worker migrations against an isolated PostgreSQL database. After Backend API migration, run `deploy/postgresql/scoped-evidence-reader.sql` as the database administrator with `psql`. It provisions a non-login role and grants it to the Backend API role for explicit transaction-local use. Apply it separately when preparing an existing evaluation database. The Agent Runtime receives no grant from this script.

Seed the baseline KPI parity receipts using the checked-in dataset for report day 91. Run the Worker `--process-day` and `--build-report-evidence` paths for days 70 and 83, with cutoffs `2026-09-29` and `2026-10-12`. Use `--build-report-evidence` on the day-91 parity snapshot as well. Run the Acceptance Test Harness with `--check-scoped-evidence SALES_SNAPSHOT WORKLOAD_SNAPSHOT LATEST_SNAPSHOT` and the API and audit fixture connection strings. Q03 and Q10 use the exact scripted days. Q06, Q11, and Q13 exercise their policy denials with the corresponding fixture principals and resource scopes.

## Verification on 2026-11-30

- The .NET solution and the final Acceptance Test Harness build passed with zero warnings or errors. Fresh Backend and Worker migrations, repeated Backend migration, and repeated provisioning of the dedicated PostgreSQL 18 reader passed.
- The Worker published projections from the checked-in dataset for report days 70, 83, and 91. Repeating day 91 accepted the existing projection. All 55 baseline SQLite/PostgreSQL parity comparisons passed. The manager-report persistence and daily analytics regression suites passed 12 and 30 checks respectively.
- The scoped-evidence suite reported `Passed: 26, Failed: 0, Skipped: 0`. Q03 returned 4,726.8 million toman and 102.8% proportional attainment at the day-70 cutoff. Q10 returned counts `1, 1, 8, 0, 0` for the five direct warehouse members at the day-83 cutoff. Both matched independently computed SQLite expectations. Q06, Q11, and Q13 returned `refused_out_of_scope`. An authorized absent measure and an absent projection returned `data_unavailable`.
- The suite exercised all three manager levels, the Marketplace manager before and after activation, invalid policy and organization versions, Scheduler identity denial, and aggregate capacity without individual availability fields. PostgreSQL verified explicit role switching, `FORCE ROW LEVEL SECURITY`, view-only access, resource and purpose matching, absence of grant reuse on a pooled connection, isolation of overlapping sessions, and receipt correlation. Local verification output is under `test-results/orgpilot-matrix-check-446ec38533bb/`.
- The Release build and all seven manager-identity checks passed after receipt redaction. An isolated HTTP run signed in through Keycloak and exercised available, refused, and unavailable evidence requests through the Backend. A PostgreSQL check confirmed that the four resulting manager receipts kept verified identifiers and omitted unverified request text.
- The full PostgreSQL rerun reported `Passed: 28, Failed: 0, Skipped: 0`. The reference scenarios still passed, the receipt preserved the exact parent request trace ID, and the database confirmed redaction for unknown scopes and unverified measure text. Local verification output is under `test-results/orgpilot-matrix-check-160c16094695/`.

## Follow-up after evaluation

- [ ] Review `manager-read-projections-v1` against the evaluation results before approving a production policy. Confirm Q03/Q06/Q10/Q11/Q13, the published member identifier and workload counts, visibility after organization changes, missing-source behavior, and absence of cross-team or individual-data leakage. Record any projection or access mismatch by scenario. If changes are required, propose a new matrix version and repeat the positive and negative tests before changing the current grants.

## Architecture and skill review

- `architecture` and `code-review` guided separation of Worker projection construction, Backend policy decisions, and the database enforcement adapter. The derived grant is scoped to the read transaction. The application layer calls a query port, and the gateway accepts registered operations with bound parameters.
- Receipt field selection is performed at the application boundary using the pinned organization and authorized result. PostgreSQL keeps the existing insert-only receipt permissions.
- `entity-framework-core` guided the separate migration history and migration lifecycle. Raw PostgreSQL statements manage policies, the local role, and the transaction-bound grant. `modern-csharp` and `dotnet` guided implementation against the repository's .NET 10 toolchain.
- `aspnet-core` and `microsoft-extensions` guided registration of the internal service and separate connection pool while reviewing the existing Scheduler boundary. `run-tests` guided use of the existing console Acceptance Test Harness.
- The controller, project scaffolding, Docker configuration, frontend, model runtime, and test-audit skills apply to different work. This slice uses the existing project, the existing Docker environment for PostgreSQL verification, and the current application and test runners. The remaining session skills cover external research, artifacts, account or tool management, and interactive app use.
