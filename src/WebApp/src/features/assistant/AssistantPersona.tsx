import { useEffect, useId, useRef, useState } from 'react'
import type { PointerEvent, Ref } from 'react'
import { primitiveColors as color } from '../../shared/design-system/tokens/primitives'
import './assistant-persona.css'

export type AssistantActivity = 'idle' | 'processing' | 'ready'
export type PersonaPosition = Readonly<{ x: number | null; y: number }>

type AssistantPersonaProps = Readonly<{
  ref?: Ref<HTMLButtonElement>
  activity: AssistantActivity
  disabled?: boolean
  position?: PersonaPosition
  onPositionChange: (position: PersonaPosition | undefined) => void
  onOpen: () => void
}>

type Point = { x: number; y: number }
type Grab = { id: number; start: Point; center: Point; moved: boolean }

const radius = 40
const expandedRadius = radius * 1.35
const peek = radius * 0.2
const margin = expandedRadius + 8

function constrain(value: number, size: number) {
  return size < margin * 2 ? size / 2 : Math.max(margin, Math.min(size - margin, value))
}

function viewport() {
  return { width: window.innerWidth, height: window.innerHeight }
}

function placement(position: PersonaPosition | undefined, { width, height }: ReturnType<typeof viewport>) {
  return {
    x: position?.x == null ? null : constrain(position.x, width),
    y: constrain(position?.y ?? height * 0.19 + radius, height),
  }
}

function dragPoint(grab: Grab, x: number, y: number) {
  const dx = x - grab.start.x
  const dy = y - grab.start.y
  if (!grab.moved && Math.hypot(dx, dy) < 6) return
  return { x: grab.center.x + dx, y: grab.center.y + dy }
}

function released(point: Point) {
  return { x: point.x <= margin + 22 ? null : point.x, y: point.y }
}

