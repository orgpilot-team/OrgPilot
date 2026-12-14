import { CalendarOutlined, LeftOutlined, RightOutlined } from '@ant-design/icons'
import { Button } from 'antd'
import { useEffect, useId, useRef, useState } from 'react'
import type { ComponentRef } from 'react'
import { fullDate } from '../../shared/design-system/patterns/reference-date-format'
import { persianMonth, shiftPersianMonth } from './report-calendar'

const weekdays = [
  ['ش', 'شنبه'], ['ی', 'یکشنبه'], ['د', 'دوشنبه'], ['س', 'سه‌شنبه'], ['چ', 'چهارشنبه'], ['پ', 'پنجشنبه'], ['ج', 'جمعه'],
]
const dayNumber = new Intl.DateTimeFormat('fa-IR', { calendar: 'persian', day: 'numeric', timeZone: 'UTC' })

export function ReportDatePicker({ dates, date, onChange }: {
  dates: readonly string[]
  date: string
  onChange: (date: string) => void
}) {
  const [open, setOpen] = useState(false)
  const [month, setMonth] = useState(date)
  const picker = useRef<HTMLDivElement>(null)
  const trigger = useRef<ComponentRef<typeof Button>>(null)
  const panel = useRef<HTMLDivElement>(null)
  const titleId = useId()
  const panelId = useId()
  const available = new Set(dates)
  const calendar = persianMonth(month)
  const hasReports = calendar.cells.some(cell => cell && available.has(cell))

  useEffect(() => {
    if (!open) return
    const frame = requestAnimationFrame(() => {
      const current = panel.current?.querySelector<HTMLButtonElement>('button[aria-current="date"]')
      const target = current ?? panel.current
      target?.focus({ preventScroll: true })
    })
    function handleOutsidePointer(event: PointerEvent) {
      if (event.target instanceof Node && !picker.current?.contains(event.target)) setOpen(false)
    }
    document.addEventListener('pointerdown', handleOutsidePointer, true)
    return () => {
      cancelAnimationFrame(frame)
      document.removeEventListener('pointerdown', handleOutsidePointer, true)
    }
  }, [open])

  function close() {
    setOpen(false)
    requestAnimationFrame(() => trigger.current?.focus({ preventScroll: true }))
  }

  const content = <div ref={panel} className="didrah-report-calendar" id={panelId} dir="rtl" tabIndex={-1}
    role="dialog" aria-label="تقویم گزارش‌ها" onKeyDown={event => {
      if (event.key !== 'Escape') return
      event.preventDefault()
      event.stopPropagation()
      close()
    }}>
    <div className="didrah-report-calendar__header">
      <Button type="text" size="small" aria-label="ماه قبل" icon={<RightOutlined aria-hidden />}
        onClick={() => setMonth(current => shiftPersianMonth(current, -1))} />
      <strong id={titleId} aria-live="polite">{calendar.title}</strong>
      <Button type="text" size="small" aria-label="ماه بعد" icon={<LeftOutlined aria-hidden />}
        onClick={() => setMonth(current => shiftPersianMonth(current, 1))} />
    </div>
    <table className="didrah-report-calendar__table" aria-labelledby={titleId}>
      <thead><tr>{weekdays.map(([short, name]) => <th key={name} scope="col" aria-label={name}>{short}</th>)}</tr></thead>
      <tbody>{Array.from({ length: calendar.cells.length / 7 }, (_, week) => <tr key={week}>
        {calendar.cells.slice(week * 7, week * 7 + 7).map((day, index) => <td key={day ?? index}>
          {day && <CalendarDay day={day} available={available.has(day)} selected={day === date} onChoose={() => {
            onChange(day)
            close()
          }} />}
        </td>)}
      </tr>)}</tbody>
    </table>
    <p className="didrah-report-calendar__status" role="status">
      {hasReports ? <><span className="didrah-report-calendar__dot" aria-hidden="true" /> روز دارای گزارش</>
        : 'در این ماه گزارشی منتشر نشده است.'}
    </p>
  </div>

  return <div className="didrah-report-calendar-anchor" ref={picker} onBlur={event => {
    if (!event.currentTarget.contains(event.relatedTarget)) setOpen(false)
  }}>
    <Button ref={trigger} aria-haspopup="dialog" aria-expanded={open} aria-controls={open ? panelId : undefined}
      icon={<CalendarOutlined aria-hidden="true" />} onClick={() => {
        if (!open) setMonth(date)
        setOpen(!open)
      }}>
      تاریخ گزارش <time dateTime={date}>{fullDate(date)}</time>
    </Button>
    {open && content}
  </div>
}

function CalendarDay({ day, available, selected, onChoose }: {
  day: string; available: boolean; selected: boolean; onChoose: () => void
}) {
  const label = dayNumber.format(new Date(`${day}T00:00:00Z`))
  if (!available) return <time className="didrah-report-calendar__day didrah-report-calendar__day--unavailable"
    dateTime={day} aria-label={`${fullDate(day)}، بدون گزارش`}>{label}</time>
  return <Button className="didrah-report-calendar__day" type={selected ? 'primary' : 'text'}
    aria-current={selected ? 'date' : undefined} aria-label={`${fullDate(day)}، دارای گزارش`} onClick={onChoose}>
    <time dateTime={day}>{label}</time><span className="didrah-report-calendar__dot" aria-hidden="true" />
  </Button>
}
