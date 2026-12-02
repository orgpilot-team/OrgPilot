// Generated from web-v1.openapi.json.

export type AccountSessionResponse = {
  readonly "managerId": null | string
  readonly "canManageAccounts": boolean
  readonly "antiforgeryToken": null | string
  readonly "pageAccess": string
  readonly "capabilities": ReadonlyArray<string>
  readonly "dashboard": null | DashboardSessionResponse
}

export type DashboardScope = {
  readonly "id": string
  readonly "parentId": null | string
}

export type DashboardSessionResponse = {
  readonly "role": string
  readonly "managedScopeType": string
  readonly "scopeId": string
  readonly "organizationVersion": string
  readonly "policyVersion": string
  readonly "snapshotId": string
  readonly "visibleScopes": ReadonlyArray<DashboardScope>
}
