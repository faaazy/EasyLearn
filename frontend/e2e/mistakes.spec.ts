import { test, expect } from '@playwright/test'

test('a correction can be found, edited and archived from another branch on a phone', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  const created = await page.request.post('/api/courses', {
    data: { title: 'Travelling', studyLanguage: 'en', explanationLanguage: 'ru' },
  })
  const { id } = await created.json()
  await page.goto('/#/courses/' + id + '/lesson')
  const open = page.getByRole('button', { name: 'Ошибки', exact: true })
  await open.click()
  const dialog = page.getByRole('dialog')
  await dialog.getByText('Добавить ошибку').click()
  await dialog.getByLabel('Мой вариант').fill('I am agree.')
  await dialog.getByLabel('Исправление').fill('I am agree.')
  await expect(dialog.getByText('Сохранить')).toBeDisabled()
  await dialog.getByLabel('Исправление').fill('I agree.')
  await dialog.getByLabel('Почему так').fill('Agree — глагол.')
  await dialog.getByLabel('Пример или контекст').fill('I agree with you.')
  await dialog.getByText('Сохранить').click()
  await expect(dialog.getByRole('heading', { name: 'I agree.', exact: true })).toBeVisible()
  expect(await dialog.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
  await dialog.getByLabel('Закрыть').click()
  await page.locator('.threads').getByText('Грамматика').click()
  await expect(page.getByRole('log', { name: 'Грамматика' })).toBeVisible()
  await page.reload()
  await open.click()
  await dialog.getByRole('searchbox').fill('ГЛАГОЛ')
  await dialog.getByLabel('Изменить · I am agree.').click()
  await dialog.getByLabel('Почему так').fill('Здесь am лишнее.')
  await dialog.getByText('Сохранить').click()
  await expect(dialog.getByText('Здесь am лишнее.')).toBeVisible()
  await dialog.getByLabel('В архив · I am agree.').click()
  await dialog.getByLabel('Вернуть · I am agree.').click()
  await expect(dialog.getByLabel('В архив · I am agree.')).toBeVisible()
  await dialog.getByLabel('Закрыть').click()
  await page.getByRole('button', { name: 'Словарь', exact: true }).click()
  await expect(dialog.getByText('В словаре пока пусто')).toBeVisible()
})

test('frequent mistakes rise to the top and the count survives reload', async ({ page }) => {
  const created = await page.request.post('/api/courses', {
    data: { title: 'Frequent mistakes', studyLanguage: 'en', explanationLanguage: 'ru' },
  })
  const { id } = await created.json()
  for (const [original, correction] of [['I am agree', 'I agree'], ['She work', 'She works']]) {
    const saved = await page.request.post('/api/courses/' + id + '/mistakes', {
      data: { id: crypto.randomUUID(), original, correction },
    })
    expect(saved.status()).toBe(201)
  }
  await page.goto('/#/courses/' + id + '/lesson')
  const open = page.getByRole('button', { name: 'Ошибки', exact: true })
  await open.click()
  const first = page.getByRole('dialog').getByRole('listitem').first()
  await expect(first).toContainText('She works')
  await page.getByLabel('Отметить повтор ошибки · I am agree').click()
  await expect(first).toContainText('I agree')
  await expect(first).toContainText('Случаев · 2')
  await page.reload()
  await open.click()
  await expect(first).toContainText('Случаев · 2')
  await first.getByLabel('Уменьшить число случаев · I am agree').click()
  await expect(first).toContainText('She works')
})
