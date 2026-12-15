import assert from 'node:assert/strict'
import { test } from 'node:test'
import { axisRange, lineAxisRanges } from '../../src/shared/visualization/charts/chart-value-axis.ts'

test('delivery trend has a focused 97–98 axis and an unchanged full percentage scale', () => {
  const values = [97.6, 97.3]
  const before = [...values]
  assert.deepEqual(lineAxisRanges(values, '%'), {
    full: { min: 0, max: 100, interval: 25 },
    focused: { min: 97, max: 98, interval: .25 },
  })
  assert.deepEqual(values, before)
})

test('focused scale retains targets, comparison values and gaps', () => {
  const values = [97.3, 97.6, null, 95, 99.5]
  const { full, focused } = lineAxisRanges(values, '%')
  assert.ok(focused.min <= 95 && focused.max >= 99.5)
  assert.ok(focused.min >= full.min && focused.max <= full.max)
  assert.ok(focused.interval > 0)
})

test('flat, missing and zero data retain a non-degenerate full scale', () => {
  for (const values of [[], [null, null], [97.5], [97.5, 97.5], [0, 0]]) {
    const { full, focused } = lineAxisRanges(values, '%')
    assert.deepEqual(focused, full)
    assert.ok(full.max > full.min)
  }
})

test('signed and over-100 values remain visible and columns retain zero baseline', () => {
  for (const values of [[-6, -5], [-2, 3], [110, 120], [0, 0.000001], [99.9, 100], [0, 0.1]]) {
    const { full, focused } = lineAxisRanges(values, '%')
    assert.ok(full.min <= Math.min(0, ...values) && full.max >= Math.max(0, ...values))
    assert.ok(focused.min <= Math.min(...values) && focused.max >= Math.max(...values))
    assert.ok(focused.interval > 0 && focused.max > focused.min)
  }
  assert.deepEqual(axisRange([97.6, 97.3]), { min: 0, max: 100, interval: 25 })
})
