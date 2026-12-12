import {
  ArrowDownOutlined, ArrowUpOutlined, ClockCircleOutlined, MinusOutlined,
  QuestionCircleOutlined, WarningOutlined,
} from '@ant-design/icons'
import { Button } from 'antd'
import { useId } from 'react'
import { formatHomeNumber } from '../../home-format'
import type { Comparison } from '../../senior/home-decisions'

export const impactOutcomes = {
  improved: { label: 'بهبود مشاهده‌شده', icon: ArrowUpOutlined },
  worsened: { label: 'افت مشاهده‌شده', icon: ArrowDownOutlined },
  no_change: { label: 'بدون تغییر', icon: MinusOutlined },
  too_early: { label: 'در انتظار تکمیل دوره سنجش', icon: ClockCircleOutlined },
  not_isolatable: { label: 'اثر قابل تفکیک نیست', icon: QuestionCircleOutlined },
  insufficient_data: { label: 'داده ناکافی', icon: WarningOutlined },
  awaiting_execution: { label: 'در انتظار اجرا', icon: ClockCircleOutlined },
  awaiting_measurement: { label: 'در انتظار تکمیل دوره سنجش', icon: ClockCircleOutlined },
  assessment_unavailable: { label: 'ارزیابی در دسترس نیست', icon: QuestionCircleOutlined },
  unavailable: { label: 'اطلاعات سنجش در دسترس نیست', icon: QuestionCircleOutlined },
}

export type ImpactOutcome = 'improved' | 'worsened' | 'no_change' | 'too_early' | 'not_isolatable' | 'insufficient_data'
export type ImpactMeasurementState = 'awaiting_execution' | 'awaiting_measurement' | 'assessed' |
  'assessment_unavailable' | 'unavailable' | 'withheld'
export type CriterionStatus = 'met' | 'unmet' | 'pending' | 'unavailable'
type Reading = number | string
export type Condition = { operator: Comparison; threshold: Reading | null }
type MeasurementWindow = { from: string; to: string }

export type TargetKpi = {
  id?: string | null
  name: string | null
  unit: string | null
  direction: 'higher' | 'lower' | null
  baseline: Reading | null
  observed: Reading | null
  target: Condition | null
  change: { value: Reading; unit: string | null } | null
  achievement: CriterionStatus
  observations?: readonly { date: string; value: Reading | null }[]
  chartTarget?: string
  chartStart?: string
  aggregateAvailable?: boolean
}

export type DecisionImpactEntry = {
  id: string
  title: string
  scope: string | null
  outcome: keyof typeof impactOutcomes
  execution: 'InProgress' | 'Executed' | null
  measurementState?: ImpactMeasurementState
  availability?: string
  latestAssessmentId?: string
  assessmentId?: string
  assessmentSnapshotId?: string
  recordedOutcome?: ImpactOutcome
  historyCoverage?: string
  measurement: {
    start: string | null
    period: string | null
    latest: string | null
    baselineWindow: MeasurementWindow | null
    postWindow: MeasurementWindow | null
  }
  kpi: TargetKpi
  guardrail: {
    name: string
    unit: string | null
    condition: Condition
    observed: Reading | null
    observedOn?: string | null
    compliance: CriterionStatus
  } | null
  methodology: {
    method: string | null; evidence: string | null; coverage: string | null; limitations: string | null; isolation: string | null
    confidence?: string | null; assumptions?: readonly string[]
    confounders?: readonly { kind: string; reference: string | null; withheld: boolean }[]
    estimatedEffect?: { value: Reading; unit: string | null } | null
  } | null
  history: readonly {
    id?: string; snapshotId?: string; date: string; recordedAt?: string; outcome: ImpactOutcome
    observed: Reading | null; explanation: string | null
  }[]
}

export const targetAchievementLabels: Record<CriterionStatus, string> = {
  met: 'هدف محقق شد',
  unmet: 'هدف محقق نشد',
  pending: 'در انتظار سنجش هدف',
  unavailable: 'تحقق هدف نامشخص',
}

export const missingValue = 'در دسترس نیست'
const axisNumberFormat = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 3 })

export function impactNumber(value: number) {
  return axisNumberFormat.format(value)
}

export function ImpactValue({ value, unit }: { value: Reading | null; unit?: string | null }) {
  return value === null ? missingValue : <><bdi dir="ltr">{formatHomeNumber(value)}</bdi>{unit && ` ${unit}`}</>
}

export function ImpactChange({ change }: { change: TargetKpi['change'] }) {
  return change ? <><bdi dir="ltr">{formatHomeNumber(change.value, true)}</bdi> {change.unit}</> : missingValue
}

export function ImpactOutcomeLabel({ outcome }: { outcome: DecisionImpactEntry['outcome'] }) {
  const { label, icon: Icon } = impactOutcomes[outcome]
  return <span className="hm-impact__outcome" data-outcome={outcome}><Icon aria-hidden="true" />{label}</span>
}

function ImpactComparisonStat({ label, value, unit, signed = false }: {
  label: string
  value: Reading | null
  unit?: string | null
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
          <bdi className="hm-impact-stats__number" dir="ltr">{formatHomeNumber(value, signed)}</bdi>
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
      <ImpactComparisonStat label={labels[1]} value={kpi.target?.threshold ?? null} unit={kpi.unit} />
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
          <span>{decision.scope ?? missingValue} · <bdi dir="ltr">{decision.id}</bdi></span>
        </div>
        <span className="hm-impact__item-kpi">{kpi.name ?? missingValue}</span>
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
