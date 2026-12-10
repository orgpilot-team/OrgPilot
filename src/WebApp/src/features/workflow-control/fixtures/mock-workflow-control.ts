import { readFile, stat } from 'node:fs/promises'
import type { Connect, Logger, Plugin } from 'vite'
import { readAccountSession } from '../../../shared/session/account-session.ts'
import { workflowMockPath, workflowMockRecordsSuffix } from '../workflow-control-api.ts'
import type { WorkflowRead, WorkflowRecordResult, WorkflowSnapshot } from '../workflow-control-model.ts'
import { isObservationDate, isWorkflowRecordRequest, isWorkflowSnapshot } from '../workflow-control-validation.ts'
import { advertiseRecordSelections, createRecordReader, readSupportingFixture } from './mock-workflow-records.ts'

type MockRecordOptions = {
  recordManagerIds?: readonly string[]
  recordFixtureUrl?: URL
}

async function loadWorkflowFixture(url: URL, logger: Logger): Promise<{
  dataset: WorkflowSnapshot[]
  displayStates: WorkflowSnapshot
} | null> {
  const source = await readFile(url, 'utf8').catch(() => null)
  if (source === null) {
    logger.error('[Workflow mock] Cannot read workflow-reference-data.json. Check that the file exists and is readable.')
    return null
  }
  let reference: { snapshots?: unknown; scenarios?: Record<string, unknown> } | null
  try {
    reference = JSON.parse(source)
  } catch {
    logger.error('[Workflow mock] workflow-reference-data.json contains invalid JSON.')
    return null
  }
  const snapshots = reference?.snapshots
  const candidate = reference?.scenarios?.['display-states']
  const displayStates = isWorkflowSnapshot(candidate) ? candidate : null
  const synthetic = displayStates?.provenance
  if (!Array.isArray(snapshots) || snapshots.length === 0 ||
    !snapshots.every((snapshot) => isWorkflowSnapshot(snapshot) && snapshot.provenance.kind === 'dataset') ||
    !displayStates || synthetic?.kind !== 'synthetic' || synthetic.scenario !== 'display-states' ||
    !snapshots.some(({ snapshot }) => snapshot.id === synthetic.baseSnapshotId)) {
    logger.error('[Workflow mock] workflow-reference-data.json does not match the consumption contract.')
    return null
  }
  return { dataset: [...snapshots].reverse(), displayStates }
}

async function loadRecords(url: URL, dataset: readonly WorkflowSnapshot[], logger: Logger) {
  try {
    const records = readSupportingFixture(JSON.parse(await readFile(url, 'utf8')), dataset)
    if (records) return records
  } catch {
    // Keep diagnostics free of fixture data and preserve aggregate reads.
  }
  logger.error('[Workflow mock] Cannot load workflow-supporting-records.json for the aggregate snapshots.')
  return null
}

function cacheFixture<T, Context = undefined>(url: URL, load: (context: Context) => Promise<T>) {
  let cached: { version: string | null; context: Context; result: Promise<T> } | undefined
  return async (context: Context) => {
    const version = await stat(url, { bigint: true })
      .then(({ ino, mtimeNs, ctimeNs, size }) => `${ino}:${mtimeNs}:${ctimeNs}:${size}`, () => null)
    if (!cached || cached.version !== version || cached.context !== context) {
      cached = { version, context, result: load(context) }
    }
    return cached.result
  }
}

function parseRecordQuery(params: URLSearchParams) {
  const json = params.get('request')
  if ([...params.keys()].length !== 1 || !json || json.length > 4_096) return null
  try {
    const request: unknown = JSON.parse(json)
    return isWorkflowRecordRequest(request) ? request : null
  } catch {
    return null
  }
}

function recordStatus(result: WorkflowRecordResult): number {
  switch (result.kind) {
    case 'invalid': return 400
    case 'unauthenticated': return 401
    case 'unauthorized': return 403
    case 'missing': return 404
    case 'conflict': return 409
    default: return 200
  }
}

