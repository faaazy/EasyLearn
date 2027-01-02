import { randomUUID } from 'node:crypto'
import { expect, test, type Page, type Route } from '@playwright/test'

const issuer = 'https://sample.supabase.co/auth/v1'
const logout = issuer + '/logout?scope=local'
const password = 'synthetic-password'
const course = {
  id: randomUUID(),
  title: 'Private practice',
  studyLanguage: 'en',
  explanationLanguage: 'ru',
}

async function profile(page: Page, owner: boolean, localApi = false) {
  const context = page.context()
  const email = owner ? 'owner@example.test' : 'other@example.test'
  const id = randomUUID()
  const encode = (data: object) => Buffer.from(JSON.stringify(data)).toString('base64url')
  const exp = Math.floor(Date.now() / 1000) + 3600
  const token = [
    encode({ alg: 'RS256', typ: 'JWT' }),
    encode({ sub: id, iss: issuer, role: 'authenticated', aud: 'authenticated', exp }),
    Buffer.from('mock-signature').toString('base64url'),
  ].join('.')
  const refresh = randomUUID()
  await context.route('https://sample.supabase.co/**', async (route) => {
    const request = route.request()
    expect(request.method()).toBe('POST')
    if (request.url() === logout) {
      expect(request.headers().authorization).toBe('Bearer ' + token)
      return route.fulfill({ status: 204 })
    }
    expect(request.url()).toBe(issuer + '/token?grant_type=password')
    expect(request.postDataJSON()).toMatchObject({ email, password })
    await route.fulfill({
      json: {
        access_token: token,
        token_type: 'bearer',
        expires_in: 3600,
        refresh_token: refresh,
        user: { id, email },
      },
    })
  })

  let requests = 0
  await context.route('**/api/**', async (route) => {
    requests++
    const request = route.request()
    const url = new URL(request.url())
    expect(request.headers().authorization).toBe('Bearer ' + token)
    if (localApi) {
      // Only Supabase is simulated. The development API uses its isolated test owner.
      const headers = request.headers()
      delete headers.authorization
      url.port = '5181'
      return route.fulfill({ response: await route.fetch({ url: url.href, headers }) })
    }
    if (url.pathname === '/api/activity' && owner)
      return route.fulfill({ json: { version: 0, recent: null, marks: [], covers: [] } })
    expect(url.pathname).toBe('/api/courses')
    expect(request.method()).toBe('GET')
    if (!owner) return route.fulfill({ status: 401 })
    await route.fulfill({ json: [course] })
  })

  const card = page.getByRole('heading', { name: course.title })
  await page.goto('/#/courses')
  await expect(page.getByLabel('Электронная почта')).toBeVisible()
  await expect(card).toHaveCount(0)
  expect(requests).toBe(0)

  async function submit(english = false) {
    await page.getByLabel(english ? 'Email' : 'Электронная почта').fill(email)
    await page.getByLabel(english ? 'Password' : 'Пароль', { exact: true }).fill(password)
    await page.getByRole('button', { name: english ? 'Sign in' : 'Войти', exact: true }).click()
  }

  async function signIn(english = false) {
    const response = page.waitForResponse('**/api/courses')
    await submit(english)
    expect((await response).status()).toBe(owner ? 200 : 401)
  }

  return { signIn, submit, card, token, refresh, requests: () => requests }
}

async function holdCourses(page: Page) {
  let capture!: (route: Route) => void
  const pending = new Promise<Route>(resolve => { capture = resolve })
  await page.route('**/api/courses', capture, { times: 1 })
  return { pending }
}

test('remembered sign-in rechecks access after reopening and signs out all shared tabs', async ({
  page, context,
}) => {
  const owner = await profile(page, true)
  await expect(page.getByRole('checkbox', { name: 'Запомнить меня' })).toBeChecked()
  await owner.signIn()
  await expect(owner.card).toBeVisible()
  const stored = await page.evaluate(() => JSON.stringify([localStorage, sessionStorage]))
  expect(stored).not.toContain(password)
  await page.close()

  const reopened = await context.newPage()
  const { pending } = await holdCourses(reopened)
  await reopened.goto('/#/courses')
  const access = await pending
  expect(access.request().headers().authorization).toBe('Bearer ' + owner.token)
  await expect(reopened.getByText(course.title)).toHaveCount(0)
  await access.fulfill({ json: [course] })
  await expect(reopened.getByRole('heading', { name: course.title })).toBeVisible()
  await reopened.evaluate(() => sessionStorage.setItem('pending/a', 'private draft'))

  const tab = await context.newPage()
  await tab.goto('/#/courses')
  await expect(tab.getByRole('heading', { name: course.title })).toBeVisible()
  await tab.getByRole('button', { name: 'Выйти', exact: true }).click()
  for (const target of [tab, reopened]) {
    await expect(target.getByLabel('Электронная почта')).toBeVisible()
    await expect(target.getByText(course.title)).toHaveCount(0)
    expect(await target.evaluate(() => sessionStorage.getItem('pending/a'))).toBeNull()
  }
  await reopened.reload()
  await expect(reopened.getByLabel('Электронная почта')).toBeVisible()
})

