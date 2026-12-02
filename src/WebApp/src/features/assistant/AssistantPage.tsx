import { useRef, useState } from 'react'
import { useSearchParams } from 'react-router'
import { DecisionComposer } from '../../shared/design-system/patterns/DecisionComposer'
import { NavigationHistorySidebar } from '../../shared/design-system/patterns/NavigationHistorySidebar'
import type { NavigationHistoryGroup } from '../../shared/design-system/patterns/NavigationHistorySidebar'
import { HybridEntry } from './HybridEntry'
import './assistant.css'

const suggestedQuestions: readonly string[] = [
  'کدام شاخص‌ها از هدف این هفته فاصله دارند؟',
  'کدام سفارش‌ها بیشتر از حد انتظار تأخیر داشته‌اند؟',
  'کدام اقدام‌های باز به پیگیری من نیاز دارند؟',
]
const emptyHistory: readonly NavigationHistoryGroup[] = []

export function AssistantPage() {
  const [searchParams, setSearchParams] = useSearchParams()
  const [draft, setDraft] = useState('')
  const heading = useRef<HTMLHeadingElement>(null)
  const briefOpen = searchParams.get('view') === 'morning-brief'
  const conversationRequested = searchParams.has('conversation')

  function toggleBrief() {
    const next = new URLSearchParams(searchParams)
    if (briefOpen) next.delete('view')
    else next.set('view', 'morning-brief')
    setSearchParams(next)
  }

  function focusNewChat() {
    if (conversationRequested || briefOpen) {
      const next = new URLSearchParams(searchParams)
      next.delete('conversation')
      next.delete('view')
      setSearchParams(next)
    }
    heading.current?.focus()
  }

  return (
    <div className="didrah-assistant">
      <div className="didrah-assistant-conversation">
        <div
          className="didrah-assistant-body didrah-scrollbar"
          role={briefOpen ? 'region' : undefined}
          aria-label={briefOpen ? 'گزارش صبحگاهی و شروع گفت‌وگو' : undefined}
          tabIndex={briefOpen ? 0 : undefined}
        >
          <HybridEntry
            headingRef={heading}
            briefOpen={briefOpen}
            onToggleBrief={toggleBrief}
            questions={suggestedQuestions}
            onChooseQuestion={setDraft}
          />
        </div>
        <div className="didrah-assistant-composer">
          <DecisionComposer
            composer={{
              value: draft,
              attachments: [],
              submissionDisabled: true,
              onChange: setDraft,
            }}
          />
          <p>ارسال پیام، بارگذاری فایل و دریافت پاسخ دستیار در حال حاضر در دسترس نیست.</p>
        </div>
      </div>
      <NavigationHistorySidebar
        groups={emptyHistory}
        activeItemId={null}
        emptyMessage={conversationRequested ? 'گفت‌وگوی درخواستی در دسترس نیست.' : 'تاریخچهٔ گفت‌وگو در دسترس نیست.'}
        onNewChat={focusNewChat}
      />
    </div>
  )
}
