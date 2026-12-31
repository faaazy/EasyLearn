// @vitest-environment node
import { afterEach, expect, test, vi } from 'vitest'
import { request, requestCoursesForSession } from './api'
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
