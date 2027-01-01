// @vitest-environment node
import { spawnSync } from 'node:child_process'
import { expect, test } from 'vitest'

const project = 'https://sample.supabase.co'
const key = 'sb_publishable_test'

test.each([
  ['', '', 1],
  [project, '', 1],
  ['', key, 1],
  [project, 'sb_secret_test', 1],
  [project + '/auth/v1', key, 1],
  [project, key, 0],
] as const)('Vercel build guard, case %#', (url, publishable, expected) => {
  const result = spawnSync(process.execPath, ['check-vercel.mjs'], {
    env: { VITE_SUPABASE_URL: url, VITE_SUPABASE_PUBLISHABLE_KEY: publishable },
  })
  expect(result.status).toBe(expected)
})
