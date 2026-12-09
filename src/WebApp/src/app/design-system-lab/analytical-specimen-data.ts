// Selected aggregate readings from R4. Keep these Lab specimens separate from the server-only fixtures.
export const warehouseDay70 = {
  referenceDate: '2026-09-30',
  availableDate: '2026-10-01',
  snapshotId: 'arka-workflow-e295dd018518b120db55df3eed96382f061e287e56dcc8f760794300c3a5ed1a',
  pickingMedian: { value: 16.83, target: 4, warning: 5, critical: 8, severity: 'critical', deviation: 12.83 },
  supplementaryMedian: { value: 16.825972, target: 4, severity: 'warning', deviation: 12.825972 },
  timelyPicking: { rate: 35.7, target: 95, severity: 'critical', deviation: 59.3, timely: 185, total: 518, late: 333 },
  backlog: { value: 148, target: 100, warning: 150, critical: 300, severity: 'normal', deviation: 48, observedAt: '22:00' },
  flow: { opening: 320, incoming: 397, completed: 518, otherExits: 11, closing: 188, change: -132 },
  overdueAtClosing: 0,
  failureRate: {
    app: 4.27, appOrders: 234,
    web: 2.26, webOrders: 177,
    overall: { value: 3.41, severity: 'normal', deviation: 0.59 },
  },
  complaintMedian: { value: 34.44, severity: 'normal', deviation: 4.44 },
} as const

// These values come from the R4 display-states scenario.
export const analyticalDisplayScenario = {
  sla: { value: 78, target: 95, warning: 85, critical: 70, severity: 'warning', deviation: 17 },
  inspectionMedian: { availability: 'missing', severity: 'unknown' },
} as const
