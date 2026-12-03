import type { ScopeEntry } from './analytics/dashboard-analytics-model'

export function selectBranch(path: readonly string[], depth: number, scopeId: string): readonly string[] {
  if (path[depth] === scopeId) return path
  if (depth > path.length || path.slice(0, depth).includes(scopeId)) return path
  return [...path.slice(0, depth), scopeId]
}

export function closeBranch(path: readonly string[], depth: number, expectedScopeId: string): readonly string[] {
  return path[depth] === expectedScopeId ? path.slice(0, depth) : path
}

export function selectedChild(path: readonly string[], depth: number, children: readonly ScopeEntry[] | undefined) {
  const id = path[depth]
  return id === undefined || path.slice(0, depth).includes(id) ? undefined : children?.find((scope) => scope.id === id)
}
