import type { PropsWithChildren } from 'react'
import './kpi-card.css'

export function KpiCardRow({ children }: PropsWithChildren) {
  return <div className="didrah-kpi-card-row" dir="rtl">{children}</div>
}
