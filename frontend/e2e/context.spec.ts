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
