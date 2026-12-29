import { randomUUID } from 'node:crypto'
import { defineConfig } from '@playwright/test'

const api = 'http://127.0.0.1:5181'
const baseURL = 'http://127.0.0.1:5174'
export default defineConfig({
  testDir: './e2e',
  reporter: process.env.GITHUB_ACTIONS ? [['dot'], ['github']] : undefined,
  use: {
    baseURL,
    launchOptions: { executablePath: process.env.CHROMIUM_PATH },
  },
  webServer: [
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
