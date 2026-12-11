import { Button, Space } from 'antd'
import { useState } from 'react'
import type { FormEvent } from 'react'
import type { Decision, MetricCriterion, ReportProposal, Worklist } from './decision-worklist'

export type SubmitDecision = (path: string, body: unknown) => void

const value = (data: FormData, name: string) => String(data.get(name) ?? '').trim()
const readScopes = (data: FormData) => value(data, 'scopes').split(/[,،\s]+/u).filter(Boolean)

function metric(data: FormData, prefix: string): MetricCriterion {
  return {
    kpiId: value(data, prefix + 'Kpi'),
    entityId: value(data, prefix + 'Scope'),
    value: Number(value(data, prefix + 'Value')),
    comparison: Number(value(data, prefix + 'Comparison')),
  }
}

function CriterionFields({ prefix, title, initial }: {
  prefix: string; title: string; initial?: MetricCriterion
}) {
  return (
    <fieldset>
      <legend>{title}</legend>
      <label>شناسه شاخص <input name={prefix + 'Kpi'} required maxLength={100} defaultValue={initial?.kpiId} /></label>
      <label>شناسه دامنه <input name={prefix + 'Scope'} required maxLength={100} defaultValue={initial?.entityId} /></label>
      <label>مقدار <input name={prefix + 'Value'} required type="number" step="any" defaultValue={initial?.value} /></label>
      <label>شرط <select name={prefix + 'Comparison'} defaultValue={initial?.comparison ?? 1}>
        <option value={0}>بیشتر از</option>
        <option value={1}>حداقل</option>
        <option value={2}>کمتر از</option>
        <option value={3}>حداکثر</option>
      </select></label>
    </fieldset>
  )
}

export function DecisionDraftForm({ scopes, decision, submit, busy }: {
  scopes: string[]; decision?: Decision; submit: SubmitDecision; busy: boolean
}) {
  const [id] = useState(() => decision?.id ?? crypto.randomUUID())
  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const data = new FormData(event.currentTarget)
    submit('', {
      id,
      action: value(data, 'action'),
      affectedScopes: readScopes(data),
      deadline: value(data, 'deadline'),
      expectedCardVersion: decision?.cardVersion,
      criterion: {
        target: metric(data, 'target'),
        guardrail: metric(data, 'guardrail'),
        measurementDays: Number(value(data, 'days')),
      },
    })
  }

  return (
    <form onSubmit={save}>
      <fieldset disabled={busy}>
        <legend>{decision ? 'اصلاح پیشنهاد' : 'پیشنهاد تصمیم دستی'}</legend>
        <label>اقدام پیشنهادی <textarea name="action" required maxLength={2000} defaultValue={decision?.action ?? ''} /></label>
        <label>شناسهٔ همهٔ دامنه‌های تحت تأثیر <input name="scopes" required
          defaultValue={decision?.affectedScopes?.join('، ') ?? (scopes.length === 1 ? scopes[0] : '')} /></label>
        <p>دامنه‌های زیرمجموعهٔ شما {scopes.join('، ')}</p>
        <label>مهلت <input name="deadline" type="date" required defaultValue={decision?.deadline ?? ''} /></label>
        <CriterionFields prefix="target" title="معیار موفقیت" initial={decision?.criterion?.target} />
        <CriterionFields prefix="guardrail" title="حد محافظ" initial={decision?.criterion?.guardrail} />
        <label>روزهای سنجش <input name="days" type="number" required min={3} max={5}
          defaultValue={decision?.criterion?.measurementDays ?? 3} /></label>
        <Button htmlType="submit" type="primary">ارسال برای بررسی</Button>
      </fieldset>
    </form>
  )
}

export function ReportProposalForm({ proposal, submit, busy }: {
  proposal: ReportProposal; submit: SubmitDecision; busy: boolean
}) {
  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    submit('/from-report', { sourceRef: proposal.sourceRef, affectedScopes: readScopes(new FormData(event.currentTarget)) })
  }

  return (
    <form onSubmit={save}>
      <fieldset disabled={busy}>
        <legend>پیشنهاد گزارش</legend>
        <p>{proposal.action}</p>
        <label>همهٔ دامنه‌های تحت تأثیر <input name="scopes" required
          defaultValue={proposal.requiredScopes.join('، ')} /></label>
        <Button htmlType="submit" type="primary">ایجاد کارت برای بررسی</Button>
      </fieldset>
    </form>
  )
}

