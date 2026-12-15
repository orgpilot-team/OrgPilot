import { LeftOutlined, RightOutlined } from '@ant-design/icons'
import { Button, Select } from 'antd'
import { useCallback, useEffect, useMemo, useState } from 'react'
import { useRevalidator } from 'react-router'
import type { ScopedPublishedReportVersion } from '../../shared/api/account-contract'
import { ProductHttpError } from '../../shared/api/product-http'
import { readPublishedReport, readReportDirectory } from '../../shared/api/published-report-api'
import type { PublishedReport, ReportReadAccess } from '../../shared/api/published-report-api'
import { PanelState } from '../../shared/design-system/patterns/PanelState'
import { PersianDatePicker } from '../../shared/design-system/patterns/PersianDatePicker'
import { accountLoginPath } from '../../shared/session/account-session'
import { usePresentationContext } from '../../shared/session/PresentationContext'
import { MorningReport } from './MorningReport'
import { reportDates } from './report-dates'
import { publicationDate, versionLabel } from './report-format'
import './reports.css'

type ReadFailure = 'forbidden' | 'unauthenticated' | 'conflict' | 'missing' | 'error'
type Read<T> = { kind: 'loading' } | { kind: 'available'; value: T } | { kind: ReadFailure }
type Selection = { date: string; versionRef?: string }

const reportCalendarLabels = {
  trigger: 'تاریخ گزارش',
  dialog: 'تقویم گزارش‌ها',
  available: 'روز دارای گزارش',
  unavailable: 'روز بدون گزارش',
  emptyMonth: 'در این ماه گزارشی منتشر نشده است.',
}

function failure(error: unknown): ReadFailure {
  if (!(error instanceof ProductHttpError)) return 'error'
  switch (error.status) {
    case 401: return 'unauthenticated'
    case 403: return 'forbidden'
    case 404: return 'missing'
    case 409: return 'conflict'
    default: return 'error'
  }
}

function FailureState({ kind, onRetry }: { kind: ReadFailure; onRetry: () => void }) {
  if (kind === 'unauthenticated') return <PanelState kind="warning" title="نشست شما پایان یافته است"
    action={<Button href={accountLoginPath}>ورود دوباره</Button>} />
  if (kind === 'forbidden') return <PanelState kind="warning" title="دسترسی به گزارش‌ها مجاز نیست" />
  const retry = <Button onClick={onRetry}>بارگیری دوباره</Button>
  if (kind === 'missing') return <PanelState kind="empty" title="این نسخهٔ گزارش در دسترس نیست" action={retry} />
  if (kind === 'conflict') return <PanelState kind="warning" title="اطلاعات گزارش‌ها تغییر کرده است" action={retry} />
  return <PanelState kind="error" title="خطا در بارگیری گزارش‌ها" action={retry} />
}

export function ReportsPage() {
  const { accountSession, readSuspended } = usePresentationContext()
  const managerId = accountSession?.managerId
  const { snapshotId, scopeId, organizationVersion, policyVersion } = accountSession?.dashboard ?? {}
  const access = useMemo(() => managerId && snapshotId && scopeId && organizationVersion && policyVersion
    ? { managerId, dashboard: { snapshotId, scopeId, organizationVersion, policyVersion } } : null,
  [managerId, snapshotId, scopeId, organizationVersion, policyVersion])

  return <section className="didrah-reports" aria-labelledby="didrah-reports-heading">
    {access ? <Reports access={access} suspended={readSuspended} /> : <>
      <header className="didrah-reports__header"><h1 id="didrah-reports-heading">گزارش‌ها</h1></header>
      <PanelState kind="warning" title="دسترسی به گزارش‌ها مجاز نیست" />
    </>}
  </section>
}

