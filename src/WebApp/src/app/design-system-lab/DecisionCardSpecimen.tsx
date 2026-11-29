import { Button, Select } from 'antd'
import { useRef, useState } from 'react'
import { decisionCardStatusLabels } from '../../shared/design-system/patterns/DecisionCard'
import type { DecisionCardStatus } from '../../shared/design-system/patterns/DecisionCard'
import { DecisionComposer } from '../../shared/design-system/patterns/DecisionComposer'
import type { DecisionComposerItem, DecisionContextReference } from '../../shared/design-system/patterns/DecisionComposer'
import type { LuminousChatAttachment } from '../../shared/design-system/patterns/LuminousChatComposer'
import { decisionCardExamples, revisedOrderDecision } from './decision-card-specimen-data'
import './decision-card-specimen.css'

type Scenario = keyof typeof decisionCardExamples
type PreviewWidth = 'narrow' | 'wide'

const scenarioOptions = [
  { value: 'orders', label: 'سفارش‌های معوق' },
  { value: 'inventory', label: 'تأمین موجودی' },
  { value: 'sales', label: 'بهبود فروش' },
] satisfies { value: Scenario; label: string }[]

const statusOptions = Object.entries(decisionCardStatusLabels).map(([value, label]) => ({ value, label }))
const widthOptions = [
  { value: 'narrow', label: 'باریک' },
  { value: 'wide', label: 'عریض' },
] satisfies { value: PreviewWidth; label: string }[]

const previewNotice = 'این نمونه فقط برای بررسی ظاهر و تعامل است. هیچ تصمیمی ثبت یا اجرا نمی‌شود.'

function proposedDecision(scenario: Scenario): DecisionComposerItem {
  return { id: scenario, status: 'proposed', data: decisionCardExamples[scenario] }
}

export function DecisionCardSpecimen() {
  const [scenario, setScenario] = useState<Scenario>('orders')
  const [width, setWidth] = useState<PreviewWidth>('wide')
  const [activeDecision, setActiveDecision] = useState<DecisionComposerItem | undefined>(() => proposedDecision('orders'))
  const [decisionContext, setDecisionContext] = useState<DecisionContextReference>()
  const [value, setValue] = useState('')
  const [attachments, setAttachments] = useState<readonly LuminousChatAttachment[]>([])
  const [feedback, setFeedback] = useState('')
  const nextAttachmentId = useRef(0)

  function showDecision(item: DecisionComposerItem) {
    setActiveDecision(item)
    setDecisionContext(undefined)
    setFeedback('')
  }

  function reviewComplete(message: string) {
    setActiveDecision(undefined)
    setFeedback(message)
  }

  function reviseDecision(item: DecisionComposerItem) {
    setDecisionContext({ title: item.data.title, version: item.data.version })
    reviewComplete('مرجع تصمیم به پیش‌نویس اضافه شد. اصلاح موردنظر را در کادر پیام بنویسید.')
  }

  function addFiles(files: readonly File[]) {
    const added = files.map((file) => ({ id: String(nextAttachmentId.current++), name: file.name, file }))
    setAttachments((current) => [...current, ...added])
  }

  return (
    <div className="lab-decision-specimen">
      <p className="lab-decision-note">{previewNotice}</p>
      <div className="lab-decision-controls">
        <div>
          <label htmlFor="lab-decision-scenario">سناریو</label>
          <Select<Scenario>
            id="lab-decision-scenario"
            value={scenario}
            options={scenarioOptions}
            onChange={(value) => {
              setScenario(value)
              showDecision(proposedDecision(value))
            }}
          />
        </div>
        <div>
          <label htmlFor="lab-decision-preview">عرض کادر پیام</label>
          <Select<PreviewWidth> id="lab-decision-preview" value={width} options={widthOptions} onChange={setWidth} />
        </div>
        <div>
          <label htmlFor="lab-decision-status">وضعیت پیش‌نمایش</label>
          <Select<DecisionCardStatus>
            id="lab-decision-status"
            value={activeDecision?.status}
            placeholder="کارت بسته است"
            disabled={!activeDecision}
            options={statusOptions}
            onChange={(status) => setActiveDecision((current) => current && { ...current, status })}
          />
        </div>
      </div>
      <div className="lab-decision-lab-actions" role="group" aria-label="کنترل‌های نمونهٔ تصمیم">
        {activeDecision ? (
          <Button onClick={() => reviewComplete('')}>بستن کارت نمونه</Button>
        ) : (
          <Button onClick={() => showDecision(proposedDecision(scenario))}>نمایش تصمیم نمونه</Button>
        )}
        {scenario === 'orders' && (
          <Button onClick={() => showDecision({ ...proposedDecision('orders'), data: revisedOrderDecision })}>
            نمایش نسخهٔ اصلاح‌شدهٔ نمونه
          </Button>
        )}
        <Button onClick={() => addFiles([new File(['# یادداشت آماده‌سازی سفارش‌ها'], 'order-notes.md', { type: 'text/markdown' })])}>
          افزودن فایل نمونه
        </Button>
      </div>
      <div className="lab-decision-preview" data-width={width}>
        <DecisionComposer
          activeDecision={activeDecision}
          decisionContext={decisionContext}
          cardDensity={width === 'narrow' ? 'compact' : 'regular'}
          reviewNotice={previewNotice}
          onConfirm={() => reviewComplete('پیش‌نمایش تأیید انجام شد.')}
          onReject={() => reviewComplete('پیش‌نمایش رد پیشنهاد انجام شد.')}
          onRevise={reviseDecision}
          onRemoveDecisionContext={() => {
            setDecisionContext(undefined)
            setFeedback('مرجع تصمیم از پیش‌نویس حذف شد.')
          }}
          composer={{
            value,
            attachments,
            submissionDisabled: true,
            onChange: setValue,
            onFilesSelected: addFiles,
            onRemoveAttachment: (id) => setAttachments((current) => current.filter((file) => file.id !== id)),
          }}
        />
        <div className="lab-decision-feedback" role="status">{feedback}</div>
      </div>
    </div>
  )
}
