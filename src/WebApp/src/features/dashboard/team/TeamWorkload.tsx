import { useInView } from 'motion/react'
import { useMemo, useRef } from 'react'
import type { CSSProperties } from 'react'
import { Panel, SectionHeader } from '../../../shared/design-system/patterns/Panel'
import { PanelState } from '../../../shared/design-system/patterns/PanelState'
import { useDidrahTheme } from '../../../shared/design-system/theme/DidrahThemeProvider'
import type { ThemeName } from '../../../shared/design-system/tokens/theme-contract'
import { ChartHost } from '../../../shared/visualization/charts/ChartHost'
import { chartThemes } from '../../../shared/visualization/charts/chart-theme'
import type { ChartOption } from '../../../shared/visualization/charts/echarts-runtime'
import type { TeamWorkload as Workload, TeamWorkloadRow } from '../analytics/scoped-dashboard-model'
import './team-workload.css'

const count = new Intl.NumberFormat('fa-IR')
const openTasksLabel = 'تعداد کارهای باز'

type TeamWorkloadProps = {
  workload: Workload | undefined
  loading: boolean
}

export function createTeamWorkloadOption(rows: readonly TeamWorkloadRow[], theme: ThemeName): ChartOption {
  const palette = chartThemes[theme]
  const labelColor = palette.theme.valueAxis.axisLabel.color
  const longestCount = rows.reduce((length, row) => Math.max(length, count.format(row.open_tasks).length), 1)

  return {
    animation: false,
    grid: { top: 12, bottom: 50, left: 20 + longestCount * 9, right: 64 },
    xAxis: {
      type: 'value', inverse: true, min: 0, minInterval: 1,
      name: openTasksLabel, nameLocation: 'middle', nameGap: 30, nameTextStyle: { color: labelColor },
      axisLabel: { formatter: count.format },
    },
    yAxis: {
      type: 'category', position: 'right', inverse: true,
      data: rows.map(({ member_id }) => member_id),
      axisLabel: { interval: 0, formatter: (id) => `\u2066${id}\u2069` },
    },
    series: [{
      type: 'bar',
      name: openTasksLabel,
      data: rows.map(({ member_id, open_tasks }) => ({ name: member_id, value: open_tasks })),
      barMaxWidth: 16,
      silent: true,
      itemStyle: { color: palette.primary, borderRadius: [4, 0, 0, 4] },
      label: { show: true, position: 'outside', color: labelColor, formatter: ({ dataIndex }) => count.format(rows[dataIndex].open_tasks) },
    }],
  }
}

function TeamWorkloadPlot({ rows }: { rows: readonly TeamWorkloadRow[] }) {
  const { theme } = useDidrahTheme()
  const plot = useRef<HTMLDivElement>(null)
  const visible = useInView(plot, { once: true })
  const option = useMemo(() => createTeamWorkloadOption(rows, theme), [rows, theme])
  const style = { '--didrah-chart-height': `${4 + 2 * rows.length}rem` } as CSSProperties

  return (
    <div className="team-workload-plot" ref={plot} style={style}>
      {visible && <ChartHost name={`${openTasksLabel} هر عضو تیم`} option={option} />}
    </div>
  )
}

function TeamWorkloadContent({ workload, loading }: TeamWorkloadProps) {
  if (loading) return <PanelState kind="loading" title="در حال بارگیری داده‌های بار کاری" />
  if (workload?.kind !== 'available') return <PanelState kind="warning" title="داده‌های بار کاری در دسترس نیست" />
  const { rows } = workload
  if (rows.length === 0) return <PanelState kind="empty" title="عضوی برای نمایش در این تاریخ مرجع وجود ندارد" />

  return (
    <>
      <TeamWorkloadPlot rows={rows} />
      <details className="team-workload-table">
        <summary>جدول توزیع بار کاری</summary>
        <table>
          <caption>کارهای باز اعضای تیم</caption>
          <thead><tr><th scope="col">شناسهٔ عضو</th><th scope="col">{openTasksLabel}</th></tr></thead>
          <tbody>
            {rows.map(({ member_id, open_tasks }) => (
              <tr key={member_id}>
                <th scope="row"><bdi dir="ltr">{member_id}</bdi></th>
                <td>{count.format(open_tasks)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </details>
    </>
  )
}

export function TeamWorkload(props: TeamWorkloadProps) {
  return (
    <section dir="rtl" aria-labelledby="team-dashboard-workload-heading">
      <Panel density="compact" surface="raised">
        <SectionHeader id="team-dashboard-workload-heading" level={2} title="اعضای تیم و توزیع بار کاری" />
        <TeamWorkloadContent {...props} />
      </Panel>
    </section>
  )
}
