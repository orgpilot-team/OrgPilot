import assert from 'node:assert/strict'
import { readFile, readdir } from 'node:fs/promises'
import { test } from 'node:test'
import reference from '../../src/features/dashboard/fixtures/scoped-reference-data.json' with { type: 'json' }
import workload from '../../src/features/dashboard/fixtures/team-workload-reference-data.json' with { type: 'json' }

test('production build contains the Dashboard without the development mock', async () => {
  const dist = new URL('../../dist/', import.meta.url)
  const files = await readdir(dist, { recursive: true })
  const inspectable = files.filter((file) => /\.(?:html|js|json|map)$/.test(file))
  assert.ok(inspectable.some((file) => file.endsWith('.js')), 'Run the production build first.')
  const delivered = await Promise.all(inspectable.map((file) => readFile(new URL(file.replaceAll('\\', '/'), dist), 'utf8')))
  assert.ok(delivered.some((source) => source.includes('داشبورد مدیریتی')))
  const teamIds = Object.entries(reference.definitions).filter(([, { scopeId }]) => scopeId.startsWith('T_')).map(([id]) => id)
  const memberIds = new Set(workload.snapshots.flatMap(({ workloads }) =>
    Object.values(workloads).flatMap((rows) => rows?.map(({ member_id }) => member_id) ?? [])))
  // The Dashboard card adapter uses K_OPS_ONTIME in production.
  for (const marker of ['__didrah-dev/senior-dashboard', 'didrahDevLateArrival', 'arka-reference-066-070',
    'arka-reference-090-090', 'development-mock', 'scoped-reference-data', 'K_SAL_B2C_REV', 'K_SAL_CONV',
    'K_SAL_PAYFAIL', 'K_OPS_PICK_MED',
    'K_SUP_FRT_MED', 'K_SUP_CSAT', 'K_SUP_TICKETS', 'K_SUP_BACKLOG', 'team-workload-reference-data',
    ...teamIds, ...workload.organizationVersions, ...Array.from(memberIds, (id) => JSON.stringify(id))]) {
    assert.ok(delivered.every((source) => !source.includes(marker)), `Development marker in the production build: ${marker}`)
  }
})
