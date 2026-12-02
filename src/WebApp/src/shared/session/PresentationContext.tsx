import { createContext, useContext } from 'react'
import type { PropsWithChildren } from 'react'
import type { ManagedScopeType, PageAccessState } from './account-session'

export type PresentationCapability = 'home' | 'assistant' | 'dashboard' | 'workflow-control'

export type PresentationContextValue = Readonly<{
  managedScopeType: ManagedScopeType | null
  pageAccess: PageAccessState
  capabilities: readonly PresentationCapability[]
}>

const PresentationContext = createContext<PresentationContextValue>({
  managedScopeType: null, pageAccess: 'forbidden', capabilities: [],
})

export function PresentationProvider({ value, children }: PropsWithChildren<{ value: PresentationContextValue }>) {
  return <PresentationContext.Provider value={value}>{children}</PresentationContext.Provider>
}

export function usePresentationContext(): PresentationContextValue {
  return useContext(PresentationContext)
}
