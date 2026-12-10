import { useId } from 'react'
import type { ReactNode } from 'react'
import './analytical-row.css'

type AnalyticalRowProps = {
  title: string
  description: string
  heading?: 'h2' | 'h3' | 'h4'
  context?: readonly { label: string; value: ReactNode }[]
  visualization?: ReactNode
  summary: ReactNode
}

export function AnalyticalRows({ children }: { children: ReactNode }) {
  return <div className="didrah-analytical-rows" dir="rtl" lang="fa">{children}</div>
}

export function AnalyticalRow({
  title, description, heading: Heading = 'h3', context, visualization, summary,
}: AnalyticalRowProps) {
  const titleId = useId()
  const hasVisualization = Boolean(visualization)
  return (
    <article
      className="didrah-analytical-row"
      data-visualization={hasVisualization || undefined}
      dir="rtl"
      lang="fa"
      aria-labelledby={titleId}
    >
      <div className="didrah-analytical-definition">
        <Heading id={titleId}>{title}</Heading>
        <p>{description}</p>
        {!!context?.length && (
          <dl className="didrah-analytical-context">
            {context.map(({ label, value }) => (
              <div key={label}><dt>{label}</dt><dd>{value}</dd></div>
            ))}
          </dl>
        )}
      </div>
      {hasVisualization && <div className="didrah-analytical-visualization">{visualization}</div>}
      <div className="didrah-analytical-summary">{summary}</div>
    </article>
  )
}
