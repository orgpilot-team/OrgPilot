import { Button } from 'antd'
import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'
import { useSearchParams } from 'react-router'
import { DecisionComposer } from '../../shared/design-system/patterns/DecisionComposer'
import type { DecisionComposerItem, DecisionContextReference } from '../../shared/design-system/patterns/DecisionComposer'
import type { LuminousChatAttachment } from '../../shared/design-system/patterns/LuminousChatComposer'
import { NavigationHistorySidebar } from '../../shared/design-system/patterns/NavigationHistorySidebar'
import type { NavigationHistoryGroup } from '../../shared/design-system/patterns/NavigationHistorySidebar'
import { assistantMorningBrief } from './assistant-brief-fixture'
import { assistantConversationPreviews } from './assistant-conversation-fixtures'
import { assistantDecisionExamples } from './assistant-decision-fixtures'
import { assistantHistoryGroups } from './assistant-history-fixtures'
import { ConversationTranscript } from './ConversationTranscript'
import { HybridEntry } from './HybridEntry'
import './assistant.css'

const suggestedQuestions: readonly string[] = [
  'کدام شاخص‌ها از هدف این هفته فاصله دارند؟',
  'کدام سفارش‌ها بیشتر از حد انتظار تأخیر داشته‌اند؟',
  'کدام اقدام‌های باز به پیگیری من نیاز دارند؟',
]

type Draft = Readonly<{
  text: string
  attachments: readonly LuminousChatAttachment[]
  decisionContext?: DecisionContextReference
}>

type DecisionVersion = 'original' | 'revised'
type DecisionPreview = Readonly<{ version?: DecisionVersion; feedback?: string }>

const emptyDraft: Draft = { text: '', attachments: [] }
const decisionComposerId = 'assistant-decision-composer'
const decisionReviewNotice = 'این تصمیم فقط برای پیش‌نمایش است. اقدامی ثبت یا اجرا نمی‌شود.'

