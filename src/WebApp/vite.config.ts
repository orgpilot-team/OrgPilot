import { defineConfig, loadEnv } from 'vite'
import react from '@vitejs/plugin-react'

const backendOrigin = 'http://localhost:5080'

export default defineConfig(async ({ command, mode, isPreview }) => {
  const mockEnabled = command === 'serve' && !isPreview && mode === 'development' &&
    loadEnv(mode, process.cwd(), 'VITE_DIDRAH_MOCK_ANALYTICS').VITE_DIDRAH_MOCK_ANALYTICS === 'true'
  const mock = mockEnabled && (await import('./src/features/dashboard/fixtures/mock-dashboard-analytics.ts'))
    .mockDashboardAnalytics(backendOrigin)

  return {
    plugins: [react(), mock],
    server: {
      port: 4173,
      strictPort: true,
      fs: {
        // Keep Vite's default exclusions and keep the analytical fixture directory server-only.
        deny: ['.env', '.env.*', '*.{crt,pem,key,p12,pfx,cer,der}', '.npmrc', '.yarnrc.yml', '**/.git/**',
          '**/features/dashboard/fixtures/**'],
      },
      // Match the registered Backend callbacks when the OIDC handler builds their URLs.
      proxy: {
        '/api/account': { target: backendOrigin, changeOrigin: true },
      },
    },
  }
})
