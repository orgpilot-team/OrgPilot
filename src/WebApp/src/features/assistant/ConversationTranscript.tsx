import { CopyOutlined } from '@ant-design/icons'
import { App, Button } from 'antd'
import type { ReactNode } from 'react'
import { AnalyticalResponse } from './AnalyticalResponse'
import type { AnalyticalAnswer } from './AnalyticalResponse'

export type MessageText = string | readonly (string | { strong: string })[]

export type MessageBlock =
  | { kind: 'heading'; text: string }
  | { kind: 'paragraph'; text: MessageText }
  | { kind: 'list'; items: readonly MessageText[] }

export type ConversationMessage = Readonly<{
  id: string
  time?: string
  presentation?: ReactNode
  blocks: readonly MessageBlock[]
} & ({ author: 'manager'; analysis?: never } | { author: 'assistant'; analysis?: AnalyticalAnswer })>

type ConversationTranscriptProps = {
  messages: readonly ConversationMessage[]
  decisionPreview?: { messageId: string; controls: ReactNode }
}

function renderText(text: MessageText) {
  return typeof text === 'string' ? text : text.map((part, index) => (
    typeof part === 'string' ? part : <strong key={index}>{part.strong}</strong>
  ))
}

function plainText(text: MessageText): string {
  return typeof text === 'string' ? text : text.map((part) => (
    typeof part === 'string' ? part : part.strong
  )).join('')
}

function renderBlock(block: MessageBlock, index: number) {
  switch (block.kind) {
    case 'heading':
      return <h3 key={index}>{block.text}</h3>
    case 'paragraph':
      return <p key={index}>{renderText(block.text)}</p>
    case 'list':
      return <ul key={index}>{block.items.map((item, itemIndex) => <li key={itemIndex}>{renderText(item)}</li>)}</ul>
  }
}

export function ConversationTranscript({ messages, decisionPreview }: ConversationTranscriptProps) {
  const { message: feedback } = App.useApp()

  async function copyResponse(blocks: readonly MessageBlock[]) {
    const text = blocks.map((block) => block.kind === 'list'
      ? block.items.map((item) => `• ${plainText(item)}`).join('\n')
      : plainText(block.text)).join('\n\n')

    try {
      await navigator.clipboard.writeText(text)
      void feedback.success('پاسخ کپی شد.')
    } catch {
      void feedback.error('کپی پاسخ انجام نشد.')
    }
  }

  return (
    <div className="didrah-assistant-transcript">
      <ol className="didrah-assistant-messages" role="list">
        {messages.map(({ id, author, time, blocks, analysis, presentation }) => (
          <li key={id} className="didrah-assistant-message" data-author={author}>
            <div className="didrah-assistant-message-byline">
              <h2>{author === 'assistant' ? 'دستیار دیدراه' : 'مدیر'}</h2>
              {time && <time dateTime={time} dir="ltr">{time.replace(/[0-9]/g, (digit) => '۰۱۲۳۴۵۶۷۸۹'[Number(digit)])}</time>}
            </div>
            <div className="didrah-assistant-message-content">{blocks.map(renderBlock)}</div>
            {decisionPreview?.messageId === id && decisionPreview.controls}
            {analysis && <AnalyticalResponse answer={analysis} />}
            {presentation}
            {author === 'assistant' && (
              <Button
                type="text"
                size="small"
                aria-label="کپی متن پاسخ"
                title="کپی متن پاسخ"
                icon={<CopyOutlined aria-hidden />}
                onClick={() => void copyResponse(blocks)}
              />
            )}
          </li>
        ))}
      </ol>
    </div>
  )
}