export function AssistantPage() {
  const [searchParams, setSearchParams] = useSearchParams()
  const [groups, setGroups] = useState<readonly NavigationHistoryGroup[]>(assistantHistoryGroups)
  const [drafts, setDrafts] = useState<ReadonlyMap<string | null, Draft>>(() => new Map())
  const [decisionPreviews, setDecisionPreviews] = useState<ReadonlyMap<string, DecisionPreview>>(() => new Map())
  const heading = useRef<HTMLHeadingElement>(null)
  const focusNewEntry = useRef(false)
  const reviewRegion = useRef<HTMLDivElement>(null)
  const focusReview = useRef(false)
  const nextAttachmentId = useRef(0)
  const setEntryHeading = useCallback((node: HTMLHeadingElement | null) => {
    heading.current = node
    if (node && focusNewEntry.current) {
      focusNewEntry.current = false
      node.focus()
    }
  }, [])

  const requestedId = searchParams.get('conversation')
  const briefOpen = searchParams.get('view') === 'morning-brief'
  const activeItem = groups.flatMap((group) => group.items).find((item) => item.id === requestedId)
  const activeId = activeItem?.id ?? null
  const draft = drafts.get(activeId) ?? emptyDraft
  const decisionExample = activeId === null ? undefined : assistantDecisionExamples[activeId]
  const decisionPreview = activeId === null ? undefined : decisionPreviews.get(activeId)
  const decisionVersion = decisionPreview?.version
  const activeDecision = decisionVersion ? decisionExample?.[decisionVersion] : undefined
  const canPreviewRevision = decisionExample?.revised && draft.decisionContext !== undefined
    && draft.decisionContext.version === decisionExample.original.data.version
  const scrollableContent = activeItem ? 'متن گفت‌وگو' : briefOpen ? 'گزارش صبحگاهی و شروع گفت‌وگو' : undefined

  useLayoutEffect(() => {
    if (!focusReview.current || !activeDecision) return

    focusReview.current = false
    reviewRegion.current?.focus({ preventScroll: true })
  }, [activeDecision])

  useEffect(() => {
    if (requestedId === null || activeId !== null) return

    const next = new URLSearchParams(searchParams)
    next.delete('conversation')
    setSearchParams(next, { replace: true })
  }, [activeId, requestedId, searchParams, setSearchParams])

  function selectConversation(id: string | null) {
    if (requestedId === id && !briefOpen) return

    const next = new URLSearchParams(searchParams)
    if (id === null) next.delete('conversation')
    else next.set('conversation', id)
    if (briefOpen) next.delete('view')
    setSearchParams(next)
  }

  function toggleBrief() {
    const next = new URLSearchParams(searchParams)
    if (briefOpen) next.delete('view')
    else next.set('view', 'morning-brief')
    setSearchParams(next)
  }

  function updateDraft(update: (draft: Draft) => Draft) {
    setDrafts((current) => new Map(current).set(activeId, update(current.get(activeId) ?? emptyDraft)))
  }

  function setDraftText(text: string) {
    updateDraft((current) => ({ ...current, text }))
  }

  function addAttachments(files: readonly File[]) {
    const added = files.map((file) => ({ id: String(nextAttachmentId.current++), name: file.name, file }))
    updateDraft((current) => ({ ...current, attachments: [...current.attachments, ...added] }))
  }

  function removeAttachment(id: string) {
    updateDraft((current) => ({
      ...current,
      attachments: current.attachments.filter((attachment) => attachment.id !== id),
    }))
  }

  function updateDecisionPreview(preview: DecisionPreview) {
    if (activeId === null) return

    setDecisionPreviews((current) => new Map(current).set(activeId, preview))
  }

  function openDecision(version: DecisionVersion) {
    if (!decisionExample?.[version]) return

    focusReview.current = true
    updateDecisionPreview({ version })
  }

  function reviseDecision({ data: { title, version } }: DecisionComposerItem) {
    updateDraft((current) => ({ ...current, decisionContext: { title, version } }))
    updateDecisionPreview({ feedback: 'مرجع تصمیم به پیش‌نویس اضافه شد. اصلاح موردنظر را در کادر پیام بنویسید.' })
  }

  function renameConversation(id: string, title: string) {
    setGroups((current) => current.map((group) => ({
      ...group,
      items: group.items.map((item) => item.id === id ? { ...item, title } : item),
    })))
  }

  function removeConversation(id: string) {
    setGroups((current) => current.map((group) => ({
      ...group,
      items: group.items.filter((item) => item.id !== id),
    })))
    setDrafts((current) => {
      const next = new Map(current)
      next.delete(id)
      return next
    })
    setDecisionPreviews((current) => {
      if (!current.has(id)) return current

      const next = new Map(current)
      next.delete(id)
      return next
    })
  }

  return (
    <div className="didrah-assistant">
      <div className="didrah-assistant-conversation">
        {activeItem && (
          <header className="didrah-assistant-header">
            <h1 className="didrah-assistant-transcript-title" title={activeItem.title}><bdi>{activeItem.title}</bdi></h1>
            <span className="didrah-assistant-header-divider" aria-hidden="true" />
          </header>
        )}
        <div
          key={activeId}
          className="didrah-assistant-body didrah-scrollbar"
          role={scrollableContent ? 'region' : undefined}
          aria-label={scrollableContent}
          tabIndex={scrollableContent ? 0 : undefined}
        >
          {activeItem ? (
            <ConversationTranscript
              messages={assistantConversationPreviews[activeItem.id] ?? []}
              decisionPreview={decisionExample && {
                messageId: decisionExample.messageId,
                controls: (
                  <div className="didrah-assistant-decision-controls">
                    <Button
                      size="small"
                      aria-controls={decisionComposerId}
                      aria-expanded={Boolean(activeDecision)}
                      onClick={() => activeDecision ? updateDecisionPreview({}) : openDecision('original')}
                    >
                      {activeDecision ? 'بستن تصمیم نمونه' : 'بررسی پیشنهاد نمونه'}
                    </Button>
                    {canPreviewRevision && !activeDecision && (
                      <Button size="small" onClick={() => openDecision('revised')}>نمایش نسخهٔ اصلاح‌شدهٔ نمونه</Button>
                    )}
                    <span role="status">{decisionPreview?.feedback}</span>
                  </div>
                ),
              }}
            />
          ) : (
            <HybridEntry
              headingRef={setEntryHeading}
              brief={briefOpen ? assistantMorningBrief : undefined}
              onToggleBrief={toggleBrief}
              questions={suggestedQuestions}
              onChooseQuestion={setDraftText}
            />
          )}
        </div>
        <div
          id={decisionComposerId}
          ref={reviewRegion}
          className="didrah-assistant-composer"
          data-decision-open={Boolean(activeDecision)}
          tabIndex={activeDecision ? -1 : undefined}
          role={activeDecision ? 'region' : undefined}
          aria-label={activeDecision ? 'بررسی تصمیم نمونه و کادر پیام' : undefined}
        >
          <DecisionComposer
            activeDecision={activeDecision}
            decisionContext={draft.decisionContext}
            reviewNotice={decisionReviewNotice}
            onConfirm={() => updateDecisionPreview({ feedback: 'تأیید نمونه انجام شد.' })}
            onReject={() => updateDecisionPreview({ feedback: 'رد پیشنهاد نمونه انجام شد.' })}
            onRevise={reviseDecision}
            onRemoveDecisionContext={() => {
              updateDraft((current) => ({ ...current, decisionContext: undefined }))
              updateDecisionPreview({ version: decisionVersion, feedback: 'مرجع تصمیم از پیش‌نویس حذف شد.' })
            }}
            composer={{
              value: draft.text,
              attachments: draft.attachments,
              submissionDisabled: true,
              onChange: setDraftText,
              onFilesSelected: addAttachments,
              onRemoveAttachment: removeAttachment,
            }}
          />
          <p>ارسال پیام هنوز در دسترس نیست.</p>
        </div>
      </div>
      <NavigationHistorySidebar
        groups={groups}
        activeItemId={activeId}
        onSelect={selectConversation}
        onRename={renameConversation}
        onDelete={removeConversation}
        onNewChat={() => {
          focusNewEntry.current = activeItem !== undefined
          heading.current?.focus()
          selectConversation(null)
        }}
      />
    </div>
  )
}
