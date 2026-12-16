import type { HomeHealthNode, HomeHealthResponse, HomeSignalsResponse } from '../../../shared/api/account-contract.ts'
import type { OrganizationalHealthNodeData } from '../components/organizational-health/OrganizationalHealthNode'
import type { SignalItemData } from '../components/priorities-signals/PrioritiesSignals'

import type { HomeReview } from './home-api'

export function reviewTree(data: HomeReview) {
  const details = new Map(data.nodes.map(node => [node.id, node]))
  return mapHealth({ ...data, nodes: data.nodes.map(({ review: r, classification, ...node }) => {
    return { ...node, evidence: { score: r.score, classification, healthyKpiCount: r.healthy,
      warningKpiCount: r.warning, criticalKpiCount: r.critical, evaluableKpiCount: r.healthy+r.warning+r.critical,
      availability: r.score === null ? 'unavailable' : 'evaluable', coverage: 'target', applicableKpiCount: null,
      catalogKpiCount: r.catalog } }
  }) }, details)
}

export function mapHealth(value: HomeHealthResponse, reviews?: Map<string, HomeReview['nodes'][number]>): readonly OrganizationalHealthNodeData[] {
  const { nodes, scopeId } = value
  const root = nodes.find(node => node.id === scopeId)
  if (!root || root.parentId !== null) throw new Error('Invalid Home health root')

  const children = new Map<string, HomeHealthNode[]>()
  const ids = new Set<string>()
  for (const node of nodes) {
    if (ids.has(node.id)) throw new Error('Duplicate Home health node')
    ids.add(node.id)
    if (node.parentId === null || node.id === root.id) continue
    const siblings = children.get(node.parentId) ?? []
    siblings.push(node)
    children.set(node.parentId, siblings)
  }

  let connected = 0
  function branch({ id, displayName, evidence }: HomeHealthNode): OrganizationalHealthNodeData {
    connected++
    const { score, classification, healthyKpiCount, evaluableKpiCount, warningKpiCount, criticalKpiCount } = evidence
    return {
      id,
      name: displayName ?? id,
      ...(reviews ? { review: reviews.get(id)?.review, alerts: reviews.get(id)?.alerts } : {}),
      score: score === null ? null : Number(score),
      classification: classification === 'healthy' || classification === 'warning' || classification === 'critical'
        ? classification : null,
      healthyCount: healthyKpiCount === null ? null : Number(healthyKpiCount),
      evaluableCount: evaluableKpiCount === null ? null : Number(evaluableKpiCount),
      warningCount: warningKpiCount === null ? null : Number(warningKpiCount),
      criticalCount: criticalKpiCount === null ? null : Number(criticalKpiCount),
      children: children.get(id)?.map(branch),
    }
  }
  const tree = branch(root)
  if (connected !== nodes.length) throw new Error('Disconnected Home health hierarchy')
  return [tree]
}

export function mapSignals(value: HomeSignalsResponse) {
  const signals = value.items.map((item): SignalItemData => {
    if (item.lifecycle !== 'new' && item.lifecycle !== 'ongoing' && item.lifecycle !== 'escalated') {
      throw new Error('Unknown Home signal lifecycle')
    }
    if (item.severity !== 'warning' && item.severity !== 'critical') throw new Error('Unknown Home signal severity')
    return {
      id: item.id, title: item.title, scope: item.scopeId, explanation: item.explanation,
      value: item.reading, unit: item.unit, lifecycle: item.lifecycle, severity: item.severity,
      owner: item.ownerId, priority: item.priorityPosition, observedOn: item.observedOn,
      members: item.members.map(member => ({
        id: member.episodeId, title: member.title ?? member.kpiId, scope: member.scopeId,
        owner: member.ownerId, value: member.reading, unit: member.unit, suppressed: member.suppressed,
        observedOn: member.observedOn,
      })),
    }
  })
  return { signals, counts: value.counts, bounded: value.coverage === 'bounded' }
}
