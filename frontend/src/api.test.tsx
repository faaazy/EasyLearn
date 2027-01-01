// @vitest-environment node
import { afterEach, expect, test, vi } from 'vitest'
import { checkBackup, downloadBackup, request, requestCoursesForSession } from './api'
import { endSession, startSession } from './session'

afterEach(() => {
  endSession()
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
})

test('only the initial course read waits for a sleeping server, without replaying writes', async () => {
  vi.stubGlobal('document', { documentElement: { lang: 'ru' } })
  const fetch = vi.fn(async () => new Response(null, { status: 503 }))
  vi.stubGlobal('fetch', fetch)
  const timeout = vi.spyOn(AbortSignal, 'timeout')
  startSession('synthetic', vi.fn())
  await expect(requestCoursesForSession()).rejects.toThrow('unavailable')
  await expect(request('courses')).rejects.toThrow('unavailable')
  await expect(request('courses', 'POST', {})).rejects.toThrow('unavailable')
  expect(timeout.mock.calls).toEqual([[70_000], [15_000], [15_000]])
  expect(fetch).toHaveBeenCalledTimes(3)
  expect(fetch).toHaveBeenNthCalledWith(1, '/api/courses', expect.objectContaining({
    method: 'GET', cache: 'no-store', headers: expect.objectContaining({ Authorization: 'Bearer synthetic' }),
  }))
})

test('backup transfer keeps the exact bytes private and rejects an expired session', async () => {
  vi.stubGlobal('document', { documentElement: { lang: 'ru' } })
  const blob = new Blob(['{"version":1,"n":9007199254740993}'])
  const fetch = vi.fn().mockResolvedValueOnce(new Response(blob))
    .mockResolvedValueOnce(new Response(null, { status: 413 }))
    .mockResolvedValueOnce(new Response(null, { status: 401 }))
  vi.stubGlobal('fetch', fetch)
  const denied = vi.fn()
  startSession('synthetic', denied)
  const { signal } = new AbortController()
  const file = await downloadBackup('one', signal)
  expect(await file.text()).toBe(await blob.text())
  await expect(checkBackup(file, signal)).rejects.toThrow('backupLarge')
  expect(fetch).toHaveBeenNthCalledWith(2, '/api/courses/backup/check', expect.objectContaining({
    method: 'POST', cache: 'no-store', redirect: 'error', body: file,
    headers: expect.objectContaining({ Authorization: 'Bearer synthetic', 'Content-Type': 'application/json' }),
  }))
  await expect(downloadBackup('one', signal)).rejects.toThrow()
  expect(denied).toHaveBeenCalledOnce()
})
