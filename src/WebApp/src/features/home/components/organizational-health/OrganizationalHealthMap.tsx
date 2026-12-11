import { useId } from 'react'
import { Panel, SectionHeader } from '../../../../shared/design-system/patterns/Panel'
import { PanelState } from '../../../../shared/design-system/patterns/PanelState'
import { healthStatusLabels, OrganizationalHealthNode } from './OrganizationalHealthNode'
import type { OrganizationalHealthNodeData } from './OrganizationalHealthNode'
import './organizational-health.css'

function OrganizationalHealthBranches({ nodes, depth = 0 }: {
  nodes: readonly OrganizationalHealthNodeData[]
  depth?: number
}) {
  return (
    <ul className="organizational-health-branches" data-depth={depth} role="list">
      {nodes.map(node => (
        <li className="organizational-health-branch" key={node.id}>
          <OrganizationalHealthNode node={node} name={depth === 0
            ? node.name.replace(/\s+\(کل سازمان\)$/u, '')
            : node.name.replace(/^(واحد|تیم)\s+/u, '')} />
          {node.children && node.children.length > 0 && (
            <OrganizationalHealthBranches nodes={node.children} depth={depth + 1} />
          )}
        </li>
      ))}
    </ul>
  )
}

export function OrganizationalHealthMap({ nodes }: { nodes?: readonly OrganizationalHealthNodeData[] }) {
  const titleId = useId()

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
        {nodes && nodes.length > 0 ? (
          <div className="organizational-health-map__viewport" role="group" aria-labelledby={titleId} tabIndex={0}>
            <OrganizationalHealthBranches nodes={nodes} />
          </div>
        ) : (
          <PanelState kind="empty" title="داده‌های نقشهٔ سلامت سازمان در دسترس نیست" />
        )}
      </Panel>
    </section>
  )
}
