// Acceptance-only: SQLite's binary AVG can fall just below an exact decimal
// half-step. Preserve both engine results and prove the midpoint from integer
// cohort counts. Never apply this to supplementary values or incomplete evidence.
export function isOfficialRatioMidpoint(actual, reference, resultId) {
  const measured = actual.results[resultId]
  const expected = reference.results[resultId]
  if (!measured || !expected || measured.metricId !== expected.metricId ||
    measured.populationId !== expected.populationId ||
    measured.evaluation.severity !== expected.evaluation.severity) return false
  const definition = reference.definitions[expected.metricId]
  const actualDefinition = actual.definitions[measured.metricId]
  const precision = definition?.precision
  if (definition?.kind !== 'official' || definition.unit !== 'percent' ||
    actualDefinition?.kind !== 'official' || actualDefinition.unit !== 'percent' ||
    actualDefinition.precision !== precision || !Number.isInteger(precision) ||
    precision < 0 || precision > 12) return false
  const a = measured.reading
  const b = expected.reading
  if (a.kind !== 'scalar' || b.kind !== 'scalar' ||
    a.observation.availability !== 'available' || b.observation.availability !== 'available' ||
    !a.numeratorGroupId || !a.denominatorGroupId ||
    a.numeratorGroupId !== b.numeratorGroupId || a.denominatorGroupId !== b.denominatorGroupId) return false
  const ap = actual.populations[measured.populationId]
  const bp = reference.populations[expected.populationId]
  if (!ap || !bp || ap.scopeId !== bp.scopeId || ap.grain !== bp.grain ||
    ap.coverage.status !== 'complete' || bp.coverage.status !== 'complete' ||
    Object.keys(bp.period).length !== Object.keys(ap.period).length ||
    Object.keys(bp.period).some(key => bp.period[key] !== ap.period[key])) return false
  const ag = ap.groups
  const bg = bp.groups
  // Independently verify the complete cohort, not just the two ratio groups.
  if (Object.keys(ag).length !== Object.keys(bg).length ||
    Object.entries(bg).some(([key, group]) => !ag[key] ||
      ag[key].availability !== group.availability || ag[key].value !== group.value)) return false
  const n = bg[b.numeratorGroupId]
  const d = bg[b.denominatorGroupId]
  if (!n || !d || n.availability !== 'available' || d.availability !== 'available' ||
    !Number.isSafeInteger(n.value) || !Number.isSafeInteger(d.value) ||
    n.value < 0 || d.value <= 0 || n.value > d.value) return false

  const factor = 10n ** BigInt(precision)
  const scaled = 100n * BigInt(n.value) * factor
  const denominator = BigInt(d.value)
  const lower = scaled / denominator
  if (2n * (scaled % denominator) !== denominator) return false
  const upper = lower + 1n
  // The documented +/-1% relative evaluation tolerance also remains mandatory.
  if (lower === 0n || 100n * (upper - lower) > lower) return false
  return a.observation.value === Number(upper) / Number(factor) &&
    b.observation.value === Number(lower) / Number(factor)
}