test('a remembered session renews expired access before loading courses', async ({ page }) => {
  const owner = await profile(page, true)
  await owner.signIn()
  await expect(owner.card).toBeVisible()
  const rotated = randomUUID()
  const user = await page.evaluate((refresh) => {
    const key = Object.keys(localStorage).find(key => localStorage.getItem(key)?.includes(refresh))!
    const session = JSON.parse(localStorage.getItem(key)!)
    session.expires_at = 1
    session.access_token = 'expired'
    localStorage.setItem(key, JSON.stringify(session))
    return session.user
  }, owner.refresh)
  await page.route(issuer + '/token?grant_type=refresh_token', async route => {
    expect(route.request().postDataJSON().refresh_token).toBe(owner.refresh)
    await route.fulfill({ json: {
      access_token: owner.token, token_type: 'bearer', expires_in: 3600, refresh_token: rotated, user,
    } })
  })
  await page.reload()
  await expect(owner.card).toBeVisible()
  const storage = await page.evaluate(() => JSON.stringify(localStorage))
  expect(storage).toContain(rotated)
  expect(storage).not.toContain(owner.refresh)
})

test('tab-only sign-in survives reload, isolates new tabs and clears private data at sign-out', async ({
  page,
  browser,
  baseURL,
}) => {
  const owner = await profile(page, true)
  await page.getByRole('checkbox', { name: 'Запомнить меня' }).uncheck()
  await owner.signIn()
  await expect(owner.card).toBeVisible()
  await page.getByRole('button', { name: 'EN', exact: true }).click()
  await page.reload()
  await expect(owner.card).toBeVisible()
  const local = await page.evaluate(() => JSON.stringify(localStorage))
  expect(local).not.toContain(password)
  expect(local).not.toContain(owner.token)
  expect(local).not.toContain(owner.refresh)
  const temporary = await page.evaluate(() => JSON.stringify(sessionStorage))
  expect(temporary).toContain(owner.refresh)
  expect(temporary).not.toContain(password)

  const tab = await page.context().newPage()
  await tab.goto('/#/courses')
  await expect(tab.getByLabel('Email')).toBeVisible()
  await expect(tab.getByRole('checkbox', { name: 'Remember me' })).toBeVisible()
  await expect(tab.getByText(course.title)).toHaveCount(0)
  await tab.close()

  const second = await browser.newContext({ baseURL })
  try {
    const other = await second.newPage()
    const stranger = await profile(other, false)
    await stranger.signIn()
    await expect(other.getByRole('alert')).toContainText('нет доступа')
    await expect(other.getByLabel('Электронная почта')).toBeVisible()
    await expect(other.getByText(course.title)).toHaveCount(0)
    const before = stranger.requests()
    await other.reload()
    await expect(other.getByLabel('Электронная почта')).toBeVisible()
    expect(stranger.requests()).toBe(before)
  } finally {
    await second.close()
  }

  await expect(owner.card).toBeVisible()
  await page.evaluate((id) => {
    sessionStorage.setItem('recent', id + '/lesson')
    sessionStorage.setItem('pending/a', 'first draft')
    sessionStorage.setItem('pending/b', 'second draft')
  }, course.id)
  const signedOut = page.waitForResponse(logout)
  await page.getByRole('button', { name: 'Sign out', exact: true }).click()
  await signedOut
  await expect(page.getByLabel('Email')).toBeVisible()
  await expect(page.getByText(course.title)).toHaveCount(0)
  await expect(page).toHaveURL(/#\/$/)
  expect(await page.evaluate(() => localStorage.getItem('language'))).toBe('en')
  expect(await page.evaluate(() => sessionStorage.getItem('recent'))).toBeNull()
  const session = await page.evaluate(() => JSON.stringify(sessionStorage))
  expect(session).not.toContain('pending/')
  expect(session).not.toContain(owner.token)
  expect(session).not.toContain(owner.refresh)

  const before = owner.requests()
  await page.goto('/#/courses')
  await page.reload()
  await expect(page.getByLabel('Email')).toBeVisible()
  expect(owner.requests()).toBe(before)
  await owner.signIn(true)
  await expect(owner.card).toBeVisible()
})

test('slow startup keeps the pending message and lets the owner retry after a 503', async ({ page }) => {
  await page.clock.install()
  const owner = await profile(page, true)
  let courses = 0
  page.on('request', request => {
    if (request.url().endsWith('/api/courses')) courses++
  })
  await owner.signIn()
  await expect(owner.card).toBeVisible()
  expect(courses).toBe(1)
  await page.evaluate(() => sessionStorage.setItem('pending/a', 'saved draft'))
  const { pending } = await holdCourses(page)
  await page.reload()
  const route = await pending
  const status = page.getByRole('status')
  await expect(status).toHaveText('Подключение…')
  await page.clock.fastForward(3000)
  await expect(status).toContainText('запуск сервера может занять до минуты')
  await expect(owner.card).toHaveCount(0)
  await route.fulfill({ status: 503 })
  await expect(page.getByRole('alert')).toContainText('Не удалось подключиться')
  await expect(owner.card).toHaveCount(0)
  expect(courses).toBe(2)
  await page.getByRole('button', { name: 'Повторить' }).click()
  await expect(owner.card).toBeVisible()
  expect(courses).toBe(3)
  expect(await page.evaluate(() => sessionStorage.getItem('pending/a'))).toBe('saved draft')
})

test('the owner can sign out while the first course request is still pending', async ({ page }) => {
  await page.clock.install()
  await page.setViewportSize({ width: 360, height: 740 })
  const owner = await profile(page, true)
  const { pending } = await holdCourses(page)
  await page.getByRole('button', { name: 'EN', exact: true }).click()
  await owner.submit(true)
  const route = await pending
  expect(route.request().method()).toBe('GET')
  expect(route.request().headers().authorization).toBe('Bearer ' + owner.token)
  await expect(page.getByRole('status')).toHaveText('Connecting…')
  await page.clock.fastForward(3000)
  await expect(page.getByRole('status')).toContainText('the server may take up to a minute to start')
  await page.getByRole('button', { name: 'Sign out', exact: true }).click()
  await expect(page.getByLabel('Email')).toBeVisible()
  await route.fulfill({ json: [course] })
  await expect(owner.card).toHaveCount(0)
  expect(await page.evaluate(() => JSON.stringify([localStorage, sessionStorage]))).not.toContain(owner.refresh)
})

test('mobile sign-in rejects an invalid password without opening the API', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 740 })
  const owner = await profile(page, true)
  await page.route('https://sample.supabase.co/**', route => route.fulfill({
    status: 400, json: { error: 'invalid_grant', error_description: 'Invalid login credentials' },
  }))
  await page.getByLabel('Электронная почта').fill('owner@example.test')
  await page.getByLabel('Пароль', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Войти', exact: true }).click()
  await expect(page.getByRole('alert')).toContainText('Неверная почта или пароль')
  expect(owner.requests()).toBe(0)
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(360)
})

