import { ArrowRightOutlined, ReloadOutlined } from '@ant-design/icons'
import { Button, Select } from 'antd'
import { lazy, Suspense, useEffect, useMemo, useRef, useState } from 'react'
import type { Ref } from 'react'
import { PanelState } from '../../shared/design-system/patterns/PanelState'
import { PersianDatePicker } from '../../shared/design-system/patterns/PersianDatePicker'
import { fullDate } from '../../shared/design-system/patterns/reference-date-format'
import { accountLoginPath } from '../../shared/session/account-session'
import { usePresentationContext, usePresentationReadScope } from '../../shared/session/PresentationContext'
import { createPresentationReadCache } from '../../shared/session/presentation-read-cache'
import { WorkflowOverviewLoading, WorkflowOverviewPage } from './WorkflowOverviewPage'
import { requestForObservationDate, requestForSnapshot } from './workflow-investigation-selection'
import type { SnapshotIdentity, WorkflowControlAdapter, WorkflowId, WorkflowReadRequest, WorkflowReadResult, WorkflowStageId } from './workflow-control-model'
import './workflow-overview.css'

const mockAdapter = import.meta.env.DEV && import.meta.env.VITE_DIDRAH_MOCK_ANALYTICS === 'true'
  ? import('./workflow-control-api').then(({ createWorkflowMockAdapter }) => createWorkflowMockAdapter())
  : null

const WorkflowInvestigation = lazy(() => import('./WorkflowInvestigation'))
const workflowReads = createPresentationReadCache<Extract<WorkflowReadResult, { kind: 'available' }>>()

function workflowReadKey({ observationDate, snapshotId }: WorkflowReadRequest) {
  return JSON.stringify([observationDate, snapshotId])
}

export function WorkflowControlPage() {
  const { dashboardAccessKey } = usePresentationContext()
  const adapter = useMemo(() => mockAdapter ?? (dashboardAccessKey
    ? import('./workflow-backend-api').then(({ createWorkflowBackendAdapter }) => createWorkflowBackendAdapter(dashboardAccessKey))
    : null), [dashboardAccessKey])
  return (
    <section className="workflow-overview" aria-labelledby="workflow-overview-title">
      {adapter ? <WorkflowControl key={dashboardAccessKey ?? 'mock'} adapter={adapter} /> : (
        <>
          <WorkflowHeader workflowId={null} />
          <PanelState kind="empty" title="داده‌های گردش کار در دسترس نیست" />
        </>
      )}
    </section>
  )
}

function WorkflowHeader({ headingRef, workflowId, dates, date, onChange, onReturn, revisions, selectedRevision, onRevision,
  readStatus, onRefresh, isReading }: {
  headingRef?: Ref<HTMLHeadingElement>
  workflowId: WorkflowId | null
  dates?: readonly string[]
  date?: string
  onChange?: (date: string) => void
  onReturn?: () => void
  revisions?: readonly SnapshotIdentity[]
  selectedRevision?: string
  onRevision?: (id: string) => void
  readStatus?: string
  onRefresh?: () => void
  isReading?: boolean
}) {
  return (
    <header className="workflow-overview__header">
      <div>
        <h1 ref={headingRef} tabIndex={-1} id="workflow-overview-title">اتاق کنترل گردش کار</h1>
        <p>
          {workflowId ? 'کاوش وضعیت مراحل و گلوگاه‌های فرایند منتخب' : 'سهم موارد در مهلت مقرر (SLA) و گلوگاه‌ها · برای بررسی مراحل، یک فرایند را انتخاب کنید.'}
          <span role="status">{readStatus && <> · {readStatus}</>}</span>
        </p>
      </div>
      <div className="workflow-overview__header-actions">
        {workflowId && <Button className="workflow-overview__return" onClick={onReturn}
          icon={<ArrowRightOutlined aria-hidden="true" />}>بازگشت به نمای کلی</Button>}
        {dates && date && onChange && <PersianDatePicker dates={dates} date={date} onChange={onChange} />}
        {revisions && revisions.length > 1 && selectedRevision && onRevision && (
          <Select aria-label="نسخهٔ داده‌های گردش کار" value={selectedRevision} onChange={onRevision}
            popupMatchSelectWidth={false} style={{ minWidth: 160 }}
            options={revisions.map((revision) => ({
              value: revision.id,
              label: revision.revision === 'original' ? 'نسخهٔ اولیه'
                : 'بازنگری · ' + (revision.sourceArrivalCutoff.kind === 'dataset-drop'
                  ? fullDate(revision.sourceArrivalCutoff.throughDate)
                  : fullDate(revision.sourceArrivalCutoff.at.slice(0, 10))),
            }))} />
        )}
        {onRefresh && <Button size="small" icon={<ReloadOutlined aria-hidden />}
          aria-label="بارگیری دوبارهٔ داده‌های گردش کار" title="بارگیری دوبارهٔ داده‌های گردش کار"
          disabled={isReading} onClick={onRefresh} />}
      </div>
    </header>
  )
}

