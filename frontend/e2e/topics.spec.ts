import { randomUUID } from 'node:crypto'
import { expect, test } from '@playwright/test'

test('starting a topic adds its own practice deck once and keeps personal cards separate', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  const title = 'Topics ' + randomUUID().slice(0, 8)
  const course = await page.request.post('/api/courses', {
    data: { title, studyLanguage: 'en', explanationLanguage: 'ru' },
  })
  const { id } = await course.json()
  const path = '/api/courses/' + id + '/cards'
  const manual = { id: randomUUID(), front: 'личная фраза', back: 'personal phrase' }
  expect((await page.request.post(path, { data: manual })).status()).toBe(201)
  await page.goto('/#/courses/' + id + '/lesson')
  const open = page.getByRole('button', { name: 'Карточки', exact: true })
  const dialog = page.getByRole('dialog')
  const source = dialog.getByRole('combobox', { name: 'Источник карточек' })
  const topic = dialog.getByRole('combobox', { name: 'Тема', exact: true })
  const items = dialog.getByRole('listitem')
  async function choose(label: string, action: RegExp, key: string) {
    await dialog.getByRole('button', { name: 'Начать тему' }).click()
    const article = dialog.getByRole('article').filter({ hasText: label })
    await article.getByRole('button', { name: action }).click()
    await expect(source).toHaveValue('topic')
    await expect(topic).toHaveValue(key)
    await expect(items).toHaveCount(6)
    await expect(items.filter({ hasText: manual.front })).toHaveCount(0)
  }

  await open.click()
  await choose('В отеле', /^Начать/, 'hotel')
  const hotelFront = await items.first().getByRole('heading').innerText()
  await choose('В кафе', /^Начать/, 'cafe')
  await expect(items.filter({ hasText: hotelFront })).toHaveCount(0)
  await topic.selectOption('all')
  await expect(items).toHaveCount(12)
  await topic.selectOption('hotel')
  await dialog.getByText('Тренировка · 6', { exact: true }).click()
  await expect(dialog.getByRole('heading', { name: hotelFront, exact: true })).toBeVisible()
  await dialog.getByText('Не помню').click()
  await expect(dialog.getByRole('blockquote')).toBeVisible()
  await dialog.getByText('К списку').click()
  await source.selectOption('manual')
  await expect(items).toHaveCount(1)
  await expect(items).toContainText(manual.front)
  await expect(dialog.getByText('Тренировка · 1', { exact: true })).toBeVisible()
  await source.selectOption('all')
  await expect(items).toHaveCount(13)
  expect(await dialog.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)

  await page.reload()
  await open.click()
  await choose('В отеле', /^Продолжить/, 'hotel')
  expect(await (await page.request.get(path)).json()).toHaveLength(13)
  await dialog.getByLabel('Закрыть').click()
  await page.goto('/#/')
  await page.getByRole('button', { name: 'Все карточки' }).click()
  // Other tests share the owner, so only count this course's cards in the combined deck.
  const own = items.filter({ hasText: title })
  await source.selectOption('topic')
  await topic.selectOption('hotel')
  await expect(own).toHaveCount(6)
  await expect(own.filter({ hasText: hotelFront })).toHaveCount(1)
  await source.selectOption('manual')
  await expect(own).toHaveCount(1)
  await expect(own).toContainText(manual.front)
})
