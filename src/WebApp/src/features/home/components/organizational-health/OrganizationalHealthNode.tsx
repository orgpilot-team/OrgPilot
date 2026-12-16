import { MetricRows } from '../../senior/ReviewEvidence'
import { Modal } from 'antd'
import { useReducedMotion } from 'motion/react'
import type { CSSProperties } from 'react'
import type { HealthSummary } from './health-summary'

export type OrganizationalHealthNodeData = {
  review?: import('../../senior/home-api').HealthReview
  alerts?: readonly { episodeId: string; title: string | null }[]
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
const averages = new Intl.NumberFormat('fa-IR', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
export const unavailable = 'در دسترس نیست'
export const healthStatusLabels = {
  healthy: 'سالم',
  warning: 'نیاز به بررسی',
  critical: 'بحرانی',
}

function scoreLabel({ score }: OrganizationalHealthNodeData) {
  return score !== null && score >= 0 && score <= 100 ? numbers.format(score) : '—'
}

function statusLabel({ classification }: OrganizationalHealthNodeData) {
  return classification ? healthStatusLabels[classification] : unavailable
}

function averageLabel({ average }: HealthSummary) {
  return average === null ? '—' : averages.format(average)
}

export function OrganizationalHealthNode({ node, summary, style, onOpen, parentName, level, onHover, onNodeFocus }: {
  node: OrganizationalHealthNodeData
  summary: HealthSummary
  style: CSSProperties
  onOpen: () => void
  parentName?: string
  level: 'root' | 'unit' | 'team'
  onHover: (id?: string) => void
  onNodeFocus: (id?: string) => void
}) {
  const inherited = summary.critical ? 'critical' : summary.warnings ? 'warning' : null
  return (
    <button type="button" className="organizational-health-node" data-status={summary.attention}
      style={style} onClick={onOpen} aria-haspopup="dialog" title={node.name} data-level={level}
      onPointerEnter={() => onHover(node.id)} onPointerLeave={() => onHover()}
      onFocus={() => onNodeFocus(node.id)} onBlur={() => onNodeFocus()}>
      <bdi>{node.name}</bdi>
      <strong><span className="didrah-home__visually-hidden">میانگین سلامت گره‌ها </span>{averageLabel(summary)}</strong>
      <span data-status={node.classification ?? 'unavailable'}>
        {summary.total > 1 ? 'مستقیم · ' : ''}{statusLabel(node)}
      </span>
      {inherited && <span data-status={inherited}>
        {inherited === 'critical' ? 'بحران در زیرمجموعه' : 'بررسی زیرمجموعه'}
      </span>}
      {summary.evaluated > 0 && summary.evaluated < summary.total &&
        <span className="health-coverage">پوشش ناقص</span>}
      {parentName && <span className="didrah-home__visually-hidden">زیرمجموعهٔ {parentName}</span>}
    </button>
  )
}

export function HealthDetails({ node, summary, parentName, open, onClose, afterClose }: {
  node?: OrganizationalHealthNodeData
  summary?: HealthSummary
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
      afterClose={afterClose} width={node?.review ? 660 : 460}
      transitionName={reducedMotion ? '' : undefined} maskTransitionName={reducedMotion ? '' : undefined}>
      {node && summary && <div className="health-details" dir="rtl">
        <div className="health-details__hero" data-status={node.classification}>
          <strong>{scoreLabel(node)}</strong>
          <div>
            <span>سلامت مستقیم از ۱۰۰</span>
            <b>{statusLabel(node)}</b>
            {parentName && <div>زیرمجموعهٔ <bdi>{parentName}</bdi></div>}
          </div>
        </div>
        <div className="health-details__row">
          <strong>میانگین سلامت گره و زیرمجموعه‌ها</strong>
          <bdi>{summary.average === null ? unavailable : averageLabel(summary)}</bdi>
        </div>
        <div className="health-details__row">
          <span>پوشش ارزیابی{summary.evaluated < summary.total && ' (ناقص)'}</span>
          <span>{numbers.format(summary.evaluated)} از {numbers.format(summary.total)} گره</span>
        </div>
        <div className="health-details__row">
          <span>وضعیت مستقیم زیرمجموعه‌ها</span>
          <span>هشدار {numbers.format(summary.warnings)} · بحرانی {numbers.format(summary.critical)}</span>
        </div>
        <p className="health-details__method">
          امتیاز مستقیم هر گرهٔ دارای داده یک بار و با وزن برابر در میانگین محاسبه می‌شود.
          شاخص‌های مشترک بین گره‌ها حذف نمی‌شوند.
        </p>
        {node.review && <>
          <p className="health-details__method">امتیاز مستقیم، میانگین درصد روزهای تحقق هدف هر شاخص از آغاز هفتهٔ کامل قبل تا روز مرجع است. هر شاخص وزن یکسان دارد. عدم تحقق هدف در روز مرجع یا دست‌کم چهار روز از هفتهٔ کامل، نیاز به بررسی دارد. بحران فقط با عبور از آستانهٔ بحرانی روز مرجع یا سیگنال بحرانی فعال نمایش داده می‌شود.</p>
          {node.alerts?.map(alert => <strong key={alert.episodeId}>سیگنال فعال · {alert.title}</strong>)}
          {!!node.review.partial && <span>دادهٔ ناقص برای {numbers.format(node.review.partial)} شاخص از {numbers.format(node.review.catalog)} شاخص هدف‌دار</span>}
          {node.review.metrics ? <MetricRows review={node.review} /> : <p>در این سطح فقط خلاصهٔ سلامت در دسترس است.</p>}
        </>}
        <div className="health-details__row">
          <strong>توزیع شاخص‌های مستقیم قابل ارزیابی</strong>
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