test('direct lesson link waits for owner access and closes on API rejection', async ({ page }) => {
  const owner = await profile(page, true)
  const lesson = randomUUID()
  const path = '/#/courses/' + course.id + '/lesson'
  await page.goto(path)
  await page.setViewportSize({ width: 360, height: 800 })
  await page.route('**/api/courses/*/profile', route =>
    route.fulfill({ json: { method: '', note: '', sources: [] } }))
  await page.route('**/api/courses/*/conversations', route =>
    route.fulfill({ json: [{ id: lesson, kind: 'lesson', lastTask: 'Synthetic task' }] }))
  await page.route('**/api/conversations/*/messages', route => {
    expect(route.request().headers().authorization).toBe('Bearer ' + owner.token)
    return route.fulfill({ json: { items: [], nextBefore: null } })
  })
  await owner.signIn()
  await expect(page.getByLabel('Напишите сообщение…')).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(360)
  await page.route('**/api/conversations/*/lesson-context', route => route.fulfill({ status: 401 }))
  await page.getByRole('button', { name: 'Контекст урока' }).click()
  await expect(page.getByLabel('Электронная почта')).toBeVisible()
  await expect(page.getByText(course.title)).toHaveCount(0)
  expect(await page.evaluate(() => JSON.stringify([localStorage, sessionStorage]))).not.toContain(owner.refresh)
})

