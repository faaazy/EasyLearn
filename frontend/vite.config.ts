import { shellWorker } from './shellWorker.ts'
import { defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'
import tailwind from '@tailwindcss/vite'

const target = process.env.API_TARGET || 'http://127.0.0.1:5180'

export default defineConfig({
  plugins: [react(), tailwind(), shellWorker()],
  // Resolve the ZIP codec up front so the first worker does not reload the dev page.
  optimizeDeps: { include: ['@zip.js/zip.js/lib/zip-core-native.js'] },
  server: {
    host: '127.0.0.1',
    strictPort: true,
    proxy: { '/api': target, '/health': target },
  },
  test: { environment: 'jsdom', include: ['src/**/*.test.tsx'] },
})
