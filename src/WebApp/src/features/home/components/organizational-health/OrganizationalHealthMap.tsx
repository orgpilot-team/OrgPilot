import { useId } from 'react'
import type { CSSProperties, ReactNode } from 'react'
import { Panel, SectionHeader } from '../../../../shared/design-system/patterns/Panel'
import { PanelState } from '../../../../shared/design-system/patterns/PanelState'
import { healthStatusLabels, OrganizationalHealthNode } from './OrganizationalHealthNode'
import type { OrganizationalHealthNodeData } from './OrganizationalHealthNode'
import './organizational-health.css'

function countLeaves(nodes: readonly OrganizationalHealthNodeData[]): number {
  return nodes.reduce((total, { children }) => total + (children?.length ? countLeaves(children) : 1), 0)
}

function OrganizationalHealthBranches({ nodes, depth = 0 }: {
  nodes: readonly OrganizationalHealthNodeData[]
  depth?: number
}) {
  return (
    <ul className="organizational-health-branches" data-depth={depth} role="list">
      {nodes.map(node => (
        <li className="organizational-health-branch" key={node.id}>
          <OrganizationalHealthNode node={node} />
          {node.children && node.children.length > 0 && (
            <OrganizationalHealthBranches nodes={node.children} depth={depth + 1} />
          )}
        </li>
      ))}
    </ul>
  )
}

export function OrganizationalHealthMap({ nodes, state }: { nodes?: readonly OrganizationalHealthNodeData[]; state?: ReactNode }) {
  const titleId = useId()
  const treeStyle = nodes?.length ? {
    '--health-leaf-count': countLeaves(nodes),
    '--health-unit-count': nodes.reduce((total, { children }) => total + (children?.length ?? 0), 0),
  } as CSSProperties : undefined

  return (
    <section className="organizational-health-map" aria-labelledby={titleId} dir="rtl">
      <Panel density="compact" surface="raised">
        <SectionHeader id={titleId} level={2} title="نقشهٔ سلامت سازمان" actions={(
          <div className="organizational-health-map__key">
            <span>امتیاز سلامت از ۱۰۰</span>
            <ul className="organizational-health-map__legend" aria-label="وضعیت‌های سلامت" role="list">
              {Object.entries(healthStatusLabels).map(([status, label]) => (
                <li key={status} data-status={status}>{label}</li>
              ))}
            </ul>
          </div>
        )} />
        {state ?? (nodes && nodes.length > 0 ? (
          <div className="organizational-health-map__viewport didrah-scrollbar didrah-scrollbar--inset"
            role="group" aria-labelledby={titleId} tabIndex={0} style={treeStyle}>
            <OrganizationalHealthBranches nodes={nodes} />
          </div>
        ) : (
          <PanelState kind="empty" title="دامنه‌ای برای نمایش وجود ندارد" />
        ))}
      </Panel>
    </section>
  )
}
