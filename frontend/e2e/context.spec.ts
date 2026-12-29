import { expect, test } from '@playwright/test'

test('lesson context shows only the active conversation and no private note', async ({ page }) => {
  const title = 'Local context'
  const response = await page.request.post('/api/courses', {
    data: { title, studyLanguage: 'en', explanationLanguage: 'ru' },
  })
  const { id } = await response.json()
  const profile = '/api/courses/' + id + '/profile'
  expect((await page.request.patch(profile, {
    data: { method: 'One short question', note: 'Private note' },
  })).ok()).toBe(true)
  await page.goto('/#/courses/' + id + '/lesson')
  await page.getByLabel('Напишите сообщение…').fill('Example from lesson')
  await page.getByRole('button', { name: 'Отправить' }).click()
  await expect(page.locator('.demo')).toHaveCount(1)
  await page.setViewportSize({ width: 360, height: 800 })
  const open = page.getByRole('button', { name: 'Контекст урока' })
  const dialog = page.getByRole('dialog', { name: 'Контекст урока' })
  await open.click()
  await expect(dialog).toContainText('One short question')
  await expect(dialog).toContainText('Example from lesson')
  await expect(dialog).not.toContainText('Private note')
  await expect(dialog).toContainText('0 USD')
  await expect(dialog).toContainText('Внешняя передача запрещена')
  expect(await dialog.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
  await page.keyboard.press('Escape')
  await page.locator('.threads').getByText('Грамматика').click()
  await expect(page.locator('.chat h2')).toHaveText('Грамматика')
  await open.click()
  await expect(dialog).toContainText('One short question')
  await expect(dialog).not.toContainText('Example from lesson')
  await dialog.getByRole('button', { name: 'Закрыть' }).click()
  await expect(dialog).toBeHidden()
})

test('usage shows demo attempts for this conversation only on mobile', async ({ page }) => {
  const response = await page.request.post('/api/courses', {
    data: { title: 'Usage', studyLanguage: 'en', explanationLanguage: 'ru' },
  })
  const { id } = await response.json()
  await page.setViewportSize({ width: 360, height: 800 })
  await page.goto('/#/courses/' + id + '/lesson')
  await page.getByLabel('Напишите сообщение…').fill('Synthetic lesson text')
  await page.getByRole('button', { name: 'Отправить' }).click()
  await expect(page.locator('.demo')).toHaveCount(1)
  const open = page.getByRole('button', { name: 'Контекст урока' })
  const usage = page.getByRole('tabpanel', { name: 'Расходы' })
  await open.click()
  await page.getByRole('tab', { name: 'Обзор' }).press('ArrowRight')
  const attempt = usage.getByRole('listitem')
  await expect(attempt).toHaveCount(1)
  await expect(attempt).toContainText('Демо · без ИИ')
  await expect(attempt).toContainText('Успешно')
  await expect(attempt).toContainText('0 USD')
  await expect(attempt.getByText('0', { exact: true })).toHaveCount(2)
  await expect(usage).not.toContainText('Synthetic lesson text')
  expect(await usage.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
  await page.keyboard.press('Escape')
  await page.locator('.threads').getByText('Грамматика').click()
  await expect(page.locator('.chat h2')).toHaveText('Грамматика')
  await open.click()
  await page.getByRole('tab', { name: 'Расходы' }).click()
  await expect(usage).toContainText('В этом диалоге пока нет попыток.')
})

test('usage retries and distinguishes missing metrics from zero and small costs', async ({ page }) => {
  const response = await page.request.post('/api/courses', {
    data: { title: 'Usage retry', studyLanguage: 'en', explanationLanguage: 'ru' },
  })
  const { id } = await response.json()
  await page.addInitScript(() => localStorage.setItem('language', 'en'))
  const row = {
    createdAt: '2026-03-10T12:00:00Z', operation: 'ContinueLesson', model: 'test-model',
    status: 'RetryLater', durationMs: 42, inputTokens: 0, outputTokens: null, costUsd: null,
  }
  await page.route('**/conversations/*/usage', route => route.fulfill({
    json: [row, { ...row, status: 'Completed', costUsd: 0.000000001 }],
  }))
  await page.route('**/conversations/*/usage', route => route.fulfill({ status: 503 }), { times: 1 })
  await page.goto('/#/courses/' + id + '/lesson')
  await page.getByRole('button', { name: 'Lesson context' }).click()
  await page.getByRole('tab', { name: 'Usage' }).click()
  const usage = page.getByRole('tabpanel', { name: 'Usage' })
  await usage.getByRole('button', { name: 'Retry' }).click()
  const attempts = usage.getByRole('listitem')
  await expect(attempts.first()).toContainText('Retry later')
  await expect(attempts.first().getByText('Unknown')).toHaveCount(2)
  await expect(attempts.first().getByText('0', { exact: true })).toBeVisible()
  await expect(attempts.last()).toContainText('0.000000001 USD')
})
