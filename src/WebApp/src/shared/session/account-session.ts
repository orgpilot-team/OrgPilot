import type { AccountSessionResponse, DashboardScope, DashboardSessionResponse } from '../api/account-contract'

export const accountLoginPath = '/api/account/login'
export const accountLogoutPath = '/api/account/logout'

export type ManagedScopeType = 'organization' | 'unit' | 'team'
export type PageAccessState = 'authorized' | 'forbidden' | 'unavailable'

type DashboardSession = Pick<DashboardSessionResponse,
  'scopeId' | 'organizationVersion' | 'policyVersion' | 'snapshotId' | 'visibleScopes'> & Readonly<{
  role: 'seniorManager' | 'unitManager' | 'teamSupervisor'
  managedScopeType: ManagedScopeType
  scopeDisplayName: string
}>

export type AccountSession = Pick<AccountSessionResponse, 'managerId' | 'canManageAccounts' | 'capabilities'> & Readonly<{
  displayName: string | null
  antiforgeryToken: string
  pageAccess: PageAccessState
  dashboard: DashboardSession | null
}>

export type AccountSessionResult =
  | { kind: 'authenticated'; session: AccountSession }
  | { kind: 'unauthenticated' | 'forbidden' | 'unavailable' | 'invalid' }

export function dashboardAccessKey({ managerId, dashboard, pageAccess, capabilities }: AccountSession): string | null {
  if (!managerId || !dashboard || pageAccess !== 'authorized' || !capabilities.includes('dashboard')) return null

  const { role, managedScopeType, scopeId, organizationVersion, policyVersion, snapshotId, visibleScopes } = dashboard
  const scopeLinks = visibleScopes.map(({ id, parentId }) => JSON.stringify([id, parentId])).sort()
  return JSON.stringify([managerId, role, managedScopeType, scopeId, organizationVersion, policyVersion, snapshotId,
    scopeLinks, [...capabilities].sort()])
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function isNonEmptyString(value: unknown): value is string {
  return typeof value === 'string' && value.trim().length > 0
}

function isOptionalName(value: unknown): value is string | null | undefined {
  return value == null || typeof value === 'string'
}

function isDashboardScope(value: unknown): value is DashboardScope {
  return isRecord(value) && isNonEmptyString(value.id) &&
    (value.parentId === null || isNonEmptyString(value.parentId))
}

function readDashboard(value: unknown): DashboardSession | null {
  if (!isRecord(value)) return null

  const { role, managedScopeType, scopeId, scopeDisplayName, organizationVersion, policyVersion,
    snapshotId, visibleScopes } = value
  if ((role !== 'seniorManager' && role !== 'unitManager' && role !== 'teamSupervisor') ||
    (managedScopeType !== 'organization' && managedScopeType !== 'unit' && managedScopeType !== 'team') ||
    !isNonEmptyString(scopeId) || !isOptionalName(scopeDisplayName) ||
    !isNonEmptyString(organizationVersion) || !isNonEmptyString(policyVersion) || !isNonEmptyString(snapshotId) ||
    !Array.isArray(visibleScopes) || !visibleScopes.every(isDashboardScope)) return null

  return {
    role, managedScopeType, scopeId, organizationVersion, policyVersion, snapshotId, visibleScopes,
    scopeDisplayName: scopeDisplayName?.trim() || scopeId,
  }
}

export function readAccountSession(value: unknown): AccountSession | null {
  if (!isRecord(value)) return null

  const { managerId, displayName, canManageAccounts, antiforgeryToken, pageAccess, capabilities } = value
  if ((managerId !== null && !isNonEmptyString(managerId)) || !isOptionalName(displayName) ||
    typeof canManageAccounts !== 'boolean' || !isNonEmptyString(antiforgeryToken) ||
    (pageAccess !== 'authorized' && pageAccess !== 'forbidden' && pageAccess !== 'unavailable') ||
    !Array.isArray(capabilities) || !capabilities.every(isNonEmptyString) ||
    (pageAccess !== 'forbidden' && managerId === null) ||
    (pageAccess !== 'authorized' && (capabilities.length > 0 || value.dashboard !== null))) return null

  const dashboard = readDashboard(value.dashboard)
  if (value.dashboard !== null && (!dashboard || managerId === null)) return null

  return {
    managerId, canManageAccounts, antiforgeryToken, pageAccess, capabilities, dashboard,
    displayName: displayName?.trim() || managerId,
  }
}

export async function fetchAccountSession(signal: AbortSignal): Promise<AccountSessionResult> {
  let response: Response
  try {
    response = await fetch('/api/account/session', {
      headers: { Accept: 'application/json' },
      credentials: 'same-origin',
      cache: 'no-store',
      redirect: 'manual',
      signal: AbortSignal.any([signal, AbortSignal.timeout(10_000)]),
    })
  } catch {
    signal.throwIfAborted()
    return { kind: 'unavailable' }
  }

  if (response.status === 401) return { kind: 'unauthenticated' }
  if (response.status === 403) return { kind: 'forbidden' }
  if (response.status === 404 || response.status >= 500) return { kind: 'unavailable' }
  if (!response.ok) return { kind: 'invalid' }

  try {
    const session = readAccountSession(await response.json())
    return session ? { kind: 'authenticated', session } : { kind: 'invalid' }
  } catch (error) {
    signal.throwIfAborted()
    return { kind: error instanceof SyntaxError ? 'invalid' : 'unavailable' }
  }
}
