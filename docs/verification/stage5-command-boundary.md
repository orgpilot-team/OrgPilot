# Stage 5 command boundary, audit trail and archive evidence

Verification date: 2026-12-01. Scope: Backend Stage 5, the trusted request and evidence boundary.

## What changed

Stage 5 previously proved the read path only. Manager and configuration commands still ran through a
parallel `EvaluationAuthority` that inspected the grant itself, the replay principal carried no scope or
purpose, the Audit Service named in the component map did not exist, and the protected archive was
reachable from the acceptance harness but not from the Backend evidence path. This change closes those
four gaps.

| Area | Before | After |
|---|---|---|
| Command authorization | `EvaluationAuthority` checked actor, kind and resource directly | `AccessPolicy.AuthorizeCommand` decides from the pinned organization; `CommandAuthorizationService` is the only boundary |
| Configuration authority | Parallel authority inside the scripted path | `CommandAuthorizationService.AuthorityFor` derives a narrow authority from an authorized grant |
| Replay principal | Hardcoded `evaluation-scheduler`, no scope, no purpose | Service identity with an explicit `replay-control` scope and `operate-replay` purpose, enforced as route claims |
| Audit | No Audit Service; receipts only | `AuditService` with normalization, redaction, trace correlation and an append-only table |
| Archive evidence | Port existed, Backend never used it | `ArchiveEvidenceService` reads only the pinned reference set of the caller's snapshot |

## Provisional evaluation command authorization

The evaluation path checks the pinned organization and the trusted provisional command profile.

| Command | Senior Manager | Unit Manager | Team Supervisor |
|---|---|---|---|
| Own manager priority | allowed | denied (not their resource) | denied |
| Organization revision | allowed at organization scope | denied | denied |
| KPI threshold in own unit | allowed | allowed | denied |
| KPI threshold in another unit | denied | denied | denied |

A command also requires a current policy version, a non-empty scope and resource, a resource identifier
within the length bound, and a verified principal mapped to a manager. Every decision, allowed or
refused, persists a command receipt and an audit event with a trace identifier.

## Product MVP command authorization

The authorized Senior Manager is the configuration writer for KPI definitions and thresholds,
organization changes, and manager priorities. Unit Managers and Team Supervisors retain their read
permissions. The trusted evaluation path can still exercise its provisional grants. Delegation and
revocation are Post-MVP. [Product policy](../Analytics/adrs/0030-configure-organization-kpis-and-management-access.md)

The Release build and 91 focused checks passed against fresh PostgreSQL 18. The configuration
integration fixture exercised organization revision, senior-manager priority, and the provisional
unit threshold change through the live scripted service. Each candidate activated on D+1 and
recorded a correlated audit event. Product authorization denied the Unit Manager's threshold
change and allowed the same scoped request only through the trusted evaluation policy.
The evaluation acceptance evidence is under `test-results/orgpilot-matrix-check-6cc65dfffc4d/`.

## Verification

Release and Debug solution builds passed with zero warnings and zero errors. The Backend API started
against the local database with the full new dependency graph and returned `Healthy` from
`/health/ready`. The account and replay endpoint groups return 404 on that instance because both are
opt-in by configuration and neither was enabled there; that is the designed behaviour, not a failure.

| Check | Command | Result |
|---|---|---|
| Migration reconciliation | `--check-migrations` | Passed 20, failed 0 |
| Command authorization and audit redaction | `--check-command-authorization` | Passed 22, failed 0 |
| Audit trail append-only and redaction | `--check-audit-trail` | Passed 4, failed 0 |
| Manager identity and dashboard context | `--check-manager-identity` | Passed 12, failed 0 |
| Daily analytics rules | `--check-daily-analytics-rules` | Passed 30, failed 0 |
| Account provisioning | `--check-account-provisioning` | Passed 4, failed 0 |

The command check covers the positive and negative case for each row of the matrix, a stale policy
version, a missing principal, an unmapped login, an over-long resource, and the derived authority
refusing a different actor, kind or resource. The audit check writes through the application role,
reads the rows back as an administrator, then proves the application role cannot select, update or
delete them.

## Migration reconciliation

Two report-read migrations, `20261201091100_ScopedInternalReportRead` and
`20261201091300_ScopedReportWorkflowReferences`, sat on disk without ever being applied. They create the
`SECURITY DEFINER` functions that gate scoped report reads, so every report read would have failed with a
missing function. The cause was mechanical: only the BackgroundWorker migrator covers
`DailyAnalyticsDbContext`, and only the BackendApi migrator covers `AccessDbContext`, so running one left
the other's migrations unapplied with no signal.

`--check-migrations` closes that gap. It resolves all six contexts from the same registration helpers the
hosts use, so it cannot drift from how migrations are actually applied, then compares the migrations
compiled into the solution against each context's applied set in both directions. It also confirms every
declared history table exists and is non-empty.

The check was verified against the original defect rather than assumed to work: deleting the
`ScopedReportWorkflowReferences` row from `foundation.__DailyAnalyticsMigrationsHistory` made it fail and
name that exact migration. The row was restored and the check passed again.

## Database

Two migrations were applied to the local `orgpilot` database and recorded in
`foundation.__AccessMigrationsHistory`:

- `20261201100000_CommandReceipts` creates `scoped_evidence.command_receipts` with row-level security
  enabled and forced, and a read policy bound to a transaction-scoped grant.
- `20261201101000_AuditEvents` creates `scoped_evidence.audit_events` with row-level security enabled
  and forced, insert-only for the application role, and no select, update or delete grant.

`orgpilot_auditor` was not granted select on the audit table: that role does not exist in the
provisioning scripts, and audit access is an open production decision. Adding a grant to a role that
does not exist would have failed the migration on a fresh database.

## Follow-up verification

The replay command boundary now authorizes against the trusted organization already pinned by the
replay coordinator. The command receipt uses that organization's version. A read projection need
not exist before the command creates the day's configuration candidate.

The command service writes the audit event for both authorized and refused decisions. Each event
uses the receipt's trace. The archive path resolves an approved named reference through a
transaction-bound grant. The API role executes that lookup and has no access to the snapshot
payload column.

The ad-hoc query validator accepts combined typed filters and date comparisons on approved views.
The history projection can now answer approved scoped date-range reads without creating
unregistered aggregates.

The Release build passed. On fresh PostgreSQL 18, both migration chains and repeated Backend
migrations passed. The focused run passed 84 checks across extended evidence, migration
reconciliation, command authorization, identity, account provisioning, and audit. The real
scripted organization command persisted its candidate, activated it on D+1, and correlated its
receipt with the audit event. The API role resolved an approved archived file and was denied
direct snapshot-payload access. Evidence is under
`test-results/orgpilot-matrix-check-1cb8a2192543/`.

## Reference coverage follow-up

- The scoped fixture covered 5 of 16 supplied reference questions. Q03, Q06, Q10, Q11 and Q13
  have scenario-specific receipts. The date-range filter has a focused history check. The remaining
  semantic coverage and full scenario verification are scheduled for [Stage 8](../BACKEND_DEVELOPMENT_STAGES.md#8-full-replay-acceptance-and-evaluation-deployment).
- Q12 and Q16 need a lead-source or acquisition-cost dimension that the KPI dictionary does not define.
  This is a data-contract gap for the KPI dictionary owner, not a Backend defect.

## Still open in Stage 5
- The production access matrix remains temporarily approved; `ISSUE-V3-01` is open.
- The production session contract is open.
- The evaluation command grants remain provisional until after Stage 8.
