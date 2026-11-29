import { useCallback, useImperativeHandle, useRef, useState } from 'react'
import type { ChangeEvent, DragEvent, FormEvent, KeyboardEvent, MouseEvent, Ref } from 'react'
import './luminous-chat-composer.css'

export type LuminousChatAttachment = {
  id: string
  name: string
  file?: File
  imagePreviewUrl?: string
}

export type LuminousChatContextAttachment = {
  label: string
  title: string
  detail?: string
}

export type LuminousChatComposerHandle = { focusEditor: () => void }

export type LuminousChatComposerProps = {
  ref?: Ref<LuminousChatComposerHandle>
  value: string
  attachments: readonly LuminousChatAttachment[]
  contextAttachment?: LuminousChatContextAttachment
  surface?: 'standalone' | 'connected'
  placeholder?: string
  accept?: string
  disabled?: boolean
  submissionDisabled?: boolean
  processing?: boolean
  onChange: (value: string) => void
  onFilesSelected?: (files: readonly File[]) => void
  onRemoveAttachment?: (id: string) => void
  onRemoveContextAttachment?: () => void
  onSubmit?: (value: string, attachments: readonly LuminousChatAttachment[]) => void
  onStop?: () => void
}

const formatBytes = new Intl.NumberFormat('fa-IR', { style: 'unit', unit: 'byte' })

function AttachmentImage({ file, previewUrl }: { file?: File; previewUrl?: string }) {
  const loadPreview = useCallback((image: HTMLImageElement | null) => {
    if (!image || previewUrl || !file) return

    const url = URL.createObjectURL(file)
    image.hidden = false
    image.src = url
    return () => URL.revokeObjectURL(url)
  }, [file, previewUrl])

  return <img ref={loadPreview} src={previewUrl} alt="" onError={(event) => { event.currentTarget.hidden = true }} />
}

function attachmentType(file: File) {
  if (file.type) return file.type
  const extensionIndex = file.name.lastIndexOf('.')
  return (extensionIndex > 0 ? file.name.slice(extensionIndex + 1).toUpperCase() : '') || 'نوع نامشخص'
}

function RemoveAttachmentButton({ label, disabled, onClick }: {
  label: string
  disabled: boolean
  onClick: () => void
}) {
  return (
    <button
      type="button"
      className="didrah-composer-remove"
      aria-label={label}
      disabled={disabled}
      onClick={onClick}
    >
      <svg viewBox="0 0 16 16" fill="none" aria-hidden="true">
        <path d="m4 4 8 8m0-8-8 8" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" />
      </svg>
    </button>
  )
}

