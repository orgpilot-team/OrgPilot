import { BarChartOutlined, LeftOutlined, MessageOutlined, RocketOutlined } from '@ant-design/icons'
import { Modal } from 'antd'
import { motion, useReducedMotion } from 'motion/react'
import { useState } from 'react'
import { Panel, SectionHeader } from '../../../shared/design-system/patterns/Panel'
import type { ExplorerUnit } from './senior-dashboard-model'

const icons = { commercial: BarChartOutlined, operations: RocketOutlined, support: MessageOutlined }

export function OrganizationalExplorer({ units }: { units: readonly ExplorerUnit[] | undefined }) {
  const reducedMotion = useReducedMotion()
  const [selected, setSelected] = useState<ExplorerUnit | null>(null)

  return (
    <section className="senior-dashboard-explorer" aria-labelledby="senior-dashboard-explorer-heading">
      <Panel density="compact" surface={units?.length ? 'raised' : 'base'}>
        <SectionHeader id="senior-dashboard-explorer-heading" level={2} title="کاوش واحدهای سازمانی" />
        {units?.length ? <div className="senior-dashboard-unit-list">
          {units.map((unit) => {
            const Icon = icons[unit.icon]
            return (
              <motion.button
                type="button"
                key={unit.id}
                className="senior-dashboard-unit"
                whileTap={reducedMotion ? undefined : { scale: 0.985 }}
                transition={{ duration: 0.16, ease: 'easeOut' }}
                onClick={() => setSelected(unit)}
              >
                <span className="senior-dashboard-unit-icon" aria-hidden="true"><Icon /></span>
                <span><strong>{unit.name}</strong><small>{unit.description}</small></span>
                <LeftOutlined className="senior-dashboard-unit-arrow" aria-hidden="true" />
              </motion.button>
            )
          })}
        </div> : <p>داده‌ای برای نمایش وجود ندارد.</p>}
      </Panel>
      <Modal
        title={selected?.name}
        open={selected !== null}
        footer={null}
        onCancel={() => setSelected(null)}
        width={420}
        transitionName={reducedMotion ? '' : undefined}
        maskTransitionName={reducedMotion ? '' : undefined}
      >
        <p>{selected?.description}. جزئیات واحد در مرحلهٔ بعد در دسترس خواهد بود.</p>
      </Modal>
    </section>
  )
}