test('calendar, cover and last conversation survive logout and sync between devices', async ({
  page, browser, baseURL,
}) => {
  const desktop = await profile(page, true, true)
  await desktop.signIn()
  const card = page.locator('.courseCard').filter({ hasText: 'English for travel' })
  const saved = page.waitForResponse(r => r.url().endsWith('/api/activity') && r.request().method() === 'PATCH')
  await card.getByText('Грамматика').click()
  expect((await saved).status()).toBe(200)
  await page.locator('a.brand').click()
  const phone = await browser.newContext({ baseURL, viewport: { width: 390, height: 844 } })
  try {
    const mobile = await phone.newPage()
    const second = await profile(mobile, true, true)
    await second.signIn()
    await mobile.locator('a.brand').click()
    const tick = (p: Page) => p.locator('.tick').nth(1)
    await expect(tick(mobile)).toHaveAttribute('aria-pressed', 'false')
    await tick(page).click()
    await expect(tick(page)).toHaveAttribute('aria-pressed', 'true')
    await page.locator('.coverButton').click()
    await expect(page.locator('.hero.lake')).toBeVisible()
    await mobile.locator('.coverButton').click()
    await expect(mobile.getByRole('alert')).toContainText('Данные изменились')
    await mobile.reload()
    await expect(tick(mobile)).toHaveAttribute('aria-pressed', 'true')
    await expect(mobile.locator('.hero.lake h2')).toHaveText('English for travel')
    await expect(mobile.locator('.hero a')).toHaveAttribute('href', /\/grammar$/)
    await page.getByRole('button', { name: 'Выйти' }).click()
    await desktop.signIn()
    await expect(tick(page)).toHaveAttribute('aria-pressed', 'true')
    await expect(page.locator('.hero.lake a')).toHaveAttribute('href', /\/grammar$/)
  } finally {
    await phone.close()
  }
})

test('failed remote sign-out still forgets the session across offline and online reloads', async ({
  page, context,
}) => {
  const owner = await profile(page, true)
  await page.evaluate(async () => { await navigator.serviceWorker.ready })
  await owner.signIn()
  await expect(owner.card).toBeVisible()
  await page.route(logout, route => route.abort('internetdisconnected'))
  const failed = page.waitForEvent('requestfailed', req => req.url() === logout)
  await page.getByRole('button', { name: 'Выйти', exact: true }).click()
  await failed
  await expect(page.getByLabel('Электронная почта')).toBeVisible()
  const stored = await page.evaluate(() => JSON.stringify([localStorage, sessionStorage]))
  expect(stored).not.toContain(owner.refresh)
  expect(stored).not.toContain(owner.token)
  await context.setOffline(true)
  await page.reload()
  await expect(page.getByText(/Нет подключения к сети/)).toBeVisible()
  await expect(owner.card).toHaveCount(0)
  await page.getByRole('button', { name: 'EN', exact: true }).click()
  await expect(page.getByText(/You’re offline/)).toBeVisible()
  await context.setOffline(false)
  await expect(page.getByText('Sign in to pick up where you left off.')).toBeVisible()
  await page.reload()
  await expect(page.getByLabel('Email')).toBeVisible()
  await expect(owner.card).toHaveCount(0)
})

test('a desktop lesson continues on a phone and sign-out protects its direct link', async ({
  page, browser, baseURL,
}) => {
  const desktop = await profile(page, true, true)
  await desktop.signIn()
  const marker = randomUUID().slice(0, 8)
  const first = 'A table for two, please. ' + marker
  const next = 'May I have the menu? ' + marker
  const send = async (target: Page, line: string) => {
    await target.getByLabel('Напишите сообщение…').fill(line)
    await target.getByRole('button', { name: 'Отправить' }).click()
    await expect(target.getByRole('log').getByText(line, { exact: true })).toHaveCount(1)
  }
  await page.locator('.courseCard').filter({ hasText: 'English for travel' })
    .getByRole('link', { name: 'Основной урок' }).click()
  await send(page, first)
  const link = page.url()
  const phone = await browser.newContext({ baseURL, viewport: { width: 390, height: 844 } })
  try {
    const mobile = await phone.newPage()
    const second = await profile(mobile, true, true)
    await second.signIn()
    await mobile.locator('a.brand').click()
    await mobile.getByText('Продолжить занятие').click()
    await expect(mobile).toHaveURL(link)
    await expect(mobile.getByRole('log').getByText(first, { exact: true })).toHaveCount(1)
    await send(mobile, next)
    await mobile.getByRole('button', { name: 'Выйти' }).click()
    await expect(mobile.getByLabel('Электронная почта')).toBeVisible()
    await mobile.goto(link)
    await mobile.reload()
    await expect(mobile.getByLabel('Электронная почта')).toBeVisible()
    await expect(mobile.getByRole('log')).toHaveCount(0)
    await page.reload()
    await expect(page.getByRole('log').getByText(next, { exact: true })).toHaveCount(1)
  } finally {
    await phone.close()
  }
})
