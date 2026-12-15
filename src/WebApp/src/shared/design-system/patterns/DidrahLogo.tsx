import { memo, useEffect, useId, useRef } from 'react'
import './didrah-logo.css'

const outline = 'M46 5C61 16 84 39 88 56C93 78 76 89 53 89H9L23 68H54C69 68 74 64 67 54C59 43 46 32 33 24Z'

export const DidrahLogo = memo(function DidrahLogo() {
  const id = useId()
  const highlight = useRef<HTMLSpanElement>(null)

  useEffect(() => {
    const element = highlight.current
    if (!element) return

    const syncPlayback = () => {
      element.style.animationPlayState = document.hidden ? 'paused' : 'running'
    }

    syncPlayback()
    document.addEventListener('visibilitychange', syncPlayback)
    return () => document.removeEventListener('visibilitychange', syncPlayback)
  }, [])

  return (
    <span className="didrah-logo" role="img" aria-label="دیدراه">
      <svg viewBox="0 0 96 96" width="100%" height="100%" aria-hidden="true">
        <defs>
          <linearGradient id={`${id}-blue`} x2="1" y2="1">
            <stop stopColor="var(--logo-start)" />
            <stop offset=".5" stopColor="var(--logo-middle)" />
            <stop offset="1" stopColor="var(--logo-end)" />
          </linearGradient>
          <linearGradient id={`${id}-fold`} x2="1" y2="1">
            <stop stopColor="#182fae" />
            <stop offset=".5" stopColor="var(--didrah-color-brand-indigo)" />
            <stop offset="1" stopColor="#99bcff" />
          </linearGradient>
        </defs>
        <path fill={`url(#${id}-blue)`} d={outline} />
        <path fill={`url(#${id}-fold)`} d="M9 89L23 68H54C68 68 74 64 67 54C84 72 66 86 43 89Z" />
      </svg>
      <span className="didrah-logo-mask">
        <span ref={highlight} className="didrah-logo-light" />
      </span>
    </span>
  )
})