function WorkflowControl({ adapter }: { adapter: Promise<Pick<WorkflowControlAdapter, 'read'>> }) {
  const cacheScope = usePresentationReadScope()
  const [{ request, result, snapshots, isReading }, setRead] = useState<{
    request: WorkflowReadRequest
    result: WorkflowReadResult | null
    snapshots: readonly SnapshotIdentity[]
    isReading: boolean
  }>(() => {
    const request = {}
    const cached = workflowReads.get(cacheScope, workflowReadKey(request))
    return { request, result: cached ?? null, snapshots: cached?.read.availableSnapshots ?? [], isReading: true }
  })
  const [workflowId, setWorkflowId] = useState<WorkflowId | null>(null)
  const [stageByWorkflow, setStageByWorkflow] = useState<Partial<Record<WorkflowId, WorkflowStageId>>>({})
  const heading = useRef<HTMLHeadingElement>(null)
  const focusHeading = useRef(false)
  const investigating = workflowId !== null

  useEffect(() => {
    const lifetime = new AbortController()
    const revision = cacheScope?.revision
    const cacheRevision = cacheScope?.cacheRevision
    async function read() {
      let response: WorkflowReadResult
      try {
        const reader = await adapter
        if (lifetime.signal.aborted) return
        response = await reader.read(request, lifetime.signal)
      } catch {
        response = { kind: 'unavailable' }
      }
      if (lifetime.signal.aborted || revision !== cacheScope?.revision) return
      const denied = response.kind === 'unauthorized' || response.kind === 'unauthenticated'
      if (denied) cacheScope?.clear()
      else {
        const cached = response.kind === 'available' ? response : undefined
        workflowReads.set(cacheScope, cacheRevision, workflowReadKey(request), cached)
        if (!request.snapshotId && cached) {
          const { observationDate, id: snapshotId } = cached.read.selection.snapshot
          workflowReads.set(cacheScope, cacheRevision, workflowReadKey({ observationDate, snapshotId }), cached)
        }
      }
      setRead((current) => {
        if (current.request !== request) return current
        return {
          request,
          result: response,
          isReading: false,
          snapshots: response.kind === 'available' ? response.read.availableSnapshots
            : denied ? [] : current.snapshots,
        }
      })
    }
    void read()
    return () => lifetime.abort()
  }, [adapter, cacheScope, request])

  useEffect(() => {
    if (!focusHeading.current) return
    focusHeading.current = false
    heading.current?.focus()
  }, [investigating])

  function load(nextRequest: WorkflowReadRequest) {
    const cached = !investigating ? workflowReads.get(cacheScope, workflowReadKey(nextRequest)) : undefined
    setRead((current) => ({ ...current, request: nextRequest, result: cached ?? null, isReading: true }))
  }

  function changeView(nextWorkflowId: WorkflowId | null) {
    focusHeading.current = true
    setWorkflowId(nextWorkflowId)
  }

  const selection = result?.kind === 'available' ? result.read.selection : null
  const date = selection?.snapshot.observationDate ?? request.observationDate
  const dates = [...new Set(snapshots.map(({ observationDate }) => observationDate))].sort().reverse()
  const revisions = snapshots.filter((snapshot) => snapshot.observationDate === date)
  const selectedRevision = selection?.snapshot.id ?? request.snapshotId
  const loadingOverview = isReading && !selection && !investigating
  const readStatus = !investigating && isReading && selection ? 'در حال به‌روزرسانی داده‌ها'
    : loadingOverview ? 'در حال بارگیری وضعیت گردش کار' : undefined
  const canRefresh = result?.kind !== 'unauthorized' && result?.kind !== 'unauthenticated'

  function selectDate(observationDate: string) {
    if (observationDate === date) return
    const nextRequest = requestForObservationDate(snapshots, observationDate)
    if (nextRequest) load(nextRequest)
  }

  function selectRevision(id: string) {
    if (id === selectedRevision) return
    const nextRequest = requestForSnapshot(snapshots, id)
    if (nextRequest) load(nextRequest)
  }

  return (
    <>
      <WorkflowHeader headingRef={heading} workflowId={workflowId}
        dates={dates.length ? dates : undefined} date={date} onChange={selectDate}
        revisions={revisions} selectedRevision={selectedRevision} onRevision={selectRevision}
        readStatus={readStatus} onReturn={() => changeView(null)}
        onRefresh={canRefresh ? () => load({ ...request }) : undefined} isReading={isReading} />
      {workflowId ? isReading ? <PanelState kind="loading" title="در حال بارگیری نمای بررسی مراحل" /> : (
        <Suspense fallback={<PanelState kind="loading" title="در حال بارگیری نمای بررسی مراحل" />}>
          <WorkflowInvestigation snapshot={selection} workflowId={workflowId}
            stageId={stageByWorkflow[workflowId]} onSelectWorkflow={setWorkflowId}
            onSelectStage={(stageId) => setStageByWorkflow((previous) => ({ ...previous, [workflowId]: stageId }))} />
        </Suspense>
      ) : selection ? <WorkflowOverviewPage snapshot={selection} onInvestigate={changeView} />
        : loadingOverview && <WorkflowOverviewLoading />}
      {selection && (!investigating || !isReading) ? (
        <p className="workflow-overview__source">
          {selection.provenance.kind === 'backend' && 'داده‌های سامانه'}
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
      ) : !isReading && <WorkflowReadState result={result} />}
    </>
  )
}

function WorkflowReadState({ result }: { result: WorkflowReadResult | null }) {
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
        title={result.kind === 'invalid' ? 'پاسخ گردش کار معتبر نیست' : 'دریافت داده‌های گردش کار ممکن نبود'} />
    case 'available':
      return null
  }
}
