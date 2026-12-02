import { SunOutlined } from '@ant-design/icons'
import { Button } from 'antd'
import { useId } from 'react'
import type { Ref } from 'react'
import { Panel, SectionHeader } from '../../shared/design-system/patterns/Panel'
import { PanelState } from '../../shared/design-system/patterns/PanelState'
import { MorningBrief } from './MorningBrief'
import type { MorningBriefReport } from './MorningBrief'

type HybridEntryProps = {
  headingRef: Ref<HTMLHeadingElement>
  brief?: MorningBriefReport
  briefOpen: boolean
  onToggleBrief: () => void
  questions: readonly string[]
  onChooseQuestion: (question: string) => void
}

export function HybridEntry({ headingRef, brief, briefOpen, onToggleBrief, questions, onChooseQuestion }: HybridEntryProps) {
  const briefId = useId()
  const questionsId = useId()

  return (
    <div className="didrah-assistant-entry">
      <header>
        <h1 ref={headingRef} tabIndex={-1}>دستیار هوشمند دیدراه</h1>
        <p>دربارهٔ عملکرد، سفارش‌ها یا کارهای نیازمند پیگیری بپرسید.</p>
      </header>

      <Panel density="compact">
        <SectionHeader
          level={2}
          title="گزارش صبحگاهی"
          description="اولویت‌ها و موارد نیازمند پیگیری را مرور کنید."
          actions={
            <Button
              type="primary"
              icon={<SunOutlined aria-hidden />}
              aria-expanded={briefOpen}
              aria-controls={briefId}
              onClick={onToggleBrief}
            >
              {briefOpen ? 'بستن گزارش' : 'مشاهدهٔ گزارش'}
            </Button>
          }
        />
        <div id={briefId} hidden={!briefOpen}>
          {briefOpen && (brief
            ? <MorningBrief report={brief} />
            : <PanelState kind="empty" title="گزارش صبحگاهی در دسترس نیست." />)}
        </div>
      </Panel>

      <section aria-labelledby={questionsId}>
        <SectionHeader id={questionsId} level={2} title="پرسش‌های پیشنهادی" />
        <ul className="didrah-assistant-questions">
          {questions.map((question) => (
            <li key={question}>
              <Button onClick={() => onChooseQuestion(question)}>{question}</Button>
            </li>
          ))}
        </ul>
      </section>
    </div>
  )
}
