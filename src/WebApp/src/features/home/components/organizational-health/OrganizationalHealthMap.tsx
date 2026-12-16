import { useId, useLayoutEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { Panel, SectionHeader } from '../../../../shared/design-system/patterns/Panel'
import { PanelState } from '../../../../shared/design-system/patterns/PanelState'
import { HealthDetails, healthStatusLabels, OrganizationalHealthNode, unavailable } from './OrganizationalHealthNode'
import type { OrganizationalHealthNodeData } from './OrganizationalHealthNode'
import { connection, layoutHealth } from './health-layout'
import { summarizeHealth } from './health-summary'
import './organizational-health.css'

function HealthNetwork({ root, titleId }: { root: OrganizationalHealthNodeData; titleId: string }) {
  const [selectedId, select] = useState<string>()
  const [open, setOpen] = useState(false)
  const viewport = useRef<HTMLDivElement>(null)
  const { points, width, height } = useMemo(() => layoutHealth(root), [root])
  const summaries = useMemo(() => summarizeHealth(root), [root])
  const [hoveredId, setHovered] = useState<string>()
  const [focusedId, setFocused] = useState<string>()
  const active = points.find(point => point.node.id === (hoveredId ?? focusedId))
  const selected = points.find(point => point.node.id === selectedId)
  useLayoutEffect(() => {
    const element = viewport.current
    if (!element) return
    const network = element.querySelector<HTMLElement>('.health-network')
    if (!network) return
    function fit() {
      if (!element || !network || !element.clientWidth) return
      const available = Math.max(0, window.innerHeight - 370)
      network.style.zoom = String(Math.max(.65, Math.min(1, element.clientWidth / width, available / height)))
      element.scrollLeft = (element.clientWidth - element.scrollWidth) / 2
    }
    fit()
    const observer = new ResizeObserver(fit)
    observer.observe(element)
    window.addEventListener('resize', fit)
    return () => { observer.disconnect(); window.removeEventListener('resize', fit) }
  }, [width, height])

  return (
    <>
      <ul className="health-summary" aria-label="تعداد گره‌ها بر اساس سلامت مستقیم">
        <li className="health-summary__label">سلامت مستقیم</li>
        {Object.entries({ ...healthStatusLabels, unavailable }).map(([status, label]) => (
          <li key={status} data-status={status}>
            {label}
            <bdi>{points.filter(({ node }) => (node.classification ?? 'unavailable') === status).length.toLocaleString('fa-IR')}</bdi>
          </li>
        ))}
      </ul>
      <div className="health-viewport didrah-scrollbar didrah-scrollbar--inset" ref={viewport}
        role="group" tabIndex={0} aria-labelledby={titleId}>
        <div className="health-network" style={{ minWidth: width, height }}>
          <svg viewBox={`${-width / 2} ${-height / 2} ${width} ${height}`} preserveAspectRatio="none" aria-hidden="true">
            {points.map(point => {
              if (!point.parent) return null
              const lit = point === active || point === active?.parent || point.parent === active
              const path = connection(point, point.parent)
              return (
                <g key={point.node.id} data-status={summaries.get(point.node.id)?.attention} data-lit={lit}>
                  <path d={path} vectorEffect="non-scaling-stroke" />
                  <path d={path} vectorEffect="non-scaling-stroke" className="health-link-light" />
                </g>
              )
            })}
          </svg>
          {points.map(({ node, x, y, size, parent }) => (
            <OrganizationalHealthNode key={node.id} node={node} parentName={parent?.node.name}
              summary={summaries.get(node.id)!}
              onHover={setHovered} onNodeFocus={setFocused}
              level={!parent ? 'root' : parent.parent ? 'team' : 'unit'}
              style={{ left: `${50 + 100 * x / width}%`, top: height / 2 + y, width: size, height: size }}
              onOpen={() => {
                select(node.id)
                setOpen(true)
              }} />
          ))}
        </div>
      </div>
      <HealthDetails node={selected?.node} parentName={selected?.parent?.node.name} open={open}
        summary={selected && summaries.get(selected.node.id)}
        onClose={() => setOpen(false)} afterClose={() => select(undefined)} />
    </>
  )
}

export function OrganizationalHealthMap({ nodes, state }: { nodes?: readonly OrganizationalHealthNodeData[]; state?: ReactNode }) {
  const titleId = useId()
  return (
    <section className="organizational-health-map" aria-labelledby={titleId} dir="rtl">
      <Panel density="compact" surface="raised">
        <SectionHeader id={titleId} level={2} title="نقشهٔ سلامت سازمان"
          description="عدد هر گره میانگین تحقق هدف در آن و زیرمجموعه‌هایش است. هاله شدیدترین وضعیت را نشان می‌دهد. برای دیدن شواهد، گره را انتخاب کنید."
          actions={<span>میانگین از ۱۰۰</span>} />
        {nodes?.[0]?.review && <p className="health-details__method">از آغاز هفتهٔ کامل قبل تا روز مرجع · وضعیت بر اساس هدف روز مرجع، تکرار در هفتهٔ قبل و سیگنال‌های فعال</p>}
        {state ?? (nodes?.length ? <HealthNetwork root={nodes[0]} titleId={titleId} /> : (
          <PanelState kind="empty" title="دامنه‌ای برای نمایش وجود ندارد" />
        ))}
      </Panel>
    </section>
  )
}
