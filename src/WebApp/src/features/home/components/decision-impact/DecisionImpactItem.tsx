import {
  ArrowDownOutlined, ArrowUpOutlined, ClockCircleOutlined, MinusOutlined,
  QuestionCircleOutlined, WarningOutlined,
} from '@ant-design/icons'
import { Button } from 'antd'
import { useId } from 'react'

export const impactOutcomes = {
  improved: { label: 'بهبود مشاهده‌شده', icon: ArrowUpOutlined },
  worsened: { label: 'افت مشاهده‌شده', icon: ArrowDownOutlined },
  no_change: { label: 'بدون تغییر', icon: MinusOutlined },
  too_early: { label: 'در انتظار تکمیل دوره سنجش', icon: ClockCircleOutlined },
  not_isolatable: { label: 'اثر قابل تفکیک نیست', icon: QuestionCircleOutlined },
  insufficient_data: { label: 'داده ناکافی', icon: WarningOutlined },
}

type ImpactOutcome = keyof typeof impactOutcomes
export type CriterionStatus = 'met' | 'unmet' | 'pending' | 'unavailable'
type Condition = { operator: 'atLeast' | 'atMost'; threshold: number }
type MeasurementWindow = { from: string; to: string }

export type TargetKpi = {
  name: string
  unit: string
  direction: 'higher' | 'lower'
  baseline: number | null
  observed: number | null
  target: Condition
  change: { value: number; unit: string } | null
  achievement: CriterionStatus
  observations?: readonly { date: string; value: number | null }[]
}

export type DecisionImpactEntry = {
  id: string
  title: string
  scope: string
  outcome: ImpactOutcome
  execution: 'InProgress' | 'Executed'
  measurement: {
    start: string | null
    period: string
    latest: string | null
    baselineWindow: MeasurementWindow | null
    postWindow: MeasurementWindow | null
  }
  kpi: TargetKpi
  guardrail: {
    name: string
    unit: string
    condition: Condition
    observed: number | null
    compliance: CriterionStatus
  }
  methodology: { method: string; evidence: string; coverage: string; limitations: string; isolation: string }
  history: readonly { date: string; outcome: ImpactOutcome; observed: number | null; explanation: string }[]
}

export const targetAchievementLabels: Record<CriterionStatus, string> = {
  met: 'هدف محقق شد',
  unmet: 'هدف محقق نشد',
  pending: 'در انتظار سنجش هدف',
  unavailable: 'تحقق هدف نامشخص',
}

const numberFormat = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 3 })
const changeFormat = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 3, signDisplay: 'exceptZero' })
export const missingValue = 'در دسترس نیست'

export function impactNumber(value: number) {
  return numberFormat.format(value)
}

export function ImpactValue({ value, unit }: { value: number | null; unit?: string }) {
  return value === null ? missingValue : <><bdi dir="ltr">{impactNumber(value)}</bdi>{unit && ` ${unit}`}</>
}

export function ImpactChange({ change }: { change: TargetKpi['change'] }) {
  return change ? <><bdi dir="ltr">{changeFormat.format(change.value)}</bdi> {change.unit}</> : missingValue
}

export function ImpactOutcomeLabel({ outcome }: { outcome: ImpactOutcome }) {
  const { label, icon: Icon } = impactOutcomes[outcome]
  return <span className="hm-impact__outcome" data-outcome={outcome}><Icon aria-hidden="true" />{label}</span>
}

function ImpactComparisonStat({ label, value, unit, signed = false }: {
  label: string
  value: number | null
  unit?: string
  signed?: boolean
}) {
  return (
    <div>
      <dt>{label}</dt>
      <dd>
        {value === null ? (
          <>
            <span className="hm-impact-stats__number" aria-hidden="true">—</span>
            <span className="didrah-home__visually-hidden">{missingValue}</span>
          </>
        ) : (
          <bdi className="hm-impact-stats__number" dir="ltr">{(signed ? changeFormat : numberFormat).format(value)}</bdi>
        )}
        {unit && <span className="hm-impact-stats__unit">{unit}</span>}
      </dd>
    </div>
  )
}

export function ImpactKpiComparison({ kpi, variant }: { kpi: TargetKpi; variant: 'overview' | 'drawer' }) {
  const labels = variant === 'overview' ? ['پایه', 'هدف'] : ['مقدار پایه', 'مقدار هدف']
  return (
    <dl className={`hm-impact-stats hm-impact-stats--${variant}`} aria-label="مقایسهٔ شاخص هدف">
      <ImpactComparisonStat label={labels[0]} value={kpi.baseline} unit={kpi.unit} />
      <ImpactComparisonStat label="پس از اجرا" value={kpi.observed} unit={kpi.unit} />
      <ImpactComparisonStat label={labels[1]} value={kpi.target.threshold} unit={kpi.unit} />
      {variant === 'overview' && <ImpactComparisonStat label="تغییر" value={kpi.change?.value ?? null} unit={kpi.change?.unit} signed />}
    </dl>
  )
}

export function DecisionImpactItem({ decision, onDetails }: {
  decision: DecisionImpactEntry
  onDetails: (trigger: HTMLElement) => void
}) {
  const titleId = useId()
  const { kpi } = decision

  return (
    <li className="hm-impact__item">
      <div className="hm-impact__item-copy">
        <h3 id={titleId}>{decision.title}</h3>
        <div className="hm-impact__item-meta">
          <ImpactOutcomeLabel outcome={decision.outcome} />
          <span>{decision.scope} · <bdi dir="ltr">{decision.id}</bdi></span>
        </div>
        <span className="hm-impact__item-kpi">{kpi.name}</span>
      </div>
      <ImpactKpiComparison kpi={kpi} variant="overview" />
      <div className="hm-impact__item-summary">
        <span>{targetAchievementLabels[kpi.achievement]}</span>
        <Button size="small" aria-haspopup="dialog" aria-describedby={titleId}
          onClick={event => onDetails(event.currentTarget)}>مشاهده جزئیات</Button>
      </div>
    </li>
  )
}
