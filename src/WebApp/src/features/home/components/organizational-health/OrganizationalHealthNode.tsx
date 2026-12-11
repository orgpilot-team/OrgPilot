import { ExclamationCircleOutlined } from '@ant-design/icons'
import { useId } from 'react'

export type OrganizationalHealthNodeData = {
  id: string
  name: string
  score: number | null
  warningCount: number | null
  criticalCount: number | null
  children?: readonly OrganizationalHealthNodeData[]
}

const numbers = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 20 })
const unavailable = 'در دسترس نیست'
export const healthStatusLabels = {
  healthy: 'سالم',
  warning: 'هشدار',
  critical: 'بحرانی',
}

function scoreStatus(score: number) {
  if (score < 50) return 'critical'
  if (score < 80) return 'warning'
  return 'healthy'
}

function OrganizationalHealthRing({ name, score }: { name: string; score: number | null }) {
  return (
    <div className="organizational-health-ring">
      <svg viewBox="0 0 100 100" aria-hidden="true" focusable="false">
        <circle className="organizational-health-ring__track" cx="50" cy="50" r="41" strokeWidth="6.875" />
        {score !== null && score > 0 && (
          <circle className="organizational-health-ring__arc" cx="50" cy="50" r="41" pathLength="100"
            strokeWidth="6.25" strokeDasharray={score === 100 ? undefined : `${score} ${100 - score}`}
            transform="rotate(-90 50 50)" />
        )}
      </svg>
      <bdi>{name}</bdi>
    </div>
  )
}

export function OrganizationalHealthNode({ node, name }: { node: OrganizationalHealthNodeData; name: string }) {
  const separatorGradient = useId()
  const separatorShape = `${separatorGradient}-shape`
  const score = node.score !== null && node.score >= 0 && node.score <= 100 ? node.score : null
  const status = score === null ? undefined : scoreStatus(score)
  const counts = [
    { status: 'warning', count: node.warningCount },
    { status: 'critical', count: node.criticalCount },
  ] as const

  return (
    <div className="organizational-health-node" data-status={status}>
      <OrganizationalHealthRing name={name} score={score} />
      <p className="organizational-health-node__score">
        {score === null ? unavailable : <bdi>{numbers.format(score)}</bdi>}
        {status && <span className="didrah-home__visually-hidden">، {healthStatusLabels[status]}</span>}
      </p>
      <div className="organizational-health-node__meta">
        <svg className="organizational-health-node__separator" viewBox="0 0 200 2" preserveAspectRatio="none"
          aria-hidden="true" focusable="false">
          <defs>
            <linearGradient id={separatorGradient} x1="0%" x2="100%" y1="0%" y2="0%">
              <stop stopColor="currentColor" stopOpacity="0" />
              <stop stopColor="currentColor" stopOpacity=".58" offset=".5" />
              <stop stopColor="currentColor" stopOpacity="0" offset="1" />
            </linearGradient>
            <path id={separatorShape} d="M0 1 Q100 -1 200 1 Q100 3 0 1Z" fill={`url(#${separatorGradient})`} />
          </defs>
          <use href={`#${separatorShape}`} />
        </svg>
        <ul className="organizational-health-node__counts" aria-label="شاخص‌های سلامت" role="list">
          {counts.map(({ status, count }) => (
            <li key={status} data-status={status} data-quiet={count === null || count === 0}>
              <ExclamationCircleOutlined aria-hidden="true" />
              <span className="didrah-home__visually-hidden">{healthStatusLabels[status]} </span>
              <span aria-hidden="true">:</span>
              {count === null ? (
                <>
                  <span aria-hidden="true">—</span>
                  <span className="didrah-home__visually-hidden">{unavailable}</span>
                </>
              ) : <bdi>{numbers.format(count)}</bdi>}
            </li>
          ))}
        </ul>
        <svg className="organizational-health-node__separator" viewBox="0 0 200 2" preserveAspectRatio="none"
          aria-hidden="true" focusable="false">
          <use href={`#${separatorShape}`} />
        </svg>
      </div>
    </div>
  )
}
