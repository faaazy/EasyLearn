import { readdirSync } from 'node:fs'
import { expect, test } from '@playwright/test'

test('the install manifest and Apple touch icon link to correctly sized images', async ({
  page,
  request,
}) => {
  await page.goto('/')
  await expect(page.locator('link[rel=manifest]')).toHaveAttribute('href', '/manifest.webmanifest')
  const apple = '/icons/apple-touch-icon.png'
  await expect(page.locator('link[rel=apple-touch-icon]')).toHaveAttribute('href', apple)
  const response = await request.get('/manifest.webmanifest')
  await expect(response).toBeOK()
  const icons = [
    { src: '/icons/icon-192.png', sizes: '192x192', type: 'image/png' },
    { src: '/icons/icon-512.png', sizes: '512x512', type: 'image/png' },
    { src: '/icons/icon-maskable-512.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' },
  ]
  expect(await response.json()).toMatchObject({
    id: '/',
    name: 'EasyLearn',
    short_name: 'EasyLearn',
    start_url: '/',
    scope: '/',
    display: 'standalone',
    icons: expect.arrayContaining(icons.map((icon) => expect.objectContaining(icon))),
  })
  for (const { src, sizes } of [...icons, { src: apple, sizes: '180x180' }]) {
    const dimensions = await page.evaluate(async (url) => {
      const image = new Image()
      image.src = url
      await image.decode()
      return image.naturalWidth + 'x' + image.naturalHeight
    }, src)
    expect(dimensions, src).toBe(sizes)
  }
})

test('only the public shell survives an offline reload', async ({ page, context }) => {
  await page.goto('/')
  await page.evaluate(async () => {
    await navigator.serviceWorker.ready
  })
  await page.reload()
  expect(await page.evaluate(() => navigator.serviceWorker.controller?.scriptURL)).toBe(
    new URL('/sw.js', page.url()).href,
  )
  await expect(page.locator('.hero h2')).toBeVisible()

  const probe = () => page.evaluate(() => {
    const status = (path: string) => fetch(path, { cache: 'no-store' }).then(
      (response) => response.status,
      () => null,
    )
    return Promise.all([status('/api/courses'), status('/health/live')])
  })
  expect(await probe()).toEqual([200, 200])
  await context.setOffline(true)
  const response = await page.reload()
  expect(response?.fromServiceWorker()).toBe(true)
  await expect(page.getByRole('navigation').getByRole('link', { name: 'Сегодня' })).toBeVisible()
  expect(await probe()).toEqual([null, null])
  await expect(page.locator('.hero h2')).toHaveCount(0)

  const cached = await page.evaluate(async () => {
    const urls: string[] = []
    for (const name of await caches.keys()) {
      const cache = await caches.open(name)
      for (const entry of await cache.keys()) urls.push(entry.url)
    }
    return urls
  })
  const files = readdirSync('dist', { recursive: true, encoding: 'utf8' })
  const shell = new Set(['/', ...files.map((file) => '/' + file.replaceAll('\\', '/'))])
  expect(cached).toContain(page.url())
  for (const url of cached) {
    const { origin, pathname, search } = new URL(url)
    expect(origin).toBe(new URL(page.url()).origin)
    expect(pathname).not.toMatch(/^\/(api|health)(\/|$)/)
    expect(shell.has(pathname + search), url).toBe(true)
  }
})
