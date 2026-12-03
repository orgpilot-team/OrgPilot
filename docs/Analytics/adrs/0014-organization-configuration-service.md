# 14. Organization Configuration Service

Date: 2026-11-17

## Status

The shared Configuration Service, interactive confirmation, and organizational concurrency rules are amended by [ADR-0030](0030-configure-organization-kpis-and-management-access.md#decision). The Agent restriction for organization changes remains in force until an explicit future amendment. The [first-install amendment to ADR-0030](0030-configure-organization-kpis-and-management-access.md#first-install-bootstrap-amendment-2026-12-03) permits immediate activation only for the initial product organization.

Accepted

## Context

The dataset includes an `org_change` on day 75 introducing M11 as the new marketing team manager. The current architecture has:

- Authorization Service
- Snapshot Service (pins org version)
- Configuration Service

Versioned organization changes affect:

- Active manager
- Scope
- RLS policies
- Mandatory reports
- M11 start time
- Cache invalidation
- Conversation scope
- Query visibility
- Report recipient list

## Decision

Configuration Service owns both KPI and organization configuration. Organization revisions use the shared versioned candidate lifecycle. The Backend authorizes and validates each organization revision and activates it at D+1. The Snapshot Service pins the effective organization version. See [ADR-0030](0030-configure-organization-kpis-and-management-access.md#management-center-and-configuration-lifecycle).

The Agent must not participate in organization changes. This rule remains in force until an explicit future decision changes it.

## Consequences

The effective revision drives scope, row-level security, report recipients, and cache invalidation. Organization and KPI candidates retain their respective validation rules inside Configuration Service. See [Doc 10](../docs/10-backend-api-components.md#configuration-service) and [Doc 16](../docs/16-domain-model.md#organization-revisions).
