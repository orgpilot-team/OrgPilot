import { defineConfig, loadEnv } from 'vite'
import react from '@vitejs/plugin-react'

const backendOrigin = 'http://localhost:5080'

export default defineConfig(async ({ command, mode, isPreview }) => {
  const mockEnabled = command === 'serve' && !isPreview && mode === 'development' &&
    loadEnv(mode, process.cwd(), 'VITE_DIDRAH_MOCK_ANALYTICS').VITE_DIDRAH_MOCK_ANALYTICS === 'true'
  const mock = mockEnabled && (await import('./src/features/dashboard/fixtures/mock-dashboard-analytics.ts'))
    .mockDashboardAnalytics(backendOrigin)
  const workflowMock = mockEnabled && (await import('./src/features/workflow-control/fixtures/mock-workflow-control.ts'))
    .mockWorkflowControl(backendOrigin, undefined, {
      recordManagerIds: loadEnv(mode, process.cwd(), 'DIDRAH_DEV_WORKFLOW_RECORD_MANAGERS')
        .DIDRAH_DEV_WORKFLOW_RECORD_MANAGERS?.split(',').map((id) => id.trim()).filter(Boolean),
    })

  return {
    plugins: [react(), mock, workflowMock],
    server: {
      port: 4173,
      strictPort: true,
      fs: {
        // Keep Vite's default exclusions and keep the analytical fixtures server-only.
        deny: ['.env', '.env.*', '*.{crt,pem,key,p12,pfx,cer,der}', '.npmrc', '.yarnrc.yml', '**/.git/**',
          '**/features/dashboard/fixtures/**', '**/features/workflow-control/fixtures/**'],
      },
      // Match the registered Backend callbacks when the OIDC handler builds their URLs.
      proxy: {
        '/api/account': { target: backendOrigin, changeOrigin: true },
      },
    },
  }
})