function Reports({ access, suspended }: { access: ReportReadAccess; suspended: boolean }) {
  const { revalidate } = useRevalidator()
  const [read, setRead] = useState<Read<ReturnType<typeof reportDates>>>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const [selection, setSelection] = useState<Selection>()
  const [wasSuspended, setWasSuspended] = useState(suspended)
  const hideReports = useCallback((kind: 'forbidden' | 'unauthenticated') => setRead({ kind }), [])

  if (wasSuspended !== suspended) {
    setWasSuspended(suspended)
    setRead({ kind: 'loading' })
  }

  useEffect(() => {
    if (suspended) return
    const controller = new AbortController()
    void readReportDirectory(access, controller.signal).then(versions => {
      controller.signal.throwIfAborted()
      setRead({ kind: 'available', value: reportDates(versions) })
    }).catch(error => {
      if (!controller.signal.aborted) setRead({ kind: failure(error) })
    })
    return () => controller.abort()
  }, [access, attempt, suspended])

  function retryDirectory(conflict: boolean) {
    setRead({ kind: 'loading' })
    if (conflict) void revalidate().then(() => setAttempt(previous => previous + 1), () => setRead({ kind: 'error' }))
    else setAttempt(previous => previous + 1)
  }

  const directory = read.kind === 'available' ? read.value : null
  const dates = directory ? [...directory.keys()] : []
  const date = selection && directory?.has(selection.date) ? selection.date : dates.at(0)
  const editions = date ? directory?.get(date) ?? [] : []
  const edition = editions.find(item => item.versionRef === selection?.versionRef) ?? editions[0]
  const index = date ? dates.indexOf(date) : -1
  const older = dates[index + 1]
  const newer = dates[index - 1]

  return <>
    <header className="didrah-reports__header">
      <h1 id="didrah-reports-heading">گزارش‌ها</h1>
      {date && edition && <div className="didrah-reports__controls">
        <div className="didrah-reports__dates" role="group" aria-label="انتخاب روز گزارش">
          <Button aria-label="گزارش قبلی" title="گزارش قبلی" icon={<RightOutlined aria-hidden />}
            disabled={!older} onClick={() => setSelection({ date: older })} />
          <PersianDatePicker dates={dates} date={date} labels={reportCalendarLabels}
            onChange={selected => { if (selected !== date) setSelection({ date: selected }) }} />
          <Button aria-label="گزارش بعدی" title="گزارش بعدی" icon={<LeftOutlined aria-hidden />}
            disabled={!newer} onClick={() => setSelection({ date: newer })} />
        </div>
        {editions.length > 1 && <Select aria-label="نسخهٔ گزارش" value={edition.versionRef} popupMatchSelectWidth={false}
          onChange={versionRef => setSelection({ date, versionRef })}
          options={editions.map(item => ({ value: item.versionRef,
            label: `${versionLabel(item.versionKind)} · ${publicationDate(item.publishedAt)}` }))} />}
      </div>}
    </header>
    {read.kind === 'loading' ? <PanelState kind="loading" title="در حال بارگیری گزارش‌ها" />
      : read.kind !== 'available' ? <FailureState kind={read.kind} onRetry={() => retryDirectory(read.kind === 'conflict')} />
        : date && edition ? <ReportEdition key={`${attempt}:${edition.versionRef}`} access={access} edition={edition} date={date}
          onConflict={() => retryDirectory(true)}
          onAccessLost={hideReports} />
          : <PanelState kind="empty" title="گزارش صبحگاهی منتشرشده‌ای وجود ندارد" />}
  </>
}

function ReportEdition({ access, edition, date, onConflict, onAccessLost }: {
  access: ReportReadAccess
  edition: ScopedPublishedReportVersion
  date: string
  onConflict: () => void
  onAccessLost: (kind: 'forbidden' | 'unauthenticated') => void
}) {
  const [read, setRead] = useState<Read<PublishedReport>>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)

  // A change of date or edition replaces this component and cancels its request.
  useEffect(() => {
    const controller = new AbortController()
    void readPublishedReport(access, edition, controller.signal).then(value => {
      if (!controller.signal.aborted) setRead({ kind: 'available', value })
    }).catch(error => {
      if (controller.signal.aborted) return
      const kind = failure(error)
      if (kind === 'forbidden' || kind === 'unauthenticated') onAccessLost(kind)
      else setRead({ kind })
    })
    return () => controller.abort()
  }, [access, edition, attempt, onAccessLost])

  if (read.kind === 'available') return <MorningReport report={read.value} date={date} access={access} />
  if (read.kind === 'loading') return <PanelState kind="loading" title="در حال بارگیری نسخهٔ گزارش" />
  return <FailureState kind={read.kind} onRetry={read.kind === 'conflict' ? onConflict : () => {
    setRead({ kind: 'loading' })
    setAttempt(previous => previous + 1)
  }} />
}
