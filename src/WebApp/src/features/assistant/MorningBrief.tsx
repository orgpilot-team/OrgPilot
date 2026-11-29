import { Tag } from 'antd'
import { Fragment } from 'react'
import { SectionHeader } from '../../shared/design-system/patterns/Panel'
import { DataLimitations } from './DataLimitations'

type BriefItem = Readonly<{ title: string; detail: string; owner?: string; deadline?: string }>

export type MorningBriefReport = Readonly<{
  date: string
  scope: string
  health: { tone: 'success' | 'warning' | 'error'; label: string; summary: string }
  findings: readonly BriefItem[]
  decisions: readonly BriefItem[]
  followUps: readonly BriefItem[]
  dataLimitations?: readonly string[]
  dataLimitationDetails?: readonly { label: string; value: string }[]
}>

const reportDate = new Intl.DateTimeFormat('fa-IR', { dateStyle: 'long', timeZone: 'Asia/Tehran' })

function BriefSection({ title, kind, items }: {
  title: string
  kind: 'findings' | 'decisions' | 'follow-ups'
  items: readonly BriefItem[]
}) {
  const List = kind === 'findings' ? 'ol' : 'ul'
  return (
    <section className="didrah-assistant-brief-section" data-kind={kind}>
      <SectionHeader level={3} title={title} />
      <List className="didrah-assistant-brief-list" role="list">
        {items.map((item) => (
          <li key={item.title}>
            <h4>{item.title}</h4>
            <p>{item.detail}</p>
            {(item.owner || item.deadline) && (
              <dl className="didrah-assistant-brief-assignment">
                {item.owner && <div><dt>مسئول</dt><dd>{item.owner}</dd></div>}
                {item.deadline && <div><dt>مهلت</dt><dd>{item.deadline}</dd></div>}
              </dl>
            )}
          </li>
        ))}
      </List>
    </section>
  )
}

export function MorningBrief({ report }: { report: MorningBriefReport }) {
  const { date, scope, health, findings, decisions, followUps, dataLimitations, dataLimitationDetails } = report

  return (
    <div className="didrah-assistant-brief">
      <dl className="didrah-assistant-brief-meta">
        <div>
          <dt>تاریخ گزارش</dt>
          <dd><time dateTime={date}>{reportDate.format(new Date(date))}</time></dd>
        </div>
        <div>
          <dt>دامنهٔ مدیریتی</dt>
          <dd>{scope}</dd>
        </div>
      </dl>
      <section className="didrah-assistant-brief-health">
        <SectionHeader level={3} title="وضعیت کلی دامنه" actions={<Tag color={health.tone}>{health.label}</Tag>} />
        <p>{health.summary}</p>
      </section>
      <DataLimitations
        title="محدودیت‌های داده"
        items={dataLimitations}
        details={dataLimitationDetails?.length ? (
          <dl className="didrah-assistant-brief-limitation-details">
            {dataLimitationDetails.map(({ label, value }) => (
              <Fragment key={label}>
                <dt>{label}</dt>
                <dd>{value}</dd>
              </Fragment>
            ))}
          </dl>
        ) : undefined}
      />
      <BriefSection title="یافته‌های مهم" kind="findings" items={findings} />
      <BriefSection title="تصمیم‌های در انتظار مدیر" kind="decisions" items={decisions} />
      <BriefSection title="موارد نیازمند پیگیری" kind="follow-ups" items={followUps} />
    </div>
  )
}
