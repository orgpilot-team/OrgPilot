import type { PresentationContextValue } from '../shared/session/PresentationContext'

const commonCapabilities = ['home', 'assistant', 'dashboard'] as const

const seniorManager: PresentationContextValue = { capabilities: [...commonCapabilities, 'workflow-control'] }
const alternateProfiles = {
  'unit-manager': { capabilities: commonCapabilities },
  'team-manager': { capabilities: commonCapabilities },
} satisfies Record<string, PresentationContextValue>

export function getMockPresentation(): PresentationContextValue {
  if (import.meta.env.DEV) {
    const profile: unknown = import.meta.env.VITE_DIDRAH_MOCK_PROFILE
    if (profile === 'unit-manager' || profile === 'team-manager') return alternateProfiles[profile]
  }

  return seniorManager
}
