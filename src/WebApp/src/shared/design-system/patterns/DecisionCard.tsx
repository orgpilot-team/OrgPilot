import { DownOutlined } from '@ant-design/icons'
import { Button, Modal } from 'antd'
import { useId, useRef, useState } from 'react'
import type { ComponentRef, KeyboardEvent, ReactNode } from 'react'
import './decision-card.css'

export const decisionCardStatusLabels = {
  proposed: 'پیشنهادشده',
  registered: 'ثبت‌شدهٔ قبلی',
  pending: 'در انتظار بررسی',
  confirmed: 'تأییدشده',
  rejected: 'ردشده',
  'revision-required': 'نیازمند بازنگری',
} as const

export type DecisionCardStatus = keyof typeof decisionCardStatusLabels

export type DecisionCardData = {
  title: string
  version?: string
  scope: string
  recommendedAction: string
  summary?: string
  estimatedImpact?: string
  confidence?: string
  risk?: string
  owner?: string
  deadline?: string
  estimatedCost?: string
  evidence?: readonly string[]
  alternatives?: readonly string[]
  successCriteria?: readonly string[]
  proposedChanges?: readonly string[]
}

type DecisionCardProps = {
  decision: DecisionCardData
  status: DecisionCardStatus
  density?: 'regular' | 'compact'
  surface?: 'standalone' | 'connected'
  defaultExpanded?: boolean
  reviewNotice?: string
  onConfirm?: () => void
  onReject?: () => void
  onRevise?: () => void
}

const reviewLabels = {
  confirm: { title: 'تأیید تصمیم پیشنهادی', action: 'تأیید نهایی' },
  reject: { title: 'رد تصمیم پیشنهادی', action: 'رد پیشنهاد' },
} as const

type ReviewKind = keyof typeof reviewLabels
type ReviewDialog = { kind: ReviewKind; open: boolean }
type DecisionFact = readonly [label: string, value?: string]

function DecisionFacts({ items }: { items: readonly DecisionFact[] }) {
  const visibleItems = items.filter(([, value]) => value)
  if (visibleItems.length === 0) return null

  return (
    <dl className="didrah-decision-facts">
      {visibleItems.map(([label, value]) => (
        <div key={label}>
          <dt>{label}</dt>
          <dd><bdi>{value}</bdi></dd>
        </div>
      ))}
    </dl>
  )
}

function DecisionList({ items }: { items: readonly string[] }) {
  return (
    <ul className="didrah-decision-list">
      {items.map((item) => <li key={item}>{item}</li>)}
    </ul>
  )
}

function DecisionDetails({ label, defaultExpanded, children }: {
  label: string
  defaultExpanded: boolean
  children: ReactNode
}) {
  return (
    <details className="didrah-decision-details" open={defaultExpanded}>
      <summary>
        {label}
        <DownOutlined aria-hidden="true" />
      </summary>
      <div className="didrah-decision-details-body">{children}</div>
    </details>
  )
}

function wrapReviewFocus(event: KeyboardEvent<HTMLDivElement>) {
  if (event.key !== 'Tab') return

  // Keep Tab inside the dialog when its portal is last in the document.
  const controls = event.currentTarget.querySelectorAll<HTMLButtonElement>('button:enabled')
  const first = controls[0]
  const last = controls[controls.length - 1]
  if (event.target !== (event.shiftKey ? first : last)) return

  event.preventDefault()
  const next = event.shiftKey ? last : first
  next.focus()
}

