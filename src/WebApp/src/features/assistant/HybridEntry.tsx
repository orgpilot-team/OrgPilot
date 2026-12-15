import { Button } from 'antd'
import { useId } from 'react'
import type { Ref } from 'react'
import { SectionHeader } from '../../shared/design-system/patterns/Panel'

type HybridEntryProps = Readonly<{
  headingRef: Ref<HTMLHeadingElement>
  questions: readonly string[]
  onChooseQuestion: (question: string) => void
}>

export function HybridEntry({ headingRef, questions, onChooseQuestion }: HybridEntryProps) {
  const questionsId = useId()

  return (
    <div className="didrah-assistant-entry">
      <header>
        <h2 ref={headingRef} tabIndex={-1}>دستیار هوشمند دیدراه</h2>
        <p>دربارهٔ عملکرد، سفارش‌ها یا کارهای نیازمند پیگیری بپرسید.</p>
      </header>
      <section aria-labelledby={questionsId}>
        <SectionHeader id={questionsId} level={2} title="پرسش‌های پیشنهادی" />
        <ul className="didrah-assistant-questions">
          {questions.map(question => (
            <li key={question}>
              <Button onClick={() => onChooseQuestion(question)}>{question}</Button>
            </li>
          ))}
        </ul>
      </section>
    </div>
  )
}
