import { Collapse, Drawer, Timeline } from 'antd'
import type { KeyboardEvent, ReactNode } from 'react'
import { ActionDateTime, ActionStatusLabel, actionStatuses } from './ActionItem'
import type { ActionTrackingEntry } from './ActionItem'

function DetailFields({ fields }: { fields: readonly (readonly [label: string, value: ReactNode])[] }) {
  return (
    <dl className="hm-action-drawer__fields">
      {fields.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}
    </dl>
  )
}

function wrapDrawerFocus(event: KeyboardEvent<HTMLDivElement>) {
  if (event.key !== 'Tab') return

  const controls = event.currentTarget.querySelectorAll<HTMLElement>('button:not(:disabled), [role="button"][tabindex="0"]')
  const first = controls[0]
  const last = controls[controls.length - 1]
  const from = event.shiftKey ? first : last
  const to = event.shiftKey ? last : first

  if (event.target === from && to) {
    event.preventDefault()
    to.focus()
  }
}

export function ActionDetailDrawer({ action, open, onClose, onClosed }: {
  action: ActionTrackingEntry
  open: boolean
  onClose: () => void
  onClosed: () => void
}) {
  const { decision, prerequisite, history, executedAt } = action

  return (
    <Drawer className="hm-action-drawer" title="جزئیات اقدام" placement="left" size="min(36rem, 100vw)"
      open={open} onClose={onClose} onKeyDown={wrapDrawerFocus} focusable={{ focusTriggerAfterClose: false }}
      afterOpenChange={visible => { if (!visible) onClosed() }}
      closable={{ 'aria-label': 'بستن جزئیات اقدام' }}>
      <Collapse key={action.id} size="small" defaultActiveKey={['overview']} expandIconPlacement="end" items={[
        {
          key: 'overview',
          label: 'نمای کلی اقدام',
          children: <DetailFields fields={[
            ['عنوان', action.title],
            ['شناسهٔ اقدام', <bdi dir="ltr">{action.id}</bdi>],
            ['شرح اقدام', action.description],
            ['دامنهٔ سازمانی', action.scope],
            ['وضعیت اجرا', <span className="hm-action-drawer__status">
              <ActionStatusLabel status={action.status} />
              {action.overdue && <ActionStatusLabel status="Overdue" />}
            </span>],
            ['مدیر مسئول اجرا', action.assignee],
            ['مهلت', <ActionDateTime value={action.deadline} />],
          ]} />,
        },
        {
          key: 'decision',
          label: 'تصمیم مرتبط',
          children: <DetailFields fields={[
            ['شناسهٔ تصمیم', <bdi className="hm-actions__decision-reference" dir="ltr">{decision.id}</bdi>],
            ['عنوان تصمیم', <span className="hm-actions__decision-reference">{decision.title}</span>],
            ['پیشنهاددهنده', decision.proposer],
            ['تأییدکننده', decision.approver],
          ]} />,
        },
        {
          key: 'dependencies',
          label: 'پیش‌نیازهای اجرا',
          children: prerequisite ? <DetailFields fields={[
            ['اقدام پیش‌نیاز', <>{prerequisite.title} · <bdi dir="ltr">{prerequisite.id}</bdi></>],
            ['وضعیت پیش‌نیاز', <ActionStatusLabel status={prerequisite.status} />],
            ['آمادگی اجرا', action.waitingForPrerequisite ? 'در انتظار پیش‌نیاز' : 'پیش‌نیاز تکمیل شده است'],
          ]} /> : <p className="hm-action-drawer__note">این اقدام پیش‌نیاز ندارد.</p>,
        },
        {
          key: 'history',
          label: 'سابقهٔ اجرا',
          children: <div className="hm-action-drawer__history-content">
            {history.length > 0 ? (
              <Timeline className="hm-action-drawer__history" aria-label="تغییرات وضعیت اجرا"
                items={history.map(({ status, actor, timestamp }) => ({
                  key: `${timestamp}-${status}`,
                  color: 'var(--didrah-color-text-muted)',
                  content: <div className="hm-action-drawer__history-event">
                    <strong>{actionStatuses[status].label}</strong>
                    <span>{actor}</span>
                    <ActionDateTime value={timestamp} />
                  </div>,
                }))} />
            ) : <p className="hm-action-drawer__note">تغییر وضعیت ثبت نشده است.</p>}
            <DetailFields fields={[
              ['زمان واقعی اجرا', executedAt ? <ActionDateTime value={executedAt} /> : 'ثبت نشده'],
              ['مرجع شواهد اجرا', action.evidenceRef ?? 'ثبت نشده'],
            ]} />
          </div>,
        },
      ]} />
    </Drawer>
  )
}
