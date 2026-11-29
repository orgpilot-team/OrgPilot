import type { ReactNode } from 'react'
import { Alert } from '../../shared/design-system/patterns/Alert'

type DataLimitationsProps = {
  title: string
  items?: readonly string[]
  details?: ReactNode
}

export function DataLimitations({ title, items, details }: DataLimitationsProps) {
  if (!items?.length) return null

  const description = items.length === 1
    ? items[0]
    : <ul>{items.map((item) => <li key={item}>{item}</li>)}</ul>

  return <Alert type="warning" title={title} description={description} details={details} />
}
