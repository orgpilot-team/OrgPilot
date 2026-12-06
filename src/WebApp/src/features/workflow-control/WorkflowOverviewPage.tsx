import { Button } from 'antd'
import { useEffect, useState } from 'react'
import { PanelState } from '../../shared/design-system/patterns/PanelState'
import { ReferenceDateControl } from '../../shared/design-system/patterns/ReferenceDateControl'
import { fullDate } from '../../shared/design-system/patterns/reference-date-format'
import { accountLoginPath } from '../../shared/session/account-session'
import { WorkflowIdentityCard } from './WorkflowIdentityCard'
import type { SnapshotIdentity, WorkflowControlAdapter, WorkflowReadRequest, WorkflowReadResult } from './workflow-control-model'
import './workflow-overview.css'

const adapter = import.meta.env.DEV && import.meta.env.VITE_DIDRAH_MOCK_ANALYTICS === 'true'
  ? import('./workflow-control-api').then(({ createWorkflowMockAdapter }) => createWorkflowMockAdapter())
  : null

export function WorkflowOverviewPage() {
  return (
    <section className="workflow-overview" aria-labelledby="workflow-overview-title">
      {adapter ? <WorkflowOverview adapter={adapter} /> : (
        <>
          <OverviewHeader />
          <PanelState kind="empty" title="داده‌های گردش کار در دسترس نیست" />
        </>
      )}
    </section>
  )
}

function OverviewHeader({ dates, date, onChange }: {
  dates?: readonly string[]
  date?: string
  onChange?: (date: string) => void
}) {
  return (
    <header className="workflow-overview__header">
      <div>
        <h1 id="workflow-overview-title">اتاق کنترل گردش کار</h1>
        <p>نمای کلی و وضعیت فرایندهای کلیدی سازمان</p>
      </div>
      {dates && date && onChange && <ReferenceDateControl dates={dates} date={date} onChange={onChange} />}
    </header>
  )
}

function WorkflowOverview({ adapter }: { adapter: Promise<WorkflowControlAdapter> }) {
  const [request, setRequest] = useState<WorkflowReadRequest>({})
  const [result, setResult] = useState<WorkflowReadResult | null>(null)
  const [snapshots, setSnapshots] = useState<readonly SnapshotIdentity[]>([])

  useEffect(() => {
    const lifetime = new AbortController()
    async function read() {
      let response: WorkflowReadResult
      try {
        response = await (await adapter).read(request, lifetime.signal)
      } catch {
        response = { kind: 'unavailable' }
      }
      if (lifetime.signal.aborted) return
      if (response.kind === 'available') setSnapshots(response.read.availableSnapshots)
      if (response.kind === 'unauthorized' || response.kind === 'unauthenticated') setSnapshots([])
      setResult(response)
    }
    void read()
    return () => lifetime.abort()
  }, [adapter, request])

  function load(nextRequest: WorkflowReadRequest) {
    setResult(null)
    setRequest(nextRequest)
  }

  const selection = result?.kind === 'available' ? result.read.selection : null
  const date = selection?.snapshot.observationDate ?? request.observationDate
  // The adapter returns its preferred revision first for each observation date.
  const dates = [...new Set(snapshots.map(({ observationDate }) => observationDate))].sort().reverse()

  function selectDate(observationDate: string) {
    if (observationDate === date) return
    const snapshot = snapshots.find((item) => item.observationDate === observationDate)
    if (snapshot) load({ observationDate, snapshotId: snapshot.id })
  }

  return (
    <>
      <OverviewHeader dates={dates.length ? dates : undefined} date={date} onChange={selectDate} />
      {selection ? (
        <>
          <div className="workflow-overview__cards">
            {selection.workflows.map((workflow) => <WorkflowIdentityCard key={workflow.id} workflow={workflow} />)}
          </div>
          <p className="workflow-overview__source">
            {selection.provenance.kind === 'dataset' && 'داده‌های مرجع توسعه'}
            {selection.provenance.kind === 'synthetic' && 'داده‌های آزمایشی برای بررسی نما'}
            {selection.snapshot.dataCutoff !== selection.snapshot.observationDate && (
              <> · داده‌های دریافت‌شده تا <time dateTime={selection.snapshot.dataCutoff}>{fullDate(selection.snapshot.dataCutoff)}</time></>
            )}
          </p>
        </>
      ) : <OverviewReadState result={result} retry={() => load({ ...request })} />}
    </>
  )
}

function OverviewReadState({ result, retry }: { result: WorkflowReadResult | null; retry: () => void }) {
  switch (result?.kind) {
    case undefined:
      return <PanelState kind="loading" title="در حال بارگیری وضعیت گردش کار" />
    case 'missing':
      return <PanelState kind="empty" title="برای این تاریخ داده‌ای در دسترس نیست" />
    case 'unauthorized':
      return <PanelState kind="warning" title="دسترسی به داده‌های گردش کار مجاز نیست" />
    case 'unauthenticated':
      return <PanelState kind="warning" title="نشست پایان یافته است"
        action={<Button href={accountLoginPath}>ورود</Button>} />
    case 'invalid':
    case 'unavailable':
      return <PanelState kind="error"
        title={result.kind === 'invalid' ? 'پاسخ گردش کار معتبر نیست' : 'دریافت داده‌های گردش کار ممکن نبود'}
        action={<Button onClick={retry}>تلاش دوباره</Button>} />
    case 'available':
      return null
  }
}