function readWorkflowMock(
  accountSessionUrl: URL,
  getFixture: () => ReturnType<typeof loadWorkflowFixture>,
  getRecords: (dataset: readonly WorkflowSnapshot[]) => ReturnType<typeof loadRecords>,
  recordManagerIds: ReadonlySet<string>,
): Connect.SimpleHandleFunction {
  const allowedParams = new Set(['date', 'snapshot', 'scenario'])
  const readRecords = createRecordReader()

  return async (incoming, response) => {
    const request = incoming as Connect.IncomingMessage & {
      url?: string
      method?: string
      headers: { cookie?: string }
    }
    response.setHeader('Cache-Control', 'no-store')
    response.setHeader('X-Content-Type-Options', 'nosniff')
    if (request.method !== 'GET') {
      response.writeHead(405, { Allow: 'GET' }).end()
      return
    }

    try {
      const url = new URL(request.url ?? '/', 'http://localhost')
      const recordRead = url.pathname === workflowMockRecordsSuffix
      if (url.pathname !== '/' && !recordRead) {
        response.writeHead(404).end()
        return
      }
      const sessionResponse = await fetch(accountSessionUrl, {
        headers: { Accept: 'application/json', Cookie: request.headers.cookie ?? '' },
        redirect: 'manual',
        signal: AbortSignal.timeout(5_000),
      })
      if (!sessionResponse.ok) {
        const status = sessionResponse.status
        response.writeHead(status === 401 || status === 403 ? status : 503).end()
        return
      }
      const session = readAccountSession(await sessionResponse.json())
      if (!session || session.pageAccess === 'unavailable') {
        response.writeHead(503).end()
        return
      }
      const projection = session.dashboard
      if (session.pageAccess !== 'authorized' || !session.managerId ||
        !session.capabilities.includes('workflow-control') ||
        projection?.role !== 'seniorManager' || projection.managedScopeType !== 'organization' ||
        projection.scopeId !== 'ORG') {
        response.writeHead(403).end()
        return
      }

      const canReadRecords = recordManagerIds.has(session.managerId)
      const { searchParams } = url
      if (recordRead) {
        if (!canReadRecords) {
          response.writeHead(403).end()
          return
        }
        const recordRequest = parseRecordQuery(searchParams)
        if (!recordRequest) {
          response.writeHead(400).end()
          return
        }
        const fixture = await getFixture()
        if (!fixture) {
          response.writeHead(503).end()
          return
        }
        const accessKey = JSON.stringify([session.managerId, projection.scopeId, projection.organizationVersion,
          projection.policyVersion])
        const result = readRecords(recordRequest, fixture.dataset, await getRecords(fixture.dataset),
          projection.scopeId, accessKey)
        response.writeHead(recordStatus(result), { 'Content-Type': 'application/json; charset=utf-8' })
          .end(JSON.stringify(result))
        return
      }

      const date = searchParams.get('date')
      const id = searchParams.get('snapshot')
      const scenario = searchParams.get('scenario')
      if ([...searchParams.keys()].some((key) => !allowedParams.has(key) || searchParams.getAll(key).length !== 1) ||
        (date !== null && !isObservationDate(date)) || id === '' ||
        (scenario !== null && scenario !== 'display-states')) {
        response.writeHead(400).end()
        return
      }

      const fixture = await getFixture()
      if (!fixture) {
        response.writeHead(503).end()
        return
      }
      const history = scenario === 'display-states' ? [fixture.displayStates] : fixture.dataset
      const selection = history.find(({ snapshot }) => (id === null || id === snapshot.id) &&
        (date === null || date === snapshot.observationDate))
      if (!selection) {
        response.writeHead(404).end()
        return
      }
      if (selection.organizationScopeId !== projection.scopeId) {
        response.writeHead(403).end()
        return
      }

      const availableSnapshots = history.filter(({ organizationScopeId }) => organizationScopeId === projection.scopeId)
        .map(({ snapshot }) => snapshot)
      const records = canReadRecords && selection.provenance.kind === 'dataset' ? await getRecords(fixture.dataset) : null
      const body: WorkflowRead = {
        selection: records ? advertiseRecordSelections(selection, records) : selection, availableSnapshots,
      }
      response.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' }).end(JSON.stringify(body))
    } catch {
      response.writeHead(503).end()
    }
  }
}

export function mockWorkflowControl(
  backendOrigin: string,
  fixtureUrl = new URL('./workflow-reference-data.json', import.meta.url),
  { recordManagerIds = [], recordFixtureUrl = new URL('./workflow-supporting-records.json', import.meta.url) }:
    MockRecordOptions = {},
): Plugin {
  const accountSessionUrl = new URL('/api/account/session', backendOrigin)
  return {
    name: 'didrah-workflow-control-mock',
    configureServer(server) {
      const { logger } = server.config
      const getFixture = cacheFixture(fixtureUrl, () => loadWorkflowFixture(fixtureUrl, logger))
      const getRecords = cacheFixture(recordFixtureUrl,
        (dataset: readonly WorkflowSnapshot[]) => loadRecords(recordFixtureUrl, dataset, logger))
      server.middlewares.use(workflowMockPath, readWorkflowMock(accountSessionUrl,
        () => getFixture(undefined), getRecords, new Set(recordManagerIds)))
    },
  }
}
