import { useDidrahTheme } from './DidrahThemeProvider'
import { themeSwitchOptions } from './theme-switch-options'
import './theme-switch.css'

export function ThemeSwitch({ className }: { className?: string }) {
  const { theme, setTheme } = useDidrahTheme()

  return (
    <div className={className ? `didrah-theme-switch ${className}` : 'didrah-theme-switch'} role="group" aria-label="پوستهٔ رنگی">
      {themeSwitchOptions.map(({ value, label, shapes }) => (
        <button key={value} type="button" aria-label={label.fa} aria-pressed={theme === value} onClick={() => setTheme(value)}>
          <svg viewBox="0 0 36 36" fill="none" aria-hidden="true">
            {shapes.map((shape, index) => shape.kind === 'path'
              ? <path key={index} d={shape.d} stroke="currentColor" strokeWidth={shape.strokeWidth}
                  strokeLinejoin={'strokeLinejoin' in shape ? shape.strokeLinejoin : undefined}
                  strokeLinecap={'strokeLinecap' in shape ? shape.strokeLinecap : undefined} />
              : <circle key={index} cx={shape.cx} cy={shape.cy} r={shape.r} stroke="currentColor" strokeWidth={shape.strokeWidth} />)}
          </svg>
        </button>
      ))}
    </div>
  )
}
