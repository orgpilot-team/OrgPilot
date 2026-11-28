import { createContext, useContext } from 'react'
import type { PropsWithChildren } from 'react'

export type PresentationCapability = 'home' | 'assistant' | 'dashboard' | 'workflow-control'

export type PresentationContextValue = Readonly<{
  capabilities: readonly PresentationCapability[]
}>

const PresentationContext = createContext<PresentationContextValue>({ capabilities: [] })

export function PresentationProvider({ value, children }: PropsWithChildren<{ value: PresentationContextValue }>) {
  return <PresentationContext.Provider value={value}>{children}</PresentationContext.Provider>
}

export function usePresentationContext(): PresentationContextValue {
  return useContext(PresentationContext)
}
