import { CheckCircleOutlined, CloseCircleOutlined, DownOutlined, ExclamationCircleOutlined, InfoCircleOutlined } from '@ant-design/icons'
import { Alert as AntAlert } from 'antd'
import type { AlertProps as AntAlertProps } from 'antd'
import { useId, useState } from 'react'
import type { AriaAttributes, ReactNode } from 'react'
import './alert.css'

type AlertProps = Pick<AntAlertProps, 'action' | 'description' | 'title' | 'type'>
  & Pick<AriaAttributes, 'aria-describedby'>
  & { details?: ReactNode }

const alertStatus = {
  success: { Icon: CheckCircleOutlined, label: 'موفقیت' },
  warning: { Icon: ExclamationCircleOutlined, label: 'هشدار' },
  error: { Icon: CloseCircleOutlined, label: 'خطا' },
  info: { Icon: InfoCircleOutlined, label: 'اطلاع' },
} satisfies Record<NonNullable<AlertProps['type']>, { Icon: typeof InfoCircleOutlined; label: string }>

function AlertEndDetails() {
  const id = useId()
  const end = `${id}-end`
  const edge = `${id}-edge`
  const cap = `${id}-cap`
  const accent = `${id}-accent`
  const dot = `${id}-dot`
  const dotGlow = `${id}-dot-glow`

  return (
    <>
      <svg className="didrah-alert-end didrah-alert-end-left" aria-hidden="true">
        <defs>
          <linearGradient id={accent} className="didrah-alert-accent" x1="0" y1="0" x2="0" y2="72" gradientUnits="userSpaceOnUse">
            <stop offset="0" stopOpacity="0" />
            <stop offset=".12" stopOpacity=".08" />
            <stop offset=".20" stopOpacity=".3" />
            <stop offset=".31" stopOpacity=".68" />
          </linearGradient>
          <radialGradient id={dot} cx="60%" cy="38%" r="67%">
            <stop stopColor="#6393ff" />
            <stop offset="47%" stopColor="#4979f5" />
            <stop offset="100%" stopColor="#2144b9" />
          </radialGradient>
          <filter id={dotGlow} x="-60%" y="-60%" width="220%" height="220%">
            <feGaussianBlur stdDeviation="1.45" />
          </filter>
          <g id={cap} fill="none">
            <path className="didrah-alert-cap-border" d="M49 0A24 24 0 0 1 73 24" strokeWidth="2" />
            <path className="didrah-alert-cap-accent" d="M47.5 0A23 23 0 0 1 70.5 23V24" stroke={`url(#${accent})`} />
          </g>
          <g id={edge}>
            <svg className="didrah-alert-cap" width="30" height="12" viewBox="22 0 60 24">
              <use href={`#${cap}`} />
            </svg>
            <rect className="didrah-alert-straight didrah-alert-straight-border" x="25" width="1" />
            <rect className="didrah-alert-straight didrah-alert-straight-accent" opacity=".68" />
            <svg className="didrah-alert-cap" y="100%" width="30" height="12" viewBox="22 0 60 24" transform="translate(0 -12)">
              <use href={`#${cap}`} transform="translate(0 24) scale(1 -1)" />
            </svg>
          </g>
          <g id={end}>
            <use className="didrah-alert-edge-glow" href={`#${edge}`} />
            <use href={`#${edge}`} />
            <svg className="didrah-alert-dot" y="50%" width="14" height="14" viewBox="22 22 28 28" transform="translate(0 -7)">
              <circle cx="36" cy="36" r="8.6" fill="#1c4bea" opacity=".43" filter={`url(#${dotGlow})`} />
              <circle cx="36" cy="36" r="8" fill={`url(#${dot})`} />
            </svg>
          </g>
        </defs>
        <use href={`#${end}`} />
      </svg>
      <svg className="didrah-alert-end didrah-alert-end-right" aria-hidden="true">
        <use href={`#${end}`} />
      </svg>
    </>
  )
}

export function Alert({ type = 'info', title, action, details, ...props }: AlertProps) {
  const { Icon, label } = alertStatus[type]
  const detailsId = useId()
  const [expanded, setExpanded] = useState(false)
  const hasDetails = details != null && typeof details !== 'boolean' && details !== ''
  const toggleLabel = typeof title === 'string' && title ? `جزئیات ${title}` : 'جزئیات هشدار'

  return (
    <div className="didrah-alert" data-type={type}>
      <span className="didrah-alert-surface" aria-hidden="true" />
      <AlertEndDetails />
      <AntAlert
        {...props}
        className="didrah-alert-content"
        classNames={hasDetails ? { actions: 'didrah-alert-header-controls' } : undefined}
        type={type}
        title={title == null || title === '' || typeof title === 'boolean' ? title : <>{title}{' '}</>}
        showIcon
        icon={<Icon aria-label={label} />}
        action={hasDetails ? (
          <>
            <button
              type="button"
              className="didrah-alert-toggle"
              aria-label={toggleLabel}
              aria-controls={detailsId}
              aria-expanded={expanded}
              onClick={() => setExpanded((open) => !open)}
            >
              <DownOutlined aria-hidden="true" />
            </button>
            {action != null && <div className="didrah-alert-header-action">{action}</div>}
          </>
        ) : action}
      />
      {hasDetails && <div className="didrah-alert-details" id={detailsId} hidden={!expanded}>{details}</div>}
    </div>
  )
}
