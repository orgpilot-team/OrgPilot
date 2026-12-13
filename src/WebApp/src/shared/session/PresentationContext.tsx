import { createContext, useContext } from 'react'
import type { PropsWithChildren } from 'react'
import type { AccountSession, ManagedScopeType, PageAccessState } from './account-session'

export type PresentationCapability = 'home' | 'assistant' | 'dashboard' | 'workflow-control' | 'management' | 'setup' | 'accounts'

export type PresentationContextValue = Readonly<{
  managedScopeType: ManagedScopeType | null
  pageAccess: PageAccessState
  capabilities: readonly PresentationCapability[]
  dashboardAccessKey: string | null
  dashboardScopeId: string | null
  accountSession?: Pick<AccountSession, 'managerId' | 'dashboard'>
}>

const PresentationContext = createContext<PresentationContextValue>({
  managedScopeType: null, pageAccess: 'forbidden', capabilities: [], dashboardAccessKey: null, dashboardScopeId: null,
})

export function PresentationProvider({ value, children }: PropsWithChildren<{ value: PresentationContextValue }>) {
  return <PresentationContext.Provider value={value}>{children}</PresentationContext.Provider>
}

export function usePresentationContext(): PresentationContextValue {
  return useContext(PresentationContext)
}
