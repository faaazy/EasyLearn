import { randomUUID } from 'node:crypto'
import { test, expect, type Page } from '@playwright/test'

async function openBatch(page: Page) {
  const response = await page.request.post('/api/courses', {
    data: { title: 'Hotel ' + randomUUID().slice(0, 8), studyLanguage: 'en', explanationLanguage: 'ru' },
  })
  const { id } = await response.json()
  const path = '/api/courses/' + id
  const words = [
    { id: randomUUID(), term: 'reservation', meaning: 'бронь', context: 'I have a reservation.' },
    { id: randomUUID(), term: 'early check-in', meaning: 'раннее заселение', context: 'Is early check-in available?' },
    { id: randomUUID(), term: 'luggage', meaning: 'багаж', context: 'Can I leave my luggage here?' },
  ]
  for (const data of words) expect((await page.request.post(path + '/vocabulary', { data })).ok()).toBeTruthy()
  await page.goto('/#/courses/' + id + '/lesson')
  await page.getByRole('button', { name: 'Карточки', exact: true }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByText('Пакеты карточек').click()
  await expect(dialog.getByRole('checkbox')).toHaveCount(3)
  return { path, dialog, words }
}

test('phone creates selected cards once, then undoes only untouched cards after reloading', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  const { path, dialog } = await openBatch(page)
  const ids: string[] = []
  await page.route('**/cards/batches', async route => {
    if (route.request().method() !== 'POST') return route.continue()
    ids.push(route.request().postDataJSON().id)
    const result = await route.fetch()
    expect(result.ok()).toBeTruthy()
    return ids.length === 1 ? route.abort() : route.fulfill({ response: result })
  })
  await dialog.getByText('Выбрать все').click()
  await dialog.getByRole('checkbox', { name: /багаж/ }).uncheck()
  expect(await dialog.evaluate(el => el.scrollWidth <= el.clientWidth)).toBeTruthy()
  await dialog.getByText('Создать · 2').click()
  await dialog.getByText('Повторить', { exact: true }).click()
  await expect(dialog.getByRole('status')).toContainText('Создано карточек · 2')
  expect(ids).toEqual([expect.any(String), ids[0]])
  await dialog.getByText('К списку').click()
  await dialog.getByLabel('Изменить · бронь').click()
  await dialog.getByLabel('Вопрос').fill('бронирование')
  await dialog.getByText('Сохранить').click()
  await expect(dialog.getByRole('heading', { name: 'бронирование', exact: true })).toBeVisible()
  await page.reload()
  await page.getByRole('button', { name: 'Карточки', exact: true }).click()
  await dialog.getByText('Пакеты карточек').click()
  await expect(dialog.getByRole('checkbox')).toHaveCount(1)
  await dialog.getByText('Пакеты · 1').click()
  await dialog.getByText('Состав пакета').click()
  await expect(dialog.getByText('бронирование')).toBeVisible()
  await dialog.getByText('Отменить пакет').click()
  await dialog.getByText('Оставить пакет', { exact: true }).click()
  await dialog.getByText('Отменить пакет').click()
  await dialog.getByText('Подтвердить отмену').click()
  await expect(dialog.getByRole('status')).toContainText('В архиве · 1 из 2')
  await dialog.getByText('К списку').click()
  await expect(dialog.getByRole('heading', { name: 'бронирование', exact: true })).toBeVisible()
  await dialog.getByText('Архив · 1').click()
  await expect(dialog.getByText('раннее заселение')).toBeVisible()
  const cards = await (await page.request.get(path + '/cards')).json()
  expect(cards).toHaveLength(2)
})

test('stale preview refreshes without silently accepting a new meaning', async ({ page }) => {
  const { path, dialog, words } = await openBatch(page)
  await dialog.getByText('Выбрать все').click()
  const { id, ...text } = words[0]
  expect((await page.request.put(path + '/vocabulary/' + id, {
    data: { ...text, meaning: 'бронирование', version: 1, archived: false },
  })).ok()).toBeTruthy()
  await dialog.getByText('Создать · 3').click()
  await dialog.getByText('Обновить список').click()
  await expect(dialog.getByRole('checkbox', { name: /бронирование/ })).not.toBeChecked()
  await expect(dialog.getByText('Создать · 0')).toBeDisabled()
  expect(await (await page.request.get(path + '/cards')).json()).toEqual([])
})

test('English preview lets the learner change which 50 entries are selected', async ({ page }) => {
  const { dialog } = await openBatch(page)
  await dialog.getByLabel('Закрыть').click()
  await page.getByRole('button', { name: 'EN', exact: true }).click()
  const candidates = Array.from({ length: 51 }, (_, i) => ({
    id: randomUUID(), version: 1, front: 'Prompt ' + i, back: 'Answer ' + i, context: '',
  }))
  await page.route('**/cards/batches', route => route.fulfill({ json: { candidates, batches: [] } }))
  await page.getByRole('button', { name: 'Cards', exact: true }).click()
  await dialog.getByText('Card batches').click()
  await dialog.getByText('First 50').click()
  const boxes = dialog.getByRole('checkbox')
  await expect(boxes.last()).toBeDisabled()
  await boxes.first().uncheck()
  await boxes.last().check()
  await expect(dialog.getByText('Create · 50')).toBeEnabled()
  await dialog.getByText('Clear selection').click()
  await expect(dialog.getByRole('checkbox', { checked: true })).toHaveCount(0)
})
