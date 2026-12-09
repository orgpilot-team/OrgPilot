import { ArrowRightOutlined } from '@ant-design/icons'
import { Button } from 'antd'
import { lazy, Suspense, useEffect, useRef, useState } from 'react'
import type { Ref } from 'react'
import { PanelState } from '../../shared/design-system/patterns/PanelState'
import { ReferenceDateControl } from '../../shared/design-system/patterns/ReferenceDateControl'
import { fullDate } from '../../shared/design-system/patterns/reference-date-format'
import { accountLoginPath } from '../../shared/session/account-session'
import { WorkflowOverviewPage } from './WorkflowOverviewPage'
import { requestForObservationDate } from './workflow-investigation-selection'
import type { SnapshotIdentity, WorkflowControlAdapter, WorkflowId, WorkflowReadRequest, WorkflowReadResult, WorkflowStageId } from './workflow-control-model'
import './workflow-overview.css'

const adapter = import.meta.env.DEV && import.meta.env.VITE_DIDRAH_MOCK_ANALYTICS === 'true'
  ? import('./workflow-control-api').then(({ createWorkflowMockAdapter }) => createWorkflowMockAdapter())
  : null

const WorkflowInvestigation = lazy(() => import('./WorkflowInvestigation'))

export function WorkflowControlPage() {
  return (
    <section className="workflow-overview" aria-labelledby="workflow-overview-title">
      {adapter ? <WorkflowControl adapter={adapter} /> : (
        <>
          <WorkflowHeader workflowId={null} />
          <PanelState kind="empty" title="داده‌های گردش کار در دسترس نیست" />
        </>
      )}
    </section>
  )
}

function WorkflowHeader({ headingRef, workflowId, dates, date, onChange, onReturn }: {
  headingRef?: Ref<HTMLHeadingElement>
  workflowId: WorkflowId | null
  dates?: readonly string[]
  date?: string
  onChange?: (date: string) => void
  onReturn?: () => void
}) {
  return (
    <header className="workflow-overview__header">
      <div>
        <h1 ref={headingRef} tabIndex={-1} id="workflow-overview-title">اتاق کنترل گردش کار</h1>
        <p>{workflowId ? 'کاوش وضعیت مراحل و گلوگاه‌های فرایند منتخب' : 'نمای کلی و وضعیت فرایندهای کلیدی سازمان'}</p>
      </div>
      <div className="workflow-overview__header-actions">
        {workflowId && <Button onClick={onReturn} icon={<ArrowRightOutlined aria-hidden="true" />}>بازگشت به نمای کلی</Button>}
        {dates && date && onChange && <ReferenceDateControl dates={dates} date={date} onChange={onChange} />}
      </div>
    </header>
  )
}

function WorkflowControl({ adapter }: { adapter: Promise<Pick<WorkflowControlAdapter, 'read'>> }) {
  const [{ request, result, snapshots }, setRead] = useState<{
    request: WorkflowReadRequest
    result: WorkflowReadResult | null
    snapshots: readonly SnapshotIdentity[]
  }>({ request: {}, result: null, snapshots: [] })
  const [workflowId, setWorkflowId] = useState<WorkflowId | null>(null)
  const [stageByWorkflow, setStageByWorkflow] = useState<Partial<Record<WorkflowId, WorkflowStageId>>>({})
  const heading = useRef<HTMLHeadingElement>(null)
  const focusHeading = useRef(false)
  const investigating = workflowId !== null

  useEffect(() => {
    const lifetime = new AbortController()
    async function read() {
      let response: WorkflowReadResult
      try {
        const reader = await adapter
        if (lifetime.signal.aborted) return
        response = await reader.read(request, lifetime.signal)
      } catch {
        response = { kind: 'unavailable' }
      }
      if (lifetime.signal.aborted) return
      setRead((current) => {
        if (current.request !== request) return current
        const denied = response.kind === 'unauthorized' || response.kind === 'unauthenticated'
        return {
          request,
          result: response,
          snapshots: response.kind === 'available' ? response.read.availableSnapshots
            : denied ? [] : current.snapshots,
        }
      })
    }
    void read()
    return () => lifetime.abort()
  }, [adapter, request])

  useEffect(() => {
    if (!focusHeading.current) return
    focusHeading.current = false
    heading.current?.focus()
  }, [investigating])

  function load(nextRequest: WorkflowReadRequest) {
    setRead((current) => ({ ...current, request: nextRequest, result: null }))
  }

  function changeView(nextWorkflowId: WorkflowId | null) {
    focusHeading.current = true
    setWorkflowId(nextWorkflowId)
  }

  const selection = result?.kind === 'available' ? result.read.selection : null
  const date = selection?.snapshot.observationDate ?? request.observationDate
  const dates = [...new Set(snapshots.map(({ observationDate }) => observationDate))].sort().reverse()

  function selectDate(observationDate: string) {
    if (observationDate === date) return
    const nextRequest = requestForObservationDate(snapshots, observationDate)
    if (nextRequest) load(nextRequest)
  }

  return (
    <>
      <WorkflowHeader headingRef={heading} workflowId={workflowId}
        dates={dates.length ? dates : undefined} date={date} onChange={selectDate}
        onReturn={() => changeView(null)} />
      {workflowId ? (
        <Suspense fallback={<PanelState kind="loading" title="در حال بارگیری نمای بررسی مراحل" />}>
          <WorkflowInvestigation snapshot={selection} workflowId={workflowId}
            stageId={stageByWorkflow[workflowId]} onSelectWorkflow={setWorkflowId}
            onSelectStage={(stageId) => setStageByWorkflow((previous) => ({ ...previous, [workflowId]: stageId }))} />
        </Suspense>
      ) : selection && <WorkflowOverviewPage snapshot={selection} onInvestigate={changeView} />}
      {selection ? (
        <p className="workflow-overview__source">
          {selection.provenance.kind === 'dataset' && 'داده‌های مرجع توسعه'}
          {selection.provenance.kind === 'synthetic' && 'داده‌های آزمایشی برای بررسی نما'}
          {selection.snapshot.revision === 'restated' && (
            <> · نسخهٔ اصلاح‌شده
              {selection.snapshot.sourceArrivalCutoff.kind === 'dataset-drop' && (
                <> · داده‌های دریافت‌شده تا <time dateTime={selection.snapshot.sourceArrivalCutoff.throughDate}>
                  {fullDate(selection.snapshot.sourceArrivalCutoff.throughDate)}</time></>
              )}</>
          )}
        </p>
      ) : <WorkflowReadState result={result} retry={() => load({ ...request })} />}
    </>
  )
}

function WorkflowReadState({ result, retry }: { result: WorkflowReadResult | null; retry: () => void }) {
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
