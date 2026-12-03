import { CalendarOutlined } from '@ant-design/icons'
import { Button, Dropdown } from 'antd'
import { useReducedMotion } from 'motion/react'
import { useRef, useState } from 'react'
import type { ComponentRef } from 'react'
import { fullDate } from '../senior/senior-dashboard-model'

export function ReferenceDateControl({ dates, date, onChange }: {
  dates: readonly string[]
  date: string
  onChange: (date: string) => void
}) {
  const [open, setOpen] = useState(false)
  const trigger = useRef<ComponentRef<typeof Button>>(null)
  const reducedMotion = useReducedMotion()

  return (
    <Dropdown
      trigger={['click']}
      placement="bottomLeft"
      autoFocus
      transitionName={reducedMotion ? '' : undefined}
      open={open}
      onOpenChange={setOpen}
      styles={{ menu: { maxBlockSize: '50vh', overflowY: 'auto' } }}
      menu={{
        'aria-label': 'تاریخ‌های مرجع',
        items: dates.map((item) => ({
          key: item,
          role: 'menuitemradio',
          'aria-checked': item === date,
          label: <time dateTime={item}>{fullDate(item)}</time>,
        })),
        selectable: true,
        selectedKeys: [date],
        onClick: ({ key, domEvent }) => {
          domEvent.preventDefault()
          setOpen(false)
          onChange(key)
          requestAnimationFrame(() => trigger.current?.focus({ preventScroll: true }))
        },
      }}
    >
      <Button ref={trigger} aria-haspopup="menu" aria-expanded={open} icon={<CalendarOutlined aria-hidden="true" />}>
        تاریخ مرجع <time dateTime={date}>{fullDate(date)}</time>
      </Button>
    </Dropdown>
  )
}
