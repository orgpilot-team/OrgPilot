import { readFile } from 'node:fs/promises'
import type { Connect, Logger, Plugin } from 'vite'
import { readAccountSession } from '../../../shared/session/account-session.ts'
import { workflowMockPath } from '../workflow-control-api.ts'
import type { Ownership, WorkflowRead, WorkflowSnapshot } from '../workflow-control-model.ts'
import { isObservationDate, isWorkflowSnapshot } from '../workflow-control-validation.ts'

function ownerScopes(owner: Ownership): readonly string[] {
  return owner.kind === 'assigned' ? [owner.scopeId] : owner.candidateScopeIds
}

function requiredScopes(selection: WorkflowSnapshot) {
  return new Set([selection.organizationScopeId, ...selection.workflows.flatMap((workflow) => [
    ...workflow.scopeIds, ...ownerScopes(workflow.ownership),
    ...workflow.stages.flatMap((stage) => ownerScopes(stage.ownership)),
  ])])
}

async function loadWorkflowFixture(url: URL, logger: Logger) {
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
  const displayStates = reference?.scenarios?.['display-states']
  if (!Array.isArray(snapshots) || snapshots.length === 0 ||
    !snapshots.every(isWorkflowSnapshot) || !isWorkflowSnapshot(displayStates)) {
    logger.error('[Workflow mock] workflow-reference-data.json does not match the view model.')
    return null
  }
  return { dataset: [...snapshots].reverse(), displayStates }
}

function readWorkflowMock(accountSessionUrl: URL, getFixture: () => ReturnType<typeof loadWorkflowFixture>): Connect.SimpleHandleFunction {
  const allowedParams = new Set(['date', 'snapshot', 'scenario'])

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
      if (url.pathname !== '/') {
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

      const { searchParams } = url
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
      const visible = new Set(projection.visibleScopes.map(({ id }) => id))
      if ([...requiredScopes(selection)].some((scope) => !visible.has(scope))) {
        response.writeHead(403).end()
        return
      }

      const body: WorkflowRead = { selection, availableSnapshots: history.map(({ snapshot }) => snapshot) }
      response.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' }).end(JSON.stringify(body))
    } catch {
      response.writeHead(503).end()
    }
  }
}

export function mockWorkflowControl(
  backendOrigin: string,
  fixtureUrl = new URL('./workflow-reference-data.json', import.meta.url),
): Plugin {
  const accountSessionUrl = new URL('/api/account/session', backendOrigin)
  return {
    name: 'didrah-workflow-control-mock',
    configureServer(server) {
      let fixture: ReturnType<typeof loadWorkflowFixture> | undefined
      server.middlewares.use(workflowMockPath, readWorkflowMock(accountSessionUrl, () =>
        fixture ??= loadWorkflowFixture(fixtureUrl, server.config.logger)))
    },
  }
}
