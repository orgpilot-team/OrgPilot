# 30. Configure organization, KPIs, and management access

Date: 2026-12-01

## Status

Accepted

## Decision

- Keep versioned organization data. An authorized Senior Manager can define subordinate management levels, units, teams, manager assignments, and each level's KPI visibility in Management Center. Effective organization structure drives calculation scope, aggregation, and escalation. New supported entities, levels, and KPI definitions are configuration data.
- Resolve each read at the Backend using the manager's assigned organizational scope and the KPI permissions of the applicable level. Preserve existing lower-manager read permissions. In the product MVP, only the authorized Senior Manager may change configuration, including KPI definitions, SQL, targets, thresholds, manager priorities, and organization structure. Add Senior Manager delegation and revocation of scoped configuration authority after the MVP.
- Add one Management Center feature with Organization Management and KPI Management pages. Reuse the Configuration Service for versioning, authority, workflow state, audit, and activation. Use the Semantic Registry for immutable KPI definitions and validation.
- Register product KPIs as validated read-only PostgreSQL SQL with approved data access, result shape, and execution limits. Remove the hard-coded baseline requirement from product registration and execution. Preserve SQLite parity for the evaluation profile and its reference definitions.
- Use one Backend configuration pipeline for manual entry, Assistant proposals, and replay commands. Deliver manual entry first and add Assistant proposals later. In the MVP, a valid submission from an authorized Senior Manager satisfies the approval policy in the same operation. Record the submitter and policy outcome and follow the applicable effective-date rules.
- Represent approval policy separately from the candidate and caller. A future policy can require a distinct authorized approver through the same candidate and activation flow. Record the policy version on the candidate and the acting approver when one is required. No MVP approval queue or policy editor is required.
- Preserve the three Dashboard compositions. Select a composition through explicit mapping from Managed Scope Type. Show newly registered, authorized KPIs in a dedicated section. Use the shared chart contract to offer compatible displays for authorized data. The KPI grant controls data visibility.
- Keep Replay in the evaluation profile through Demo Day and remove it from the product afterward. The approved provisional evaluation grants apply only through the trusted Replay entry point. Treat dataset contents as untrusted input. Resolve command authority from a trusted source independent of the dataset. Track removal of fixture-specific grants in [Remove Dataset-Specific Replay Command Grants](https://github.com/orgpilot-team/OrgPilot/issues/20).

## Consequences

This amends the Dashboard composition selector in ADR-0029 and the product configuration boundary in ADR-0014. Existing evaluation contracts, effective-date semantics, and parity gates remain applicable to their evaluation scope. Delivery follows the [Backend roadmap](../../BACKEND_DEVELOPMENT_STAGES.md#configuration-and-management-center-delivery) and [Frontend roadmap](../../FRONTEND_DEVELOPMENT_STAGES.md#management-center-and-dynamic-dashboard).
