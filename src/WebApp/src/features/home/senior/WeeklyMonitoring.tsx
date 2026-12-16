import { useAssistantPanel } from '../../../app/shell/assistant-panel-context'
import { usePresentationContext } from '../../../shared/session/PresentationContext'
import { Button } from 'antd'
import { useEffect, useRef } from 'react'
import { useSearchParams } from 'react-router'
import { fullDate } from '../../../shared/design-system/patterns/reference-date-format'
import { WeeklyEffect } from '../../decisions/WeeklyEffect'
import { useWeeklyDecisions, stages } from '../../decisions/weekly'
import { weeklyCard } from '../../decisions/WeeklyDecision'
import { DecisionWorklist } from '../components/decision-worklist/DecisionWorklist'
import type { DecisionWorklistEntry } from '../components/decision-worklist/DecisionItem'
import { DecisionImpact } from '../components/decision-impact/DecisionImpact'

export function WeeklyMonitoring() {
  const { items, error, retry } = useWeeklyDecisions()
  const [params] = useSearchParams()
  const target = params.get('decision')
  const section = useRef<HTMLDivElement>(null)
  const found = items.some(d => d.entry.jobId === target)
  useEffect(() => {
    const node = section.current
    const pane = node?.closest('.didrah-application-page-scroll')
    if (found && node && pane) pane.scrollTop += node.getBoundingClientRect().top - pane.getBoundingClientRect().top - 12
  }, [target, found])
  const { dashboardAccessKey } = usePresentationContext()
  const { preview } = useAssistantPanel()
  const pending = preview && preview.access === dashboardAccessKey &&
    !items.some(d => d.entry.jobId === preview.item.entry.jobId) ? preview.item : undefined
  const decisions = (pending ? [pending, ...items] : items).map((item): DecisionWorklistEntry => {
    const { entry, metric, action, criterion, risk } = item
    const card = weeklyCard(item)
    const last = item.progress?.at(-1)
    const status = !entry.registeredAt ? 'Pending' : entry.confirmedAt ? 'Confirmed' : 'Registered'
    return {
      reviewStatus: last ? stages[last.stage] : entry.assignmentId ? (entry.startedAt ? 'در حال بررسی' : 'واگذارشده') : undefined,
      id: entry.jobId, conversationId: entry.conversationId, status, title: card.title,
      scope: card.scope, proposer: status === 'Pending' ? 'دستیار دیدراه' : 'مدیر ارشد', source: 'گفت‌وگو · ' + fullDate(entry.decisionDay) + (entry.registeredAt ? ' · ساعت ثبت ' + new Date(entry.registeredAt).toLocaleTimeString('fa-IR', {hour:'2-digit', minute:'2-digit'}) : ''),
      isAuthor: true, deadline: entry.proposedDue, createdOn: entry.decisionDay,
      problem: card.summary, selectedOption: action, rationale: 'تکرار تأخیر در پاسخ اول در هفتهٔ بررسی‌شده',
      impact: { estimate: card.estimatedImpact, cost: card.estimatedCost, risks: risk, confidence: card.confidence },
      execution: { owner: card.owner, targetKpi: metric.label, targetCondition: criterion,
        guardrail: 'پایش صف شکایات', measurementPeriod: 'هفتهٔ پس از اجرا',
        plan: last ? stages[last.stage] + ' · ' + fullDate(last.day) + ' · ' + last.report : entry.assignmentId ? 'بررسی صف پاسخ اول و ظرفیت شیفت‌ها · ' +
          (entry.startedAt ? 'مدیر پشتیبانی شروع بررسی را ثبت کرد' : 'واگذارشده · در انتظار شروع بررسی') :
          status === 'Pending' ? 'پیشنهاد در انتظار بررسی مدیر است.' : 'بررسی زمان تشکیل صف و ظرفیت شیفت‌ها در انتظار پیگیری مدیر است. اجرای اقدام ثبت نشده است.' },
      evidence: { kpis: [metric.label], signals: [], supporting: card.evidence.join(' / '),
        reference: metric.measure + ' · ' + metric.receipt + ' · ' + entry.jobId },
      history: status === 'Pending' ? [] : [{ date: entry.decisionDay, event: entry.confirmedAt ? 'تأیید و ثبت تصمیم' : 'ثبت قبلی تصمیم',
        actor: 'مدیر ارشد', status }],
    }
  })
  const chosen = decisions.find(d => d.id === target && d.status === 'Confirmed') ?? decisions.find(d=>d.status === 'Confirmed')
  const focused = items.find(item => item.entry.jobId === chosen?.id)
  if (error) return <DecisionWorklist state={<div role="alert">دریافت تصمیم‌ها ممکن نشد. <Button onClick={retry}>تلاش دوباره</Button></div>} />
  return <>
    <div ref={section} id="decisions">
      <DecisionWorklist key={String(target) + String(found) + String(Boolean(pending))} initialFilter={found && chosen?.id === target ? 'Confirmed' : 'all'} decisions={!pending && chosen ? [chosen, ...decisions.filter(d => d !== chosen)] : decisions}
        state={!decisions.length ? <span>هنوز تصمیمی ثبت نشده است.</span> : undefined} />
    </div>
    {focused && <DecisionImpact state={<WeeklyEffect item={focused} />} />}
  </>
}
