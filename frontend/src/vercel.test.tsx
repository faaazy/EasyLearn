import { expect, test } from 'vitest'
import config from '../vercel.json'

const backend = 'https://easylearn-api-rjom.onrender.com'
const sources = ['/api/:path*', '/health/:path*']

test('Vercel builds the protected SPA and proxies same-origin requests without redirects', () => {
  expect(config.buildCommand).toBe('npm run build:vercel')
  expect(config).not.toHaveProperty('redirects')
  expect(config.rewrites).toEqual([
    ...sources.map(source => ({ source, destination: backend + source })),
    { source: '/', destination: '/index.html' },
  ])
})

test.each(sources)('Vercel disables caching for %s', source => {
  const rule = config.headers.find(entry => entry.source === source)
  expect(rule?.headers).toContainEqual({ key: 'Cache-Control', value: 'no-store' })
})
