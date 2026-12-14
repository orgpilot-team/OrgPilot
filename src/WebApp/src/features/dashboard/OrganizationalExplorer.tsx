import { useReducedMotion } from 'motion/react'
import { useCallback, useEffect, useId, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { usePresentationContext } from '../../shared/session/PresentationContext'
import { ExpandedScopeSection } from './components/ExpandedScopeSection'
import { childTriggerId, OrganizationalChildNavigation, scopeSectionId } from './components/OrganizationalChildNavigation'
import type { TrendSelection } from './components/ScopedTrendAnalysis'
import { closeBranch, selectBranch, selectedChild } from './organization-branch'
import { currentScopedResult } from './analytics/scoped-dashboard-api'
import type { ScopedDashboardRead, ScopedDashboardReader, ScopedDashboardRequest } from './analytics/scoped-dashboard-api'
import type { AnalyticalSnapshot, ScopeEntry } from './analytics/dashboard-analytics-model'

type AccessLost = 'unauthenticated' | 'forbidden'
type ExplorerContext = {
  snapshot: AnalyticalSnapshot | undefined
  authorizationKey: string | null
  beforeArrival: boolean
  readScope: ScopedDashboardReader | undefined
  onAccessLost: (kind: AccessLost) => void
  onRefresh: () => void
}
type LayerProps = ExplorerContext & {
  prefix: string
  depth: number
  path: readonly string[]
  parentNames: readonly string[]
  siblings: readonly ScopeEntry[] | undefined
  onOpen: (depth: number, scopeId: string) => void
  onClose: (depth: number, scopeId: string, restoreFocus: boolean) => void
}

function layerPrefix(prefix: string, depth: number) {
  return `${prefix}-level-${depth}`
}

function ExpandedLayer({ depth, path, parentNames, siblings, snapshot, authorizationKey, beforeArrival, readScope,
  prefix, onOpen, onClose, onAccessLost, onRefresh }: LayerProps) {
  const { readSuspended } = usePresentationContext()
  const scopeId = path[depth]
  const scope = selectedChild(path, depth, siblings)
  const heading = useRef<HTMLHeadingElement>(null)
  const focusedOnOpen = useRef(false)
  const reducedMotion = useReducedMotion()
  const [selection, setSelection] = useState<TrendSelection>({ range: 30 })
  const [retry, setRetry] = useState(0)
  const [read, setRead] = useState<ScopedDashboardRead>()
  const allowed = scope !== undefined
  const request = useMemo((): ScopedDashboardRequest | undefined => !readSuspended && allowed && snapshot && authorizationKey
    ? { scopeId, snapshot, authorizationKey, beforeArrival } : undefined,
  [readSuspended, allowed, scopeId, snapshot, authorizationKey, beforeArrival])
  const result = currentScopedResult(request, retry, read)

  useLayoutEffect(() => {
    if (!request || !readScope) return
    const pending = new AbortController()
    void readScope(pending.signal, request).then((nextResult) => {
      if (!pending.signal.aborted) setRead({ request, attempt: retry, result: nextResult })
    }, () => {
      if (!pending.signal.aborted) setRead({ request, attempt: retry, result: { kind: 'error' } })
    })
    return () => pending.abort()
  }, [request, retry, readScope])

  useEffect(() => {
    if (result?.kind === 'unauthenticated' || result?.kind === 'forbidden') onAccessLost(result.kind)
    else if ((siblings && !allowed) || result?.kind === 'inactive') onClose(depth, scopeId, false)
  }, [result, siblings, allowed, depth, scopeId, onAccessLost, onClose])

  useLayoutEffect(() => {
    if (!allowed || !heading.current || focusedOnOpen.current) return
    focusedOnOpen.current = true
    heading.current.focus({ preventScroll: true })
    heading.current.scrollIntoView({ block: 'start', behavior: reducedMotion ? 'instant' : 'smooth' })
  }, [allowed, reducedMotion])

  const children = result?.kind === 'available' ? result.data.children : undefined
  const scopePath = scope ? [...parentNames, scope.name] : parentNames
  const childDepth = depth + 1
  const panelId = scopeSectionId(layerPrefix(prefix, depth), scopeId)
  const childPrefix = layerPrefix(prefix, childDepth)
  const selected = selectedChild(path, childDepth, children)?.id

  return (
    <>
      {scope && snapshot && <ExpandedScopeSection id={panelId} scope={scope} path={scopePath} snapshot={snapshot} onAccessLost={onAccessLost}
        date={snapshot.referenceDate} headingRef={heading} result={result} selection={selection} onSelectionChange={setSelection}
        onClose={() => onClose(depth, scopeId, true)} onRetry={() => {
          if (result?.kind === 'conflict') onRefresh()
          else setRetry((attempt) => attempt + 1)
        }}
        navigation={children && (scope.acceptsChildren !== false || children.length > 0) &&
          <OrganizationalChildNavigation prefix={childPrefix} children={children} selected={selected} title="زیرمجموعه‌ها"
            onSelect={(id) => id === selected ? onClose(childDepth, id, true) : onOpen(childDepth, id)} />} />}
      {path[childDepth] !== undefined && (
        <ExpandedLayer key={path[childDepth]} prefix={prefix} depth={childDepth} path={path} parentNames={scopePath}
          siblings={children} snapshot={snapshot} authorizationKey={authorizationKey} beforeArrival={beforeArrival} readScope={readScope}
          onOpen={onOpen} onClose={onClose} onAccessLost={onAccessLost} onRefresh={onRefresh} />
      )}
    </>
  )
}

export function OrganizationalExplorer({ scopes, rootName, title, loading, onAccessLost, ...context }: ExplorerContext & {
  scopes: readonly ScopeEntry[] | undefined
  rootName: string
  title: string
  loading?: boolean
}) {
  const prefix = useId()
  const [path, setPath] = useState<readonly string[]>([])
  const onOpen = useCallback((depth: number, scopeId: string) => {
    setPath((current) => selectBranch(current, depth, scopeId))
  }, [])
  const onClose = useCallback((depth: number, scopeId: string, restoreFocus: boolean) => {
    setPath((current) => closeBranch(current, depth, scopeId))
    if (restoreFocus) document.getElementById(childTriggerId(layerPrefix(prefix, depth), scopeId))?.focus()
  }, [prefix])
  const clearAccess = useCallback((kind: AccessLost) => {
    setPath([])
    onAccessLost(kind)
  }, [onAccessLost])
  const selected = selectedChild(path, 0, scopes)?.id

  return (
    <>
      <OrganizationalChildNavigation prefix={layerPrefix(prefix, 0)} children={scopes} selected={selected}
        title={title} level={2} loading={loading} onSelect={(id) => id === selected ? onClose(0, id, true) : onOpen(0, id)} />
      {path[0] !== undefined && <ExpandedLayer key={path[0]} prefix={prefix} depth={0} path={path} parentNames={[rootName]}
        siblings={scopes} onOpen={onOpen} onClose={onClose} onAccessLost={clearAccess} {...context} />}
    </>
  )
}