export function DecisionCard({
  decision,
  status,
  density = 'regular',
  surface = 'standalone',
  defaultExpanded = false,
  reviewNotice,
  onConfirm,
  onReject,
  onRevise,
}: DecisionCardProps) {
  const titleId = useId()
  const [dialog, setDialog] = useState<ReviewDialog | null>(null)
  const heading = useRef<HTMLHeadingElement>(null)
  const trigger = useRef<HTMLElement>(null)
  const cancelButton = useRef<ComponentRef<typeof Button>>(null)
  const reviewSubmitted = useRef(false)
  const canReview = status === 'proposed'
  const dialogAction = dialog?.kind === 'confirm' ? onConfirm : onReject
  const executionFacts = [
    ['مسئول اجرا', decision.owner],
    ['مهلت', decision.deadline],
    ['هزینهٔ برآوردی', decision.estimatedCost],
  ] satisfies DecisionFact[]
  const hasExecutionDetails = executionFacts.some(([, value]) => value) || !!decision.successCriteria?.length

  function openDialog(kind: ReviewKind, button: HTMLElement) {
    if (dialog) return
    trigger.current = button
    reviewSubmitted.current = false
    setDialog({ kind, open: true })
  }

  function closeDialog() {
    setDialog((current) => current && { ...current, open: false })
  }

  function finishReview() {
    setDialog(null)
    if (trigger.current?.isConnected) trigger.current.focus()
    else heading.current?.focus()
    if (reviewSubmitted.current) dialogAction?.()
  }

  function submitReview() {
    if (!dialog?.open || !canReview || !dialogAction || reviewSubmitted.current) return

    reviewSubmitted.current = true
    closeDialog()
  }

  return (
    <article aria-labelledby={titleId} className="didrah-decision-card" data-density={density} data-surface={surface} dir="rtl">
      <header className="didrah-decision-header">
        <h3 id={titleId} ref={heading} tabIndex={-1}><bdi>{decision.title}</bdi></h3>
        <div className="didrah-decision-header-meta">
          {decision.version && <span className="didrah-decision-label">نسخهٔ <bdi>{decision.version}</bdi></span>}
          <span className="didrah-decision-status" data-status={status}>{decisionCardStatusLabels[status]}</span>
        </div>
      </header>

      <div className="didrah-decision-recommendation">
        <p className="didrah-decision-label">اقدام پیشنهادی</p>
        <p className="didrah-decision-action-text">{decision.recommendedAction}</p>
        {decision.summary && <p className="didrah-decision-summary">{decision.summary}</p>}
        <p className="didrah-decision-scope">دامنهٔ اثر: <bdi>{decision.scope}</bdi></p>
      </div>

      <DecisionFacts items={[
        ['اثر برآوردی', decision.estimatedImpact],
        ['اطمینان', decision.confidence],
        ['ریسک', decision.risk],
      ]} />

      {(hasExecutionDetails || !!decision.evidence?.length || !!decision.alternatives?.length) && (
        <div className="didrah-decision-disclosures">
          {hasExecutionDetails && (
            <DecisionDetails label="جزئیات اجرا" defaultExpanded={defaultExpanded}>
              <DecisionFacts items={executionFacts} />
              {!!decision.successCriteria?.length && (
                <div>
                  <p className="didrah-decision-label">معیارهای موفقیت</p>
                  <DecisionList items={decision.successCriteria} />
                </div>
              )}
            </DecisionDetails>
          )}
          {!!decision.evidence?.length && (
            <DecisionDetails label="شواهد پشتیبان" defaultExpanded={defaultExpanded}>
              <DecisionList items={decision.evidence} />
            </DecisionDetails>
          )}
          {!!decision.alternatives?.length && (
            <DecisionDetails label="گزینه‌های جایگزین" defaultExpanded={defaultExpanded}>
              <DecisionList items={decision.alternatives} />
            </DecisionDetails>
          )}
        </div>
      )}

      {canReview && (onConfirm || onRevise || onReject) && (
        <footer className="didrah-decision-actions">
          {onConfirm && (
            <Button type="primary" aria-haspopup="dialog" onClick={(event) => openDialog('confirm', event.currentTarget)}>تأیید</Button>
          )}
          {onRevise && <Button onClick={onRevise}>اصلاح تصمیم</Button>}
          {onReject && (
            <Button type="text" aria-haspopup="dialog" onClick={(event) => openDialog('reject', event.currentTarget)}>رد پیشنهاد</Button>
          )}
        </footer>
      )}

      {dialog && (
        <Modal
          open={dialog.open}
          title={reviewLabels[dialog.kind].title}
          centered
          closable={false}
          transitionName=""
          maskTransitionName=""
          mask={{ closable: false }}
          focusable={{ focusTriggerAfterClose: false }}
          modalRender={(content) => <div onKeyDown={wrapReviewFocus}>{content}</div>}
          onCancel={closeDialog}
          afterClose={finishReview}
          afterOpenChange={(open) => {
            if (open) cancelButton.current?.focus()
          }}
          footer={[
            <Button key="cancel" ref={cancelButton} onClick={closeDialog}>انصراف</Button>,
            <Button
              key="apply"
              type="primary"
              danger={dialog.kind === 'reject'}
              disabled={!dialog.open || !canReview || !dialogAction}
              onClick={submitReview}
            >
              {reviewLabels[dialog.kind].action}
            </Button>,
          ]}
        >
          <div className="didrah-decision-review" dir="rtl">
            <div>
              <p className="didrah-decision-action-text"><bdi>{decision.title}</bdi></p>
              {decision.version && <p className="didrah-decision-label">نسخهٔ <bdi>{decision.version}</bdi></p>}
            </div>
            <DecisionFacts items={[
              ['دامنهٔ اثر', decision.scope],
              ['اقدام پیشنهادی', decision.recommendedAction],
            ]} />
            {!!decision.proposedChanges?.length && (
              <div>
                <p className="didrah-decision-label">تغییرهای پیشنهادی</p>
                <DecisionList items={decision.proposedChanges} />
              </div>
            )}
            {dialog.kind === 'confirm' && !!decision.successCriteria?.length && (
              <div>
                <p className="didrah-decision-label">معیارهای موفقیت</p>
                <DecisionList items={decision.successCriteria} />
              </div>
            )}
            {reviewNotice && <p className="didrah-decision-review-notice">{reviewNotice}</p>}
          </div>
        </Modal>
      )}
    </article>
  )
}
