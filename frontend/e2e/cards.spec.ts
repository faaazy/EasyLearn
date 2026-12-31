import { test, expect, type Page } from '@playwright/test'
import { randomUUID } from 'node:crypto'

async function course(page: Page) {
  const response = await page.request.post('/api/courses', {
    data: { title: 'Card practice', studyLanguage: 'en', explanationLanguage: 'ru' },
  })
  const { id } = await response.json()
  await page.goto('/#/courses/' + id + '/lesson')
  return '/api/courses/' + id
}

test('manual cards hide the answer and example until an attempt, then reset on restart', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  await course(page)
  const open = page.getByRole('button', { name: 'Карточки', exact: true })
  await open.click()
  const dialog = page.getByRole('dialog')
  await dialog.getByText('Создать карточку').click()
  await dialog.getByLabel('Вопрос').fill('забронировать номер')
  await dialog.getByRole('textbox', { name: 'Ответ', exact: true }).fill('book a room')
  await dialog.getByLabel('Пример или пояснение').fill('May I book a room?')
  await dialog.getByText('Сохранить').click()
  await expect(dialog.getByRole('heading', { name: 'забронировать номер' })).toBeVisible()
  await page.reload()
  await open.click()
  await dialog.getByText('Тренировка · 1').click()
  await expect(dialog.getByText(/book a room/)).toHaveCount(0)
  await expect(dialog.getByText('Сверить ответ')).toBeDisabled()
  await dialog.getByLabel('Ваш ответ').fill('reserve a room')
  await dialog.getByText('Сверить ответ').click()
  await expect(dialog.getByText('book a room', { exact: true })).toBeVisible()
  await expect(dialog.getByText('May I book a room?')).toBeVisible()
  await dialog.getByText('Завершить').click()
  await dialog.getByText('Ещё раз').click()
  await expect(dialog.getByLabel('Ваш ответ')).toHaveValue('')
  await expect(dialog.getByText(/book a room/)).toHaveCount(0)
  await dialog.getByText('Не помню').click()
  await expect(dialog.getByText('book a room', { exact: true })).toBeVisible()
  await dialog.getByText('К списку').click()
  await dialog.getByLabel('В архив · забронировать номер').click()
  await expect(dialog.getByLabel('Вернуть · забронировать номер')).toBeVisible()
  await expect(dialog.getByText(/Тренировка/)).toHaveCount(0)
  expect(await dialog.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
})

test('card drafts from words and mistakes remain independent of the source', async ({ page }) => {
  const path = await course(page)
  const dialog = page.getByRole('dialog')
  for (const [section, title, source, front, back] of [
    ['vocabulary', 'Словарь', { term: 'ticket', meaning: 'билет' }, 'билет', 'ticket'],
    ['mistakes', 'Ошибки', { original: 'I am agree.', correction: 'I agree.' }, 'I am agree.', 'I agree.'],
  ] as const) {
    const saved = await page.request.post(path + '/' + section, { data: { id: randomUUID(), ...source } })
    expect(saved.status()).toBe(201)
    await page.getByRole('button', { name: title, exact: true }).click()
    await dialog.getByText('В карточку').click()
    await expect(dialog.getByLabel('Вопрос')).toHaveValue(front)
    await expect(dialog.getByRole('textbox', { name: 'Ответ', exact: true })).toHaveValue(back)
    await dialog.getByRole('textbox', { name: 'Ответ', exact: true }).fill(back + '!')
    await dialog.getByText('Сохранить').click()
    await expect(dialog.getByRole('heading', { name: front })).toBeVisible()
    await dialog.getByLabel('Закрыть').click()
    const rows = await (await page.request.get(path + '/' + section)).json()
    expect(rows[0]).toMatchObject(source)
  }
  await page.getByRole('button', { name: 'Карточки', exact: true }).click()
  await dialog.getByText('Тренировка · 2').click()
  await dialog.getByText('Не помню').click()
  await dialog.getByText('Дальше').click()
  await expect(dialog.getByLabel('Ваш ответ')).toHaveValue('')
  await expect(dialog.getByText('Сверить ответ')).toBeDisabled()
})
