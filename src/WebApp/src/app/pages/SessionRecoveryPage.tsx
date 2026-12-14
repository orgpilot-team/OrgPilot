import { DisconnectOutlined, LockOutlined, ReloadOutlined } from '@ant-design/icons'
import { Button } from 'antd'
import { useEffect, useRef } from 'react'
import { Panel } from '../../shared/design-system/patterns/Panel'
import './session-recovery-page.css'

type SessionRecoveryPageProps = {
  kind: 'access' | 'connection'
  title: string
  description?: string
} & ({ loginPath: string } | { onRetry: () => void; retrying: boolean })

export function SessionRecoveryPage(props: SessionRecoveryPageProps) {
  const { kind, title, description } = props
  const heading = useRef<HTMLHeadingElement>(null)
  const StatusIcon = kind === 'access' ? LockOutlined : DisconnectOutlined
  const retrying = 'retrying' in props && props.retrying
  const action = 'loginPath' in props ? { href: props.loginPath } : { onClick: props.onRetry }

  useEffect(() => {
    heading.current?.focus()
  }, [])

  return (
    <main className="session-recovery-page">
      <div className="session-recovery-page__card" data-kind={kind}>
        <Panel surface="overlay">
          <div className="session-recovery-page__content">
            <div className="session-recovery-page__symbol" aria-hidden="true">
              <StatusIcon />
            </div>
            <div className="session-recovery-page__message">
              <h1 ref={heading} tabIndex={-1}>{title}</h1>
              {description && <p>{description}</p>}
            </div>
            <span className="session-recovery-page__announcement" role="status">
              {retrying ? 'در حال بررسی دسترسی…' : title}
            </span>
            <Button {...action} type="primary" size="large" className="session-recovery-page__retry"
              icon={<ReloadOutlined aria-hidden="true" />} loading={retrying}
              aria-busy={retrying || undefined} aria-disabled={retrying || undefined}>
              {retrying ? 'در حال بررسی…' : 'تلاش دوباره'}
            </Button>
          </div>
        </Panel>
      </div>
    </main>
  )
}
