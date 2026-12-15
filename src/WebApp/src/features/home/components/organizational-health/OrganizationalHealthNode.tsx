import { Modal } from 'antd'
import { useReducedMotion } from 'motion/react'
import type { CSSProperties } from 'react'

export type OrganizationalHealthNodeData = {
  id: string
  name: string
  score: number | null
  classification: keyof typeof healthStatusLabels | null
  healthyCount?: number | null
  evaluableCount?: number | null
  warningCount: number | null
  criticalCount: number | null
  children?: readonly OrganizationalHealthNodeData[]
}

const numbers = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 2 })
export const unavailable = 'در دسترس نیست'
export const healthStatusLabels = {
  healthy: 'سالم',
  warning: 'هشدار',
  critical: 'بحرانی',
}

function scoreLabel({ score }: OrganizationalHealthNodeData) {
  return score !== null && score >= 0 && score <= 100 ? numbers.format(score) : '—'
}

function statusLabel({ classification }: OrganizationalHealthNodeData) {
  return classification ? healthStatusLabels[classification] : unavailable
}

export function OrganizationalHealthNode({ node, style, onOpen, parentName, level, onHover, onNodeFocus }: {
  node: OrganizationalHealthNodeData
  style: CSSProperties
  onOpen: () => void
  parentName?: string
  level: 'root' | 'unit' | 'team'
  onHover: (id?: string) => void
  onNodeFocus: (id?: string) => void
}) {
  return (
    <button type="button" className="organizational-health-node" data-status={node.classification}
      style={style} onClick={onOpen} aria-haspopup="dialog" title={node.name} data-level={level}
      onPointerEnter={() => onHover(node.id)} onPointerLeave={() => onHover()}
      onFocus={() => onNodeFocus(node.id)} onBlur={() => onNodeFocus()}>
      <bdi>{node.name}</bdi>
      <strong>{scoreLabel(node)}</strong>
      <span>{statusLabel(node)}</span>
      {parentName && <span className="didrah-home__visually-hidden">زیرمجموعهٔ {parentName}</span>}
    </button>
  )
}

export function HealthDetails({ node, parentName, open, onClose, afterClose }: {
  node?: OrganizationalHealthNodeData
  parentName?: string
  onClose: () => void
  open: boolean
  afterClose: () => void
}) {
  const reducedMotion = useReducedMotion()
  const total = node?.evaluableCount
  const groups = [
    ['healthy', node?.healthyCount],
    ['warning', node?.warningCount],
    ['critical', node?.criticalCount],
  ] as const

  return (
    <Modal open={open && !!node} title={<bdi>{node?.name}</bdi>} footer={null} onCancel={onClose}
      afterClose={afterClose} width={460}
      transitionName={reducedMotion ? '' : undefined} maskTransitionName={reducedMotion ? '' : undefined}>
      {node && <div className="health-details" dir="rtl">
        <div className="health-details__hero" data-status={node.classification}>
          <strong>{scoreLabel(node)}</strong>
          <div>
            <span>امتیاز سلامت از ۱۰۰</span>
            <b>{statusLabel(node)}</b>
            {parentName && <div>زیرمجموعهٔ <bdi>{parentName}</bdi></div>}
          </div>
        </div>
        <div className="health-details__row">
          <strong>توزیع شاخص‌های قابل ارزیابی</strong>
          <bdi>{total == null ? unavailable : numbers.format(total)}</bdi>
        </div>
        {groups.map(([status, count]) => (
          <div className="health-details__row" key={status} data-status={status}>
            <span>{healthStatusLabels[status]}</span>
            <div className="health-details__track" aria-hidden="true">
              {total != null && total > 0 && count != null && <div style={{ width: `${100 * count / total}%` }} />}
            </div>
            <bdi>{count == null ? unavailable : numbers.format(count)}</bdi>
          </div>
        ))}
      </div>}
    </Modal>
  )
}
