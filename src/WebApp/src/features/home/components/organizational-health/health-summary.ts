import type { OrganizationalHealthNodeData as HealthNode } from './OrganizationalHealthNode'

export type HealthSummary = {
  average: number | null
  evaluated: number
  total: number
  warnings: number
  critical: number
  attention: HealthNode['classification']
}

// mapHealth has already checked that each authorized node occurs exactly once.
export function summarizeHealth(root: HealthNode) {
  const summaries = new Map<string, HealthSummary>()

  function visit(node: HealthNode) {
    const valid = node.score !== null && node.score >= 0 && node.score <= 100
    let sum = valid ? Number(node.score) : 0
    let evaluated = valid ? 1 : 0
    let total = 1
    let warnings = 0
    let critical = 0
    let healthy = node.classification === 'healthy'
    for (const child of node.children ?? []) {
      const branch = visit(child)
      sum += branch.sum
      evaluated += branch.evaluated
      total += branch.total
      warnings += branch.warnings
      critical += branch.critical
      healthy ||= branch.healthy
    }

    // The node's own status affects its glow, but only its ancestors count it as a descendant.
    const allWarnings = warnings + Number(node.classification === 'warning')
    const allCritical = critical + Number(node.classification === 'critical')
    summaries.set(node.id, {
      average: evaluated ? sum / evaluated : null, evaluated, total, warnings, critical,
      attention: allCritical ? 'critical' : allWarnings ? 'warning' : healthy ? 'healthy' : null,
    })
    return { sum, evaluated, total, warnings: allWarnings, critical: allCritical, healthy }
  }

  visit(root)
  return summaries
}