export function DecisionReviewForm({ decision, context, submit, busy }: {
  decision: Decision; context: Worklist['worklist']; submit: SubmitDecision; busy: boolean
}) {
  const [tasks, setTasks] = useState(() => [crypto.randomUUID()])
  const [measurement, setMeasurement] = useState(tasks[0])
  function review(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const data = new FormData(event.currentTarget)
    submit('/' + decision.id + '/review', {
      review: {
        commandId: crypto.randomUUID(), expectedCardVersion: decision.cardVersion,
        expectedCardHash: decision.cardHash, action: 0, editRequest: null,
      },
      tasks: tasks.map(id => ({
        id, startsMeasurement: id === measurement,
        action: value(data, id + 'action'),
        scopeId: value(data, id + 'scope'),
        assigneeId: value(data, id + 'owner'),
        dueAt: new Date(value(data, id + 'due')).toISOString(),
        prerequisiteId: value(data, id + 'before') || null,
      })),
    })
  }

  function requestChange(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const data = new FormData(event.currentTarget)
    const edit = (event.nativeEvent as SubmitEvent).submitter?.getAttribute('value') === 'edit'
    submit('/' + decision.id + '/review', {
      review: {
        commandId: crypto.randomUUID(), expectedCardVersion: decision.cardVersion,
        expectedCardHash: decision.cardHash, action: edit ? 1 : 2, editRequest: edit ? value(data, 'feedback') : null,
      },
      tasks: [],
    })
  }

  return (
    <>
      <form onSubmit={review}>
        <fieldset disabled={busy}>
          <legend>برنامهٔ اجرای تصمیم</legend>
          {tasks.map((id, index) => (
            <fieldset key={id}>
              <legend>وظیفهٔ {index + 1}</legend>
              <label>شرح <input name={id + 'action'} required maxLength={1000} /></label>
              <label>دامنه <select name={id + 'scope'} required>
                {context.visibleScopes.map(scope => <option key={scope}>{scope}</option>)}
              </select></label>
              <label>مسئول <select name={id + 'owner'} required>
                {context.assignableManagers.map(manager => <option key={manager.id} value={manager.id}>
                  {manager.id} · {manager.scopeId}
                </option>)}
              </select></label>
              <label>سررسید <input name={id + 'due'} required type="datetime-local" /></label>
              <label>پیش‌نیاز <select name={id + 'before'}>
                <option value="">بدون پیش‌نیاز</option>
                {tasks.slice(0, index).map((task, index) => <option key={task} value={task}>وظیفهٔ {index + 1}</option>)}
              </select></label>
              <label><input type="radio" name="measurement" checked={measurement === id}
                onChange={() => setMeasurement(id)} /> آغاز سنجش اثر با اجرای این وظیفه</label>
            </fieldset>
          ))}
          <Space wrap>
            <Button onClick={() => setTasks([...tasks, crypto.randomUUID()])} disabled={tasks.length >= 50}>
              افزودن وظیفه
            </Button>
            <Button onClick={() => {
              if (measurement === tasks.at(-1)) setMeasurement(tasks[0])
              setTasks(tasks.slice(0, -1))
            }} disabled={tasks.length < 2}>حذف آخرین وظیفه</Button>
            <Button type="primary" htmlType="submit">تأیید و زمان‌بندی</Button>
          </Space>
        </fieldset>
      </form>
      <form onSubmit={requestChange}>
        <fieldset disabled={busy}>
          <legend>درخواست اصلاح یا رد</legend>
          <label>دلیل اصلاح <input name="feedback" required maxLength={2000} /></label>
          <Space wrap>
            <Button value="edit" htmlType="submit">درخواست اصلاح</Button>
            <Button value="reject" htmlType="submit" formNoValidate danger>رد تصمیم</Button>
          </Space>
        </fieldset>
      </form>
    </>
  )
}
