import { createContext, useContext, useEffect, useState } from 'react'
import type { PropsWithChildren } from 'react'
import type { AccountSession, ManagedScopeType, PageAccessState } from './account-session'
import { PresentationReadScope } from './presentation-read-cache'

export type PresentationCapability = 'home' | 'assistant' | 'dashboard' | 'workflow-control' | 'management' | 'setup' | 'accounts'

export type PresentationContextValue = Readonly<{
  managedScopeType: ManagedScopeType | null
  pageAccess: PageAccessState
  capabilities: readonly PresentationCapability[]
  dashboardAccessKey: string | null
  dashboardScopeId: string | null
  readSuspended: boolean
  accountSession?: Pick<AccountSession, 'managerId' | 'dashboard'>
}>

const PresentationContext = createContext<PresentationContextValue>({
  managedScopeType: null, pageAccess: 'forbidden', capabilities: [], dashboardAccessKey: null, dashboardScopeId: null,
  readSuspended: true,
})
const PresentationReadContext = createContext<PresentationReadScope | null>(null)

export function PresentationProvider({ value, children }: PropsWithChildren<{ value: PresentationContextValue }>) {
  const [readScope] = useState(() => new PresentationReadScope())

  useEffect(() => {
    const clear = () => readScope.clear()
    const discard = () => readScope.discardCachedReads()
    window.addEventListener('blur', discard)
    window.addEventListener('pagehide', clear)
    return () => {
      window.removeEventListener('blur', discard)
      window.removeEventListener('pagehide', clear)
      clear()
    }
  }, [readScope])

  return (
    <PresentationContext.Provider value={value}>
      <PresentationReadContext.Provider value={readScope}>{children}</PresentationReadContext.Provider>
    </PresentationContext.Provider>
  )
}

export function usePresentationContext(): PresentationContextValue {
  return useContext(PresentationContext)
}

export function usePresentationReadScope() {
  return useContext(PresentationReadContext)
}
