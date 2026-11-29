import { Button } from 'antd'
import { Component, lazy, Suspense, useId, useRef } from 'react'
import type { PropsWithChildren } from 'react'
import { PanelState } from '../../shared/design-system/patterns/PanelState'
import type { BranchSalesChartProps } from '../../shared/visualization/charts/BranchSalesChart'
import type { SalesTrendChartProps } from '../../shared/visualization/charts/SalesTrendChart'
import { DataLimitations } from './DataLimitations'

const SalesTrendChart = lazy(() => import('../../shared/visualization/charts/SalesTrendChart').then(
  ({ SalesTrendChart }) => ({ default: SalesTrendChart }),
))
const BranchSalesChart = lazy(() => import('../../shared/visualization/charts/BranchSalesChart').then(
  ({ BranchSalesChart }) => ({ default: BranchSalesChart }),
))

type AnalysisChart = { queryId: string } & (
  | { kind: 'sales-trend'; props: Pick<SalesTrendChartProps, 'title' | 'description' | 'unit' | 'data' | 'currentLabel' | 'previousLabel'> }
  | { kind: 'branch-sales'; props: Pick<BranchSalesChartProps, 'title' | 'description' | 'unit' | 'data' | 'target' | 'targetLabel'> }
)

type QueryEvidence = Readonly<{
  queryId: string
  title: string
  source?: string
  scope?: string
  period?: string
  snapshot?: string
  version?: string
}>

export type AnalyticalAnswer = Readonly<{
  metrics?: readonly { label: string; value: string; queryId: string }[]
  table?: {
    caption: string
    columns: readonly string[]
    rows: readonly { label: string; values: readonly (string | null)[] }[]
    queryId: string
  }
  chart?: AnalysisChart
  recommendations?: readonly string[]
  limitations?: readonly string[]
  evidence?: readonly QueryEvidence[]
}>

// ChartHost handles renderer failures. This boundary also handles chunk and component failures.
class AnalysisChartBoundary extends Component<PropsWithChildren, { failed: boolean }> {
  state = { failed: false }

  static getDerivedStateFromError() {
    return { failed: true }
  }

  render() {
    return this.state.failed ? <PanelState kind="error" title="نمودار در دسترس نیست" /> : this.props.children
  }
}

const number = new Intl.NumberFormat('fa-IR')

function EvidenceMetadata({ item }: { item: QueryEvidence }) {
  return (
    <dl className="didrah-assistant-evidence-meta">
      <div><dt>شناسهٔ پرس‌وجو</dt><dd><bdi dir="ltr">{item.queryId}</bdi></dd></div>
      {item.source && <div><dt>منبع</dt><dd>{item.source}</dd></div>}
      {item.scope && <div><dt>دامنه</dt><dd>{item.scope}</dd></div>}
      {item.period && <div><dt>بازهٔ داده</dt><dd>{item.period}</dd></div>}
      {item.snapshot && <div><dt>نسخهٔ ثابت داده</dt><dd><bdi dir="ltr">{item.snapshot}</bdi></dd></div>}
      {item.version && <div><dt>نسخهٔ پاسخ</dt><dd><bdi dir="ltr">{item.version}</bdi></dd></div>}
    </dl>
  )
}

export function AnalyticalResponse({ answer }: { answer: AnalyticalAnswer }) {
  const { metrics, table, chart, recommendations, limitations, evidence = [] } = answer
  const evidenceId = useId()
  const disclosure = useRef<HTMLDetailsElement>(null)

  function queryReference(queryId: string) {
    const index = evidence.findIndex((item) => item.queryId === queryId)
    if (index < 0) return <bdi dir="ltr">{queryId}</bdi>

    const targetId = `${evidenceId}-${index}`
    const label = `ارجاع ${number.format(index + 1)}`
    return (
      <Button
        type="link"
        size="small"
        aria-label={`${label}: ${evidence[index].title}`}
        aria-controls={targetId}
        onClick={() => {
          const details = disclosure.current
          if (!details) return
          details.open = true
          details.ownerDocument.getElementById(targetId)?.focus()
        }}
      >
        {label}
      </Button>
    )
  }

  return (
    <div className="didrah-assistant-analysis">
      <DataLimitations title="محدودیت داده" items={limitations} />
      {metrics && metrics.length > 0 && (
        <dl className="didrah-assistant-analysis-metrics" aria-label="خلاصهٔ شاخص‌ها">
          {metrics.map(({ label, value, queryId }) => (
            <div key={label}>
              <dt>{label}</dt>
              <dd><strong><bdi>{value}</bdi></strong>{queryReference(queryId)}</dd>
            </div>
          ))}
        </dl>
      )}
      {table && (
        <div>
          <div className="didrah-assistant-analysis-table didrah-scrollbar" role="region" aria-label={table.caption} tabIndex={0}>
            <table>
              <caption>{table.caption}</caption>
              <thead><tr>{table.columns.map((column) => <th key={column} scope="col">{column}</th>)}</tr></thead>
              <tbody>
                {table.rows.map(({ label, values }) => (
                  <tr key={label}>
                    <th scope="row">{label}</th>
                    {values.map((value, index) => <td key={index}>{value === null ? 'ثبت نشده' : <bdi>{value}</bdi>}</td>)}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {queryReference(table.queryId)}
        </div>
      )}
      {chart && (
        <div className="didrah-assistant-analysis-chart">
          <AnalysisChartBoundary>
            <Suspense fallback={<PanelState kind="loading" title="در حال بارگیری نمودار" />}>
              {chart.kind === 'sales-trend'
                ? <SalesTrendChart {...chart.props} variant="luminous" />
                : <BranchSalesChart {...chart.props} variant="luminous" />}
            </Suspense>
          </AnalysisChartBoundary>
          {queryReference(chart.queryId)}
        </div>
      )}
      {recommendations && recommendations.length > 0 && (
        <div>
          <h3>پیشنهادها</h3>
          <ul>{recommendations.map((text) => <li key={text}>{text}</li>)}</ul>
        </div>
      )}
      {evidence.length > 0 && (
        <details className="didrah-assistant-evidence" ref={disclosure}>
          <summary>شواهد و ارجاع‌ها</summary>
          {evidence.map((item, index) => (
            <div className="didrah-assistant-evidence-item" key={item.queryId}>
              <h4 id={`${evidenceId}-${index}`} tabIndex={-1}>{number.format(index + 1)}. {item.title}</h4>
              <EvidenceMetadata item={item} />
            </div>
          ))}
        </details>
      )}
    </div>
  )
}
