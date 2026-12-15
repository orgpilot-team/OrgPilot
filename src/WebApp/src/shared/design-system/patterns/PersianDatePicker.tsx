import { CalendarOutlined, LeftOutlined, RightOutlined } from '@ant-design/icons'
import { Button } from 'antd'
import { useEffect, useId, useRef, useState } from 'react'
import type { ComponentRef, KeyboardEvent } from 'react'
import { persianMonth, shiftPersianMonth } from './persian-calendar'
import { fullDate } from './reference-date-format'
import './persian-date-picker.css'

const weekdays = [
  ['ش', 'شنبه'], ['ی', 'یکشنبه'], ['د', 'دوشنبه'], ['س', 'سه‌شنبه'], ['چ', 'چهارشنبه'], ['پ', 'پنجشنبه'], ['ج', 'جمعه'],
]
const dayNumber = new Intl.DateTimeFormat('fa-IR', { calendar: 'persian', day: 'numeric', timeZone: 'UTC' })

type CalendarLabels = {
  trigger: string
  dialog: string
  available: string
  unavailable: string
  emptyMonth: string
}

const referenceDateLabels: CalendarLabels = {
  trigger: 'تاریخ مرجع',
  dialog: 'تقویم تاریخ مرجع',
  available: 'روز دارای داده',
  unavailable: 'روز بدون داده',
  emptyMonth: 'در این ماه داده‌ای در دسترس نیست.',
}

const arrowOffsets: Record<string, number | undefined> = {
  ArrowRight: -1,
  ArrowLeft: 1,
  ArrowUp: -7,
  ArrowDown: 7,
}

export function PersianDatePicker({ dates, date, onChange, labels = referenceDateLabels }: {
  dates: readonly string[]
  date: string
  onChange: (date: string) => void
  labels?: CalendarLabels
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
  const hasAvailableDates = calendar.cells.some(cell => cell && available.has(cell))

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
    trigger.current?.focus({ preventScroll: true })
  }

  function handleKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    if (!open) return
    if (event.key === 'Escape') {
      event.preventDefault()
      event.stopPropagation()
      close()
      return
    }

    const offset = arrowOffsets[event.key]
    const active = event.target instanceof HTMLButtonElement ? event.target.dataset.calendarDay : undefined
    if (!offset || !active) return

    event.preventDefault()
    for (let index = calendar.cells.indexOf(active) + offset; index >= 0 && index < calendar.cells.length; index += offset) {
      const day = calendar.cells[index]
      if (day && available.has(day)) {
        panel.current?.querySelector<HTMLButtonElement>(`button[data-calendar-day="${day}"]`)?.focus()
        return
      }
    }
  }

  const content = <div ref={panel} className="didrah-persian-date-picker__panel" id={panelId} dir="rtl" tabIndex={-1}
    role="dialog" aria-label={labels.dialog}>
    <div className="didrah-persian-date-picker__header">
      <Button type="text" size="small" aria-label="ماه قبل" icon={<RightOutlined aria-hidden />}
        onClick={() => setMonth(current => shiftPersianMonth(current, -1))} />
      <strong id={titleId} aria-live="polite">{calendar.title}</strong>
      <Button type="text" size="small" aria-label="ماه بعد" icon={<LeftOutlined aria-hidden />}
        onClick={() => setMonth(current => shiftPersianMonth(current, 1))} />
    </div>
    <table className="didrah-persian-date-picker__table" aria-labelledby={titleId}>
      <thead><tr>{weekdays.map(([short, name]) => <th key={name} scope="col" aria-label={name}>{short}</th>)}</tr></thead>
      <tbody>{Array.from({ length: calendar.cells.length / 7 }, (_, week) => <tr key={week}>
        {calendar.cells.slice(week * 7, week * 7 + 7).map((day, index) => <td key={day ?? index}>
          {day && <CalendarDay day={day} available={available.has(day)} selected={day === date} labels={labels}
            onChoose={() => {
              onChange(day)
              close()
            }} />}
        </td>)}
      </tr>)}</tbody>
    </table>
    <div className="didrah-persian-date-picker__status" role="status">
      {hasAvailableDates ? <><span className="didrah-persian-date-picker__dot" aria-hidden="true" />{labels.available}</>
        : labels.emptyMonth}
    </div>
  </div>

  return <div className="didrah-persian-date-picker" ref={picker} onKeyDown={handleKeyDown}
    onBlur={event => { if (!event.currentTarget.contains(event.relatedTarget)) setOpen(false) }}>
    <Button ref={trigger} aria-haspopup="dialog" aria-expanded={open} aria-controls={open ? panelId : undefined}
      icon={<CalendarOutlined aria-hidden="true" />} onClick={() => {
        if (!open) setMonth(date)
        setOpen(!open)
      }}>
      {labels.trigger} <time dateTime={date}>{fullDate(date)}</time>
    </Button>
    {open && content}
  </div>
}

function CalendarDay({ day, available, selected, labels, onChoose }: {
  day: string
  available: boolean
  selected: boolean
  labels: CalendarLabels
  onChoose: () => void
}) {
  const label = dayNumber.format(new Date(`${day}T00:00:00Z`))
  if (!available) return <time className="didrah-persian-date-picker__day didrah-persian-date-picker__day--unavailable"
    dateTime={day} aria-label={`${fullDate(day)}، ${labels.unavailable}`}>{label}</time>
  return <Button className="didrah-persian-date-picker__day" type={selected ? 'primary' : 'text'} data-calendar-day={day}
    aria-current={selected ? 'date' : undefined} aria-label={`${fullDate(day)}، ${labels.available}`} onClick={onChoose}>
    <time dateTime={day}>{label}</time><span className="didrah-persian-date-picker__dot" aria-hidden="true" />
  </Button>
}
