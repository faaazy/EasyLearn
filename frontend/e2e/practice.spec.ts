import { randomUUID } from 'node:crypto'
import { expect, test } from '@playwright/test'

test('mobile practice filters the selected course before starting a topic or a personal session', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  const course = await page.request.post('/api/courses', {
    data: { title: 'Practice ' + randomUUID().slice(0, 8), studyLanguage: 'en', explanationLanguage: 'ru' },
  })
  expect(course.status()).toBe(201)
  const { id } = await course.json()
  const path = '/api/courses/' + id + '/cards'
  const topic = await page.request.post(path + '/topics/hotel', { data: {} })
  expect(await topic.json()).toMatchObject({ created: 6 })
  const manual = { id: randomUUID(), front: 'личный вопрос', back: 'personal question' }
  expect((await page.request.post(path, { data: manual })).status()).toBe(201)

  const fits = async () => {
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
  }
  const button = (name: string) => page.getByRole('button', { name, exact: true })
  await page.goto('/#/')
  await page.getByRole('link', { name: 'Тренировка', exact: true }).click()
  await expect(page).toHaveURL(/#\/practice$/)
  const courses = page.getByRole('combobox', { name: 'Курс', exact: true })
  await courses.selectOption(id)
  await button('Все источники').click()
  await expect(button('Начать · 7')).toBeVisible()
  await expect(button('Пакеты из словаря')).toBeVisible()
  await fits()

  await button('Из ошибок').click()
  await expect(page.getByText('По этому фильтру карточек нет')).toBeVisible()
  await expect(button('Начать · 7')).toHaveCount(0)
  await button('Мои карточки').click()
  await button('Начать · 1').click()
  await expect(page.getByRole('heading', { name: manual.front })).toBeVisible()
  await expect(page.getByText(manual.back)).toHaveCount(0)
  await button('Не помню').click()
  await expect(page.getByText(manual.back, { exact: true })).toBeVisible()
  await button('К списку').click()

  await expect(courses).toHaveValue(id)
  await button('По темам').click()
  await page.getByRole('combobox', { name: 'Тема', exact: true }).selectOption('hotel')
  await fits()
  await button('Начать · 6').click()
  await expect(page.getByText('1 / 6', { exact: true })).toBeVisible()
  await expect(page.getByText(manual.front)).toHaveCount(0)
  await button('Не помню').click()
  await expect(page.getByRole('blockquote')).toBeVisible()
  await fits()
  await button('К списку').click()
  await courses.selectOption('all')
  await expect(courses).toHaveValue('all')
})
