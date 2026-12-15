import { useEffect, useId, useRef, useState } from 'react'
import type { Ref } from 'react'
import './assistant-persona.css'

export type AssistantActivity = 'idle' | 'processing' | 'ready'

type AssistantPersonaProps = Readonly<{
  ref?: Ref<HTMLButtonElement>
  activity: AssistantActivity
  disabled?: boolean
  onOpen: () => void
}>

function limit(value: number, min: number, max: number) {
  return Math.min(max, Math.max(min, value))
}

export function AssistantPersona({ ref: buttonRef, activity, disabled = false, onOpen }: AssistantPersonaProps) {
  const [eyeOffset, setEyeOffset] = useState({ x: 0, y: 0 })
  const id = useId().replace(/:/g, '')
  const svg = useRef<SVGSVGElement>(null)

  useEffect(() => {
    function followPointer(event: PointerEvent) {
      if (event.pointerType !== 'mouse' || window.matchMedia('(prefers-reduced-motion: reduce)').matches) return
      const bounds = svg.current?.getBoundingClientRect()
      if (!bounds) return
      setEyeOffset({
        x: limit(((event.clientX - (bounds.left + bounds.width / 2)) / bounds.width) * 8, -4, 4),
        y: limit(((event.clientY - (bounds.top + bounds.height / 2)) / bounds.height) * 6, -3, 3),
      })
    }
    function resetEyeOffset() {
      setEyeOffset({ x: 0, y: 0 })
    }

    window.addEventListener('pointermove', followPointer, { passive: true })
    window.addEventListener('blur', resetEyeOffset)
    document.addEventListener('mouseleave', resetEyeOffset)
    return () => {
      window.removeEventListener('pointermove', followPointer)
      window.removeEventListener('blur', resetEyeOffset)
      document.removeEventListener('mouseleave', resetEyeOffset)
    }
  }, [])

  return (
    <button ref={buttonRef} className="didrah-assistant-persona" type="button" disabled={disabled}
      aria-label="باز کردن دستیار هوشمند دیدراه"
      onClick={onOpen} data-activity={activity}>
      <svg ref={svg} viewBox="0 0 230 150" role="img" aria-hidden="true" focusable="false">
        <defs>
          <linearGradient id={`didrah-assistant-cloud-${id}`} x1="0" y1="0" x2="1" y2="0">
            <stop offset="0%" stopColor="#7ee9ea" />
            <stop offset="52%" stopColor="#29c5d5" />
            <stop offset="100%" stopColor="#1195b8" />
          </linearGradient>
        </defs>
        <path className="didrah-assistant-persona-cloud" fill={`url(#didrah-assistant-cloud-${id})`} d="M37 106 C12 106 5 88 13 71
C17 58 28 51 41 50
C36 31 55 18 73 24
C84 5 114 4 131 24
C149 13 173 25 176 44
C193 41 207 55 209 71
C224 87 209 108 191 109
C184 123 166 124 155 115
C144 129 125 129 114 117
C101 130 81 126 73 116
C60 126 45 122 39 113
Q23 128 8 123
Q25 117 28 107 Z" />
        <g className="didrah-assistant-persona-eyes" transform={`translate(${eyeOffset.x} ${eyeOffset.y})`}>
          {activity === 'ready' ? (
            <g className="didrah-assistant-persona-smile-eyes" fill="none" stroke="#000000" strokeWidth="6" strokeLinecap="round">
              <path d="M78 75 Q87 64 96 75" />
              <path d="M130 75 Q139 64 148 75" />
            </g>
          ) : (
            <g className="didrah-assistant-persona-oval-eyes" fill="#000000">
              <ellipse cx="87" cy="72" rx="9" ry="13" />
              <ellipse cx="139" cy="72" rx="9" ry="13" />
            </g>
          )}
        </g>
      </svg>
    </button>
  )
}
