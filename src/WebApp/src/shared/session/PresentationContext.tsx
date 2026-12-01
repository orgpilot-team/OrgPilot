import { createContext, useContext } from 'react'
import type { PropsWithChildren } from 'react'

export type PresentationCapability = 'home' | 'assistant' | 'dashboard' | 'workflow-control'

type PresentationRole = 'senior-manager' | 'unit-manager' | 'team-supervisor'

export type PresentationContextValue = Readonly<{
  role: PresentationRole | null
  capabilities: readonly PresentationCapability[]
}>

const PresentationContext = createContext<PresentationContextValue>({ role: null, capabilities: [] })

export function PresentationProvider({ value, children }: PropsWithChildren<{ value: PresentationContextValue }>) {
  return <PresentationContext.Provider value={value}>{children}</PresentationContext.Provider>
}

export function usePresentationContext(): PresentationContextValue {
  return useContext(PresentationContext)
}
