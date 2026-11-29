import { useId, useLayoutEffect, useRef, useState } from 'react'
import type { CSSProperties } from 'react'
import { DecisionCard } from './DecisionCard'
import type { DecisionCardData, DecisionCardStatus } from './DecisionCard'
import { LuminousChatComposer } from './LuminousChatComposer'
import type { LuminousChatComposerHandle, LuminousChatComposerProps } from './LuminousChatComposer'
import './decision-composer.css'

export type DecisionComposerItem = {
  id: string
  data: DecisionCardData
  status: DecisionCardStatus
}

export type DecisionContextReference = Pick<DecisionCardData, 'title' | 'version'>

type DecisionComposerProps = {
  activeDecision?: DecisionComposerItem
  decisionContext?: DecisionContextReference
  composer: Omit<LuminousChatComposerProps, 'ref' | 'surface' | 'contextAttachment' | 'onRemoveContextAttachment'>
  cardDensity?: 'regular' | 'compact'
  reviewNotice?: string
  onConfirm?: (decision: DecisionComposerItem) => void
  onReject?: (decision: DecisionComposerItem) => void
  onRevise?: (decision: DecisionComposerItem) => void
  onRemoveDecisionContext?: () => void
}

type Frame = { path: string; width: number; height: number; join: number }

function measureFrame(host: HTMLElement, card: HTMLElement): Frame | undefined {
  const { width, height } = host.getBoundingClientRect()
  const cardBox = card.getBoundingClientRect()
  const join = cardBox.height
  if (width <= 0 || join <= 0 || height <= join) return

  // Keep the stroke inside the measured bounds. Its shoulders use the actual side insets.
  const left = 0.5
  const right = width - 0.5
  const top = 0.5
  const bottom = height - 0.5
  const inset = (width - cardBox.width) / 2
  const cardLeft = left + inset
  const cardRight = right - inset
  const cardRadius = Math.min(parseFloat(getComputedStyle(card).borderTopLeftRadius), cardBox.width / 2 - 0.5)
  const composerRadius = Math.min(parseFloat(getComputedStyle(host).borderBottomLeftRadius), (height - join) / 2, right / 2)
  const turn = Math.min(inset * 0.66, composerRadius / 2)
  const upper = join - turn
  const lower = join + turn
  const startControl = join - turn * 0.4
  const endControl = join + turn * 0.4
  const leftMiddle = left + inset / 2
  const rightMiddle = right - inset / 2
  const path = [
    `M ${cardLeft + cardRadius} ${top} H ${cardRight - cardRadius}`,
    `A ${cardRadius} ${cardRadius} 0 0 1 ${cardRight} ${top + cardRadius} V ${upper}`,
    `C ${cardRight} ${startControl} ${rightMiddle - inset * 0.3} ${join} ${rightMiddle} ${join}`,
    `C ${rightMiddle + inset * 0.3} ${join} ${right} ${endControl} ${right} ${lower}`,
    `V ${bottom - composerRadius} A ${composerRadius} ${composerRadius} 0 0 1 ${right - composerRadius} ${bottom}`,
    `H ${left + composerRadius} A ${composerRadius} ${composerRadius} 0 0 1 ${left} ${bottom - composerRadius}`,
    `V ${lower} C ${left} ${endControl} ${leftMiddle - inset * 0.3} ${join} ${leftMiddle} ${join}`,
    `C ${leftMiddle + inset * 0.3} ${join} ${cardLeft} ${startControl} ${cardLeft} ${upper}`,
    `V ${top + cardRadius} A ${cardRadius} ${cardRadius} 0 0 1 ${cardLeft + cardRadius} ${top} Z`,
  ].join(' ')
  return { path, width, height, join }
}

function ConnectedFrame({ frame }: { frame: Frame }) {
  const id = useId()
  const outline = `${id}-outline`
  const face = `${id}-face`
  const rim = `${id}-rim`

  return (
    <div className="didrah-decision-composer-frame" aria-hidden="true" style={{ '--decision-composer-join': `${frame.join}px` } as CSSProperties}>
      <svg className="didrah-decision-composer-defs" width="0" height="0" focusable="false">
        <defs>
          <path id={outline} d={frame.path} />
          <clipPath id={face}><use href={`#${outline}`} /></clipPath>
          <mask id={rim} maskUnits="userSpaceOnUse" x="0" y="0" width={frame.width} height={frame.height}>
            <use href={`#${outline}`} fill="none" stroke="white" />
          </mask>
        </defs>
      </svg>
      <div className="didrah-decision-composer-face" style={{ clipPath: `url("#${face}")` }} />
      <div className="didrah-decision-composer-rim" style={{ maskImage: `url("#${rim}")` }} />
    </div>
  )
}

export function DecisionComposer({
  activeDecision,
  decisionContext,
  composer,
  cardDensity,
  reviewNotice,
  onConfirm,
  onReject,
  onRevise,
  onRemoveDecisionContext,
}: DecisionComposerProps) {
  const host = useRef<HTMLDivElement>(null)
  const card = useRef<HTMLDivElement>(null)
  const editor = useRef<LuminousChatComposerHandle>(null)
  const [frame, setFrame] = useState<Frame>()
  const hasDecision = activeDecision !== undefined
  const connected = hasDecision && frame !== undefined

  useLayoutEffect(() => {
    const hostElement = host.current
    const cardElement = card.current
    if (!hasDecision || !hostElement || !cardElement) return

    const updateFrame = () => {
      const next = measureFrame(hostElement, cardElement)
      setFrame((current) => current?.path === next?.path ? current : next)
    }

    updateFrame()
    const observer = new ResizeObserver(updateFrame)
    observer.observe(hostElement)
    observer.observe(cardElement)
    return () => observer.disconnect()
  }, [hasDecision])

  function applyAction(action: (decision: DecisionComposerItem) => void, decision: DecisionComposerItem) {
    action(decision)
    editor.current?.focusEditor()
  }

  return (
    <div className="didrah-decision-composer didrah-composer-skin" ref={host} dir="rtl">
      {connected && <ConnectedFrame frame={frame} />}
      {activeDecision && (
        <div className="didrah-decision-composer-card" ref={card}>
          <DecisionCard
            key={JSON.stringify([activeDecision.id, activeDecision.data.version])}
            decision={activeDecision.data}
            status={activeDecision.status}
            density={cardDensity}
            surface={connected ? 'connected' : 'standalone'}
            reviewNotice={reviewNotice}
            onConfirm={onConfirm && (() => applyAction(onConfirm, activeDecision))}
            onReject={onReject && (() => applyAction(onReject, activeDecision))}
            onRevise={onRevise && (() => applyAction(onRevise, activeDecision))}
          />
        </div>
      )}
      <LuminousChatComposer
        {...composer}
        ref={editor}
        surface={connected ? 'connected' : 'standalone'}
        contextAttachment={decisionContext && {
          label: 'مرجع تصمیم',
          title: decisionContext.title,
          detail: decisionContext.version ? `نسخهٔ ${decisionContext.version}` : undefined,
        }}
        onRemoveContextAttachment={onRemoveDecisionContext}
      />
    </div>
  )
}
