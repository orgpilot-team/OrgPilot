import { createContext, useContext } from 'react'

export type AssistantPanelMode = 'closed' | 'docked' | 'floating' | 'modal'

export type AssistantPanelContextValue = Readonly<{
  openAssistant: (params?: URLSearchParams) => void
}>

const AssistantPanelContext = createContext<AssistantPanelContextValue | null>(null)

export const AssistantPanelProvider = AssistantPanelContext.Provider

export function useAssistantPanel() {
  const context = useContext(AssistantPanelContext)
  if (!context) throw new Error('Assistant panel context is not available')
  return context
}