export function LuminousChatComposer({
  ref,
  value,
  attachments,
  contextAttachment,
  surface = 'standalone',
  placeholder = 'پیام خود را بنویسید…',
  accept,
  disabled = false,
  submissionDisabled = false,
  processing = false,
  onChange,
  onFilesSelected,
  onRemoveAttachment,
  onRemoveContextAttachment,
  onSubmit,
  onStop,
}: LuminousChatComposerProps) {
  const editor = useRef<HTMLTextAreaElement>(null)
  const picker = useRef<HTMLInputElement>(null)
  const attachButton = useRef<HTMLButtonElement>(null)
  const composing = useRef(false)
  const dragDepth = useRef(0)
  const [dragging, setDragging] = useState(false)
  const canAttach = !disabled && Boolean(onFilesSelected)
  const canSubmit = !disabled && !submissionDisabled && !processing && (value.trim().length > 0 || attachments.length > 0)

  useImperativeHandle(ref, () => ({ focusEditor: () => editor.current?.focus() }), [])

  function submitDraft() {
    if (!onSubmit || !canSubmit || composing.current) return

    onSubmit(value, attachments)
    editor.current?.focus()
  }

  function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    submitDraft()
  }

  function focusEditorFromSurface(event: MouseEvent<HTMLFormElement>) {
    const target = event.target
    if (!disabled && target instanceof Element && !target.closest('textarea, button, input')) {
      editor.current?.focus()
    }
  }

  function handleEditorKeyDown(event: KeyboardEvent<HTMLTextAreaElement>) {
    if (!onSubmit || submissionDisabled) return
    if (event.key !== 'Enter' || event.shiftKey || event.altKey || event.ctrlKey || event.metaKey) return
    // Some browsers report the IME commit as key code 229 after compositionend.
    if (composing.current || event.nativeEvent.isComposing || event.nativeEvent.keyCode === 229) return

    event.preventDefault()
    if (!event.repeat) submitDraft()
  }

  function handleFiles(event: ChangeEvent<HTMLInputElement>) {
    const files = Array.from(event.currentTarget.files ?? [])
    event.currentTarget.value = ''
    addFiles(files)
  }

  function addFiles(files: readonly File[]) {
    if (canAttach && files.length > 0) onFilesSelected?.(files)
  }

  function enterFileDrag(event: DragEvent<HTMLFormElement>) {
    if (!event.dataTransfer.types.includes('Files')) return

    dragDepth.current += 1
    setDragging(true)
  }

  function leaveFileDrag() {
    dragDepth.current = Math.max(0, dragDepth.current - 1)
    if (!dragDepth.current) setDragging(false)
  }

  function allowFileDrop(event: DragEvent<HTMLFormElement>) {
    if (!event.dataTransfer.types.includes('Files')) return

    event.preventDefault()
    event.dataTransfer.dropEffect = canAttach ? 'copy' : 'none'
  }

  function dropFiles(event: DragEvent<HTMLFormElement>) {
    const files = Array.from(event.dataTransfer.files)
    if (!files.length && !event.dataTransfer.types.includes('Files')) return

    event.preventDefault()
    dragDepth.current = 0
    setDragging(false)
    addFiles(files)
  }

  function removeAttachment(id: string) {
    onRemoveAttachment?.(id)
    if (canAttach) attachButton.current?.focus()
    else editor.current?.focus()
  }

  function stopGeneration(event: MouseEvent<HTMLButtonElement>) {
    // The control can become a submit button before the click completes.
    event.preventDefault()
    onStop?.()
    editor.current?.focus()
  }

  return (
    <div className="didrah-chat-composer didrah-composer-skin" data-surface={surface} lang="fa" dir="rtl">
      <form
        className="didrah-composer-form"
        aria-label="نوشتن پیام"
        data-disabled={disabled}
        data-file-drag={canAttach && dragging}
        onClick={focusEditorFromSurface}
        onSubmit={handleSubmit}
        onDragEnter={enterFileDrag}
        onDragLeave={leaveFileDrag}
        onDragOver={allowFileDrop}
        onDrop={dropFiles}
      >
        <div className="didrah-composer-editor" data-value={value}>
          <textarea
            ref={editor}
            className="didrah-composer-message didrah-scrollbar"
            aria-label="متن پیام"
            rows={2}
            placeholder={placeholder}
            value={value}
            disabled={disabled}
            onChange={(event) => onChange(event.currentTarget.value)}
            onKeyDown={handleEditorKeyDown}
            onCompositionStart={() => { composing.current = true }}
            onCompositionEnd={() => { composing.current = false }}
            onBlur={() => { composing.current = false }}
          />
        </div>
        {(contextAttachment || attachments.length > 0) && (
          <ul className="didrah-composer-attachments didrah-scrollbar" aria-label="پیوست‌ها">
            {contextAttachment && (
              <li className="didrah-composer-context">
                <span className="didrah-composer-file-info">
                  <bdi title={contextAttachment.title}>{contextAttachment.title}</bdi>
                  <span className="didrah-composer-file-details">
                    <span>{contextAttachment.label}</span>
                    {contextAttachment.detail && <> · <bdi>{contextAttachment.detail}</bdi></>}
                  </span>
                </span>
                <RemoveAttachmentButton
                  label={`حذف ${contextAttachment.label} ${contextAttachment.title}`}
                  disabled={disabled || !onRemoveContextAttachment}
                  onClick={() => {
                    onRemoveContextAttachment?.()
                    editor.current?.focus()
                  }}
                />
              </li>
            )}
            {attachments.map(({ id, name, file, imagePreviewUrl }) => (
              <li key={id} className="didrah-composer-file">
                {(imagePreviewUrl || file?.type.startsWith('image/')) && (
                  <AttachmentImage key={imagePreviewUrl} previewUrl={imagePreviewUrl} file={file} />
                )}
                <span className="didrah-composer-file-info">
                  <bdi title={name}>{name}</bdi>
                  {file && (
                    <span className="didrah-composer-file-details">
                      <bdi>{attachmentType(file)}</bdi>
                      {' · '}{formatBytes.format(file.size)}
                    </span>
                  )}
                </span>
                <RemoveAttachmentButton
                  label={`حذف پیوست ${name}`}
                  disabled={disabled || !onRemoveAttachment}
                  onClick={() => removeAttachment(id)}
                />
              </li>
            ))}
          </ul>
        )}
        <div className="didrah-composer-actions">
          <button
            ref={attachButton}
            className="didrah-composer-attach"
            type="button"
            aria-label="افزودن پیوست"
            disabled={!canAttach}
            onClick={() => picker.current?.click()}
          >
            <svg viewBox="0 0 40 40" fill="none" aria-hidden="true">
              <path
                d="M32.3 20.5 20 32.8c-3.7 3.7-8.1 3.5-11.3.3-3.2-3.1-3.5-7.3 0-10.8L24.1 6.9c2.2-2.2 5.1-2.4 7.1-.4 2.1 2 2 5-.1 7.1L15.9 29c-1.1 1.1-2.5 1.2-3.5.2s-1-2.5.1-3.6l12.4-12.5"
                stroke="currentColor"
                strokeWidth="2.7"
                strokeLinecap="round"
                strokeLinejoin="round"
              />
            </svg>
          </button>
          <input ref={picker} type="file" accept={accept} multiple hidden disabled={!canAttach} onChange={handleFiles} />
          <button
            className="didrah-composer-send"
            type={processing ? 'button' : 'submit'}
            aria-label={processing ? 'توقف تولید پاسخ' : 'ارسال پیام'}
            disabled={disabled || (processing ? !onStop : !onSubmit || !canSubmit)}
            onClick={processing ? stopGeneration : undefined}
          >
            <svg viewBox="0 0 40 40" fill="none" aria-hidden="true">
              {processing ? (
                <rect x="10" y="10" width="20" height="20" rx="3" fill="currentColor" />
              ) : (
                <>
                  <path
                    d="M8.5 7.5 35.1 20.3 8.5 32.9l4.6-12.6L8.5 7.5Zm4.6 12.8h22"
                    stroke="currentColor"
                    strokeWidth="2.55"
                    strokeLinecap="round"
                    strokeLinejoin="round"
                  />
                  <path d="M32.7 2.7c.5 2.9 2.1 4.5 5 5.1-2.9.5-4.5 2.1-5 5-.6-2.9-2.2-4.5-5.1-5 2.9-.6 4.5-2.2 5.1-5.1Z" fill="currentColor" />
                </>
              )}
            </svg>
          </button>
        </div>
        <span className="didrah-composer-status" role="status">
          {processing ? 'در حال تولید پاسخ…' : ''}
        </span>
      </form>
    </div>
  )
}
