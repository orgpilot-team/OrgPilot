import { useId } from 'react'

export function WorkflowFeatheredSeparator() {
  const gradient = useId()

  return (
    <svg className="workflow-investigation__separator" viewBox="0 0 200 2" preserveAspectRatio="none"
      aria-hidden="true" focusable="false">
      <defs>
        <linearGradient id={gradient} x1="0%" x2="100%" y1="0%" y2="0%">
          <stop stopColor="currentColor" stopOpacity="0" />
          <stop stopColor="currentColor" stopOpacity=".58" offset=".5" />
          <stop stopColor="currentColor" stopOpacity="0" offset="1" />
        </linearGradient>
      </defs>
      <path d="M0 1 Q100 -1 200 1 Q100 3 0 1Z" fill={`url(#${gradient})`} />
    </svg>
  )
}
