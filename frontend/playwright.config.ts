import { randomUUID } from 'node:crypto'
import { defineConfig } from '@playwright/test'

const api = 'http://127.0.0.1:5181'
const baseURL = 'http://127.0.0.1:5174'
const authURL = 'http://127.0.0.1:5175'
export default defineConfig({
  projects: [
    { name: 'demo', testIgnore: '**/auth.spec.ts' },
    { name: 'auth', testMatch: '**/auth.spec.ts', use: { baseURL: authURL } },
  ],
  testDir: './e2e',
  reporter: process.env.GITHUB_ACTIONS ? [['dot'], ['github']] : undefined,
  use: {
    baseURL,
    launchOptions: { executablePath: process.env.CHROMIUM_PATH },
  },
  webServer: [
    {
      command: 'npx vite build --outDir node_modules/.auth-build && npx vite preview --outDir node_modules/.auth-build --host 127.0.0.1 --port 5175 --strictPort --bypass-lock',
      url: authURL,
      env: {
        VITE_SUPABASE_URL: 'https://sample.supabase.co',
        VITE_SUPABASE_PUBLISHABLE_KEY: 'sb_publishable_test',
      },
      gracefulShutdown: { signal: 'SIGTERM', timeout: 3000 },
    },
    {
      command: 'dotnet run --no-launch-profile --project ../backend/EasyLearn.Api',
      env: {
        ASPNETCORE_ENVIRONMENT: 'Development',
        ASPNETCORE_URLS: api,
        DevelopmentOwnerId: randomUUID(),
        ConnectionStrings__Default:
          'Host=127.0.0.1;Port=5433;Database=easylearn_e2e;Username=learner;Password=local-only;Maximum Pool Size=10',
      },
      url: api + '/health/ready',
    },
    {
      command:
        'npm run build && npx vite preview --host 127.0.0.1 --port 5174 --strictPort --bypass-lock',
      env: { API_TARGET: api },
      url: baseURL,
      gracefulShutdown: { signal: 'SIGTERM', timeout: 3000 },
    },
  ],
})
