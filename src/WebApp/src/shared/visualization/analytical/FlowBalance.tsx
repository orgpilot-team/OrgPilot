import { useMemo } from 'react'
import { useDidrahTheme } from '../../design-system/theme/DidrahThemeProvider'
import { ChartHost } from '../charts/ChartHost'
import { formatNumber } from './analytical-chart-option'
import { signedFlowText, waterfallBars, waterfallOption } from './waterfall-option'
import type { FlowBalanceProps } from './waterfall-option'
import './analytical-visualization.css'

const flowOrder = ['opening', 'incoming', 'completed', 'otherExits', 'closing'] as const

export function FlowBalance(readings: FlowBalanceProps & { unit?: string }) {
  const { theme } = useDidrahTheme()
  const { opening, incoming, completed, otherExits, closing, unit } = readings
  const bars = useMemo(
    () => waterfallBars({ opening, incoming, completed, otherExits, closing }),
    [opening, incoming, completed, otherExits, closing],
  )
  const option = useMemo(() => bars && waterfallOption(bars, theme, unit), [bars, theme, unit])
  const values = (
    <dl className="didrah-analytical-readings">
      {flowOrder.map((kind, index) => {
        const reading = readings[kind]
        const bar = bars?.[index]
        const isChange = kind !== 'opening' && kind !== 'closing'
        return (
          <div key={kind}>
            <dt>{reading.label}</dt>
            <dd>
              <bdi dir="ltr">{signedFlowText(kind, reading)}</bdi>
              {unit && ` ${unit}`}
              {bar && isChange && <span className="didrah-reading-context">مانده {formatNumber(bar.to)}</span>}
            </dd>
          </div>
        )
      })}
    </dl>
  )

  return (
    <div className="didrah-flow-balance">
      {option ? (
        <>
          <ChartHost name="نمودار آبشاری تغییر حجم کار" option={option} />
          <details>
            <summary>مقادیر و مانده‌ها</summary>
            {values}
          </details>
        </>
      ) : (
        <>
          <p className="didrah-chart-unavailable">
            {flowOrder.some((kind) => readings[kind].value === null)
              ? 'دادهٔ کافی برای نمایش نمودار آبشاری در دسترس نیست'
              : 'مقادیر جریان با ماندهٔ پایان سازگار نیستند'}
          </p>
          {values}
        </>
      )}
    </div>
  )
}
