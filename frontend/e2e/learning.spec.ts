import { expect, test, type Page } from '@playwright/test'

async function createCourse(page: Page, name: string) {
  await page.getByRole('navigation').getByText('Курсы').click()
  await page.getByText('Новый курс', { exact: true }).first().click()
  await page.getByLabel('Название курса').fill(name)
  await page.getByLabel('Язык объяснений').selectOption('en')
  await page.getByText('Создать курс').click()
  // The course catalogue may still show a card with the same title.
  await expect(page.getByRole('heading', { level: 1, name, exact: true })).toBeVisible()
}

test('shared profile, separate branches, lost acknowledgement and resume', async ({ page }) => {
  await page.goto('/')
  await createCourse(page, 'City trip')
  await page.getByLabel('Методика').fill('Short examples')
  await page.getByLabel('Общая заметка').fill('Weekend in London')
  await page.getByText('Сохранить').click()
  await expect(page.getByRole('status')).toHaveText('Сохранено')
  await page.getByText('Грамматика', { exact: true }).click()

  // A late first history read can acknowledge the committed message before retry.
  const grammar = page.getByRole('log', { name: 'Грамматика' })
  await expect(grammar.getByText('Напишите первую реплику на английском.')).toBeVisible()
  const ids: string[] = []
  await page.route('**/messages', async (route) => {
    if (route.request().method() !== 'POST') return route.continue()
    ids.push(route.request().postDataJSON().clientMessageId)
    if (ids.length > 1) return route.continue()
    const result = await route.fetch()
    expect(result.status()).toBe(204)
    await route.abort()
  })
  await page.getByLabel('Напишите сообщение…').fill('One train ticket')
  await page.getByRole('button', { name: 'Отправить' }).click()
  const retry = page.getByRole('button', { name: 'Повторить' })
  await expect(retry).toBeVisible()
  await retry.click()
  await expect(grammar.getByText('Демо-ответ')).toHaveCount(1)
  await expect(page.getByLabel('Напишите сообщение…')).toBeEditable()
  await page.unroute('**/messages')
  expect(ids).toEqual([expect.any(String), ids[0]])
  await page.reload()
  await expect(page.getByText('One train ticket')).toHaveCount(1)
  await expect(page.locator('.demo p')).toContainText('Use the past tense')
  await expect(page.getByLabel('Методика')).toHaveValue('Short examples')
  await expect(page.getByLabel('Общая заметка')).toHaveValue('Weekend in London')
  await page.getByText('Сегодня').click()
  await expect(page.locator('.hero p')).toContainText('Use the past tense')
  await page.getByText('Продолжить занятие').click()
  await expect(page.locator('.chat h2')).toHaveText('Грамматика')
  for (const name of ['Разговорная практика', 'Основной урок']) {
    await page.locator('.threads').getByText(name).click()
    await expect(page.getByRole('log', { name }).getByText('Напишите первую реплику на английском.')).toBeVisible()
    await expect(page.getByText('One train ticket')).toHaveCount(0)
    await expect(page.getByLabel('Общая заметка')).toHaveValue('Weekend in London')
  }
  await createCourse(page, 'New subject')
  await expect(page.getByLabel('Общая заметка')).toHaveValue('')
  await page.getByText('Грамматика', { exact: true }).click()
  await expect(grammar.getByText('Напишите первую реплику на английском.')).toBeVisible()
})

test('interrupted send survives reload and stays in its own branch', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  await page.goto('/')
  await createCourse(page, 'A'.repeat(120))
  await page.route('**/messages', (route) =>
    route.request().method() === 'POST' ? route.abort() : route.continue(),
  )
  await page.getByLabel('Напишите сообщение…').fill('Hello!')
  await page.getByRole('button', { name: 'Отправить' }).click()
  await expect(page.getByRole('button', { name: 'Повторить' })).toBeVisible()
  await page.reload()
  await page.locator('.threads').getByText('Грамматика').click()
  await expect(page.getByLabel('Напишите сообщение…')).toHaveValue('')
  await page.locator('.threads').getByText('Основной урок').click()
  await expect(page.getByLabel('Напишите сообщение…')).toHaveValue('Hello!')
  await page.unroute('**/messages')
  await page.getByRole('button', { name: 'Повторить' }).click()
  await expect(page.getByText('Демо-ответ')).toHaveCount(1)
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(360)
})

test('definitive rejection leaves text editable', async ({ page }) => {
  await page.goto('/')
  await createCourse(page, 'Train station')
  await page.route('**/messages', (route) =>
    route.request().method() === 'POST' ? route.fulfill({ status: 400 }) : route.continue(),
  )
  const input = page.getByLabel('Напишите сообщение…')
  await input.fill('My first try')
  await input.press('Enter')
  await expect(page.getByRole('alert')).toHaveText('Проверьте введённые данные.')
  await expect(input).toHaveValue('My first try')
  await expect(input).toBeEditable()
  await page.unroute('**/messages')
  await input.fill('My second try')
  await input.press('Enter')
  await expect(page.locator('.user p')).toHaveText('My second try')
})
