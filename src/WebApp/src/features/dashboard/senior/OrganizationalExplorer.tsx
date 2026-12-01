import { BarChartOutlined, LeftOutlined, MessageOutlined, RocketOutlined } from '@ant-design/icons'
import { Modal } from 'antd'
import { motion, useReducedMotion } from 'motion/react'
import { useState } from 'react'
import { Panel, SectionHeader } from '../../../shared/design-system/patterns/Panel'

const units = [
  { name: 'فروش', description: 'عملکرد تجاری و کانال‌ها', icon: <BarChartOutlined /> },
  { name: 'عملیات', description: 'عملکرد انبار و ارسال', icon: <RocketOutlined /> },
  { name: 'پشتیبانی', description: 'عملکرد خدمات مشتری', icon: <MessageOutlined /> },
] as const

type Unit = typeof units[number]

export function OrganizationalExplorer() {
  const reducedMotion = useReducedMotion()
  const [selected, setSelected] = useState<Unit | null>(null)

  return (
    <section className="senior-dashboard-explorer" aria-labelledby="senior-dashboard-explorer-heading">
      <Panel density="compact" surface="raised">
        <SectionHeader id="senior-dashboard-explorer-heading" level={2} title="کاوش واحدهای سازمانی" />
        <div className="senior-dashboard-unit-list">
          {units.map((unit) => (
            <motion.button
              type="button"
              key={unit.name}
              className="senior-dashboard-unit"
              whileTap={reducedMotion ? undefined : { scale: 0.985 }}
              transition={{ duration: 0.16, ease: 'easeOut' }}
              onClick={() => setSelected(unit)}
            >
              <span className="senior-dashboard-unit-icon" aria-hidden="true">{unit.icon}</span>
              <span><strong>{unit.name}</strong><small>{unit.description}</small></span>
              <LeftOutlined className="senior-dashboard-unit-arrow" aria-hidden="true" />
            </motion.button>
          ))}
        </div>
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