export function AssistantPersona({ ref, activity, disabled = false, position, onPositionChange, onOpen }: AssistantPersonaProps) {
  const id = useId()
  const body = useRef<HTMLSpanElement>(null)
  const grab = useRef<Grab | null>(null)
  const suppressClick = useRef(false)
  const [size, setSize] = useState(viewport)
  const [preview, setPreview] = useState<Point>()
  const [justDocked, setJustDocked] = useState(false)
  const { x, y } = placement(preview ?? position, size)

  useEffect(() => {
    const motion = window.matchMedia('(prefers-reduced-motion: reduce)')
    function resetCore() {
      body.current?.style.removeProperty('--look-x')
      body.current?.style.removeProperty('--look-y')
    }
    function followPointer(event: globalThis.PointerEvent) {
      if (event.pointerType !== 'mouse' || motion.matches || !body.current) return
      const bounds = body.current.getBoundingClientRect()
      const dx = event.clientX - bounds.left - bounds.width / 2
      const dy = event.clientY - bounds.top - bounds.height / 2
      const distance = Math.hypot(dx, dy, 180)
      body.current.style.setProperty('--look-x', String(dx / distance))
      body.current.style.setProperty('--look-y', String(dy / distance))
    }
    function resize() {
      setSize(viewport())
    }
    function syncVisibility() {
      body.current?.toggleAttribute('data-paused', document.hidden)
    }
    syncVisibility()
    document.addEventListener('visibilitychange', syncVisibility)
    motion.addEventListener('change', resetCore)
    window.addEventListener('resize', resize)
    window.addEventListener('pointermove', followPointer, { passive: true })
    window.addEventListener('blur', resetCore)
    document.addEventListener('mouseleave', resetCore)
    return () => {
      document.removeEventListener('visibilitychange', syncVisibility)
      motion.removeEventListener('change', resetCore)
      window.removeEventListener('resize', resize)
      window.removeEventListener('pointermove', followPointer)
      window.removeEventListener('blur', resetCore)
      document.removeEventListener('mouseleave', resetCore)
    }
  }, [])

  function start(event: PointerEvent<HTMLButtonElement>) {
    if (disabled || grab.current || !event.isPrimary || event.button !== 0) return
    event.currentTarget.setPointerCapture(event.pointerId)
    suppressClick.current = false
    grab.current = {
      id: event.pointerId, moved: false,
      start: { x: event.clientX, y: event.clientY },
      center: { x: x ?? margin, y },
    }
  }

  function move(event: PointerEvent<HTMLButtonElement>) {
    const current = grab.current
    if (!current || current.id !== event.pointerId) return
    const point = dragPoint(current, event.clientX, event.clientY)
    if (!point) return
    current.moved = true
    suppressClick.current = true
    setPreview(point)
  }

  function finish(event: PointerEvent<HTMLButtonElement>) {
    const current = grab.current
    if (!current || current.id !== event.pointerId) return
    grab.current = null
    setPreview(undefined)
    const point = dragPoint(current, event.clientX, event.clientY)
    if (event.type !== 'pointerup' || disabled) {
      suppressClick.current = true
      return
    }
    if (!point) return
    suppressClick.current = true
    const next = placement(released(point), size)
    setJustDocked(next.x === null)
    onPositionChange(next)
  }

  return (
    <button ref={ref} className="didrah-assistant-persona" type="button" disabled={disabled}
      style={{ left: x === null ? 0 : x - radius, top: y - radius,
        width: x === null ? radius + peek : radius * 2, height: radius * 2 }}
      data-activity={activity} data-docked={x === null} data-dragging={!!preview} data-resting={justDocked}
      aria-label="باز کردن دستیار هوشمند دیدراه" aria-keyshortcuts="Home"
      aria-description="برای بازگرداندن دستیار به جای اولیه، کلید Home را فشار دهید."
      onPointerDown={start} onPointerMove={move} onPointerUp={finish}
      onPointerCancel={finish} onLostPointerCapture={finish} onPointerLeave={() => setJustDocked(false)}
      onKeyDown={event => {
        if (event.key !== 'Home' || grab.current) return
        event.preventDefault()
        onPositionChange(undefined)
      }}
      onClick={event => {
        if (event.detail === 0 || !suppressClick.current) onOpen()
      }}>
      <span ref={body} className="didrah-assistant-glass" aria-hidden="true"
        style={{ left: x === null ? margin - radius : 0, width: radius * 2 }}>
        <span className="didrah-assistant-rotation">
          <svg className="didrah-assistant-reflection" viewBox="0 0 80 80" focusable="false">
            <defs>
              <linearGradient id={id} x1="0" y1="0" x2="1" y2=".35">
                <stop stopColor={color.indigo} stopOpacity=".4" />
                <stop offset=".36" stopColor={color.sky} />
                <stop offset=".56" stopColor={color.ice} />
                <stop offset=".78" stopColor={color.brightCyan} />
                <stop offset="1" stopColor={color.indigo} stopOpacity=".5" />
              </linearGradient>
            </defs>
            <g fill="none" strokeLinecap="round">
              <path d="M12 19 A35 35 0 0 1 50 6" stroke={color.lavender} strokeOpacity=".32" />
              <path d="M33 77 A38 38 0 0 0 76 51" stroke={`url(#${id})`} strokeOpacity=".65" />
            </g>
          </svg>
          <svg className="didrah-assistant-surface" viewBox="0 0 80 80" focusable="false">
            <defs>
              <radialGradient id={`iris-${id}`} fx=".42" fy=".3">
                <stop offset=".32" stopColor={color.deepNavy} />
                <stop offset=".68" stopColor={color.indigo} />
                <stop offset=".9" stopColor={color.brightCyan} />
                <stop offset="1" stopColor={color.deepNavy} />
              </radialGradient>
              <clipPath id={`lid-${id}`}>
                <rect className="didrah-assistant-lid" x="23" y="23" width="34" height="34" />
              </clipPath>
            </defs>
            <g className="didrah-assistant-eye">
              <g clipPath={`url(#lid-${id})`}>
                <circle cx="40" cy="40" r="15" fill={color.midnight} fillOpacity=".75"
                  stroke={`url(#${id})`} strokeOpacity={activity === 'ready' ? 1 : .28} />
                <g className="didrah-assistant-gaze">
                  <circle cx="40" cy="40" r={activity === 'ready' ? 12.5 : 11.5} fill={`url(#iris-${id})`} />
                  <circle cx="40" cy="40" r={activity === 'processing' ? 4.5 : 6} fill={color.midnight} />
                  <path d="M34 36 Q36 33 40 33" fill="none" stroke={color.ice} strokeWidth="1.6" strokeLinecap="round" />
                </g>
                {activity === 'processing' && (
                  <circle className="didrah-assistant-scan" cx="40" cy="40" r="15" fill="none"
                    stroke={color.brightCyan} strokeWidth="1.5" strokeDasharray="15 32.12" strokeLinecap="round" />
                )}
              </g>
              <path className="didrah-assistant-lid-edge" d="M26 40 Q40 44 54 40" fill="none" stroke={`url(#${id})`} strokeWidth="1.5" />
            </g>
          </svg>
        </span>
      </span>
    </button>
  )
}
