import { expect, test, type Page } from '@playwright/test'

const button = (page: Page, name: string) => page.getByRole('button', { name, exact: true })
const coursePicker = (page: Page) => page.getByRole('combobox', { name: 'Курс', exact: true })

async function preview(page: Page) {
  await page.goto('/#/import')
  await button(page, 'Открыть пример').click()
  await page.getByRole('button', { name: /Заселение в отель/ }).click()
  await button(page, 'Сохранить в курс').click()
}

test('create a course once, review a task and keep its source on reload', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  const title = 'Hotel reception'
  const ids: string[] = []
  await page.route('**/api/courses', async (route) => {
    if (route.request().method() !== 'POST') return route.continue()
    ids.push(route.request().postDataJSON().clientRequestId)
    if (ids.length > 1) return route.continue()
    const result = await route.fetch()
    expect(result.ok()).toBe(true)
    await route.abort()
  })
  await preview(page)
  await coursePicker(page).selectOption({ label: 'Создать новый курс' })
  const input = page.getByLabel('Название курса')
  await expect(input).toHaveValue('Заселение в отель')
  await input.fill(title)
  await page.getByLabel('Язык объяснений').selectOption('en')
  expect(ids).toHaveLength(0)
  await button(page, 'Подтвердить сохранение').click()
  await button(page, 'Повторить').click()
  await button(page, 'Восстановить задание').click()
  expect(ids).toEqual([expect.any(String), ids[0]])
  const courses = await (await page.request.get('/api/courses')).json()
  expect(courses.filter((c: {title: string}) => c.title === title)).toEqual([
    expect.objectContaining({ explanationLanguage: 'en', studyLanguage: 'en' }),
  ])
  const task = page.getByLabel('Задание для урока')
  await expect(task).toHaveValue(/Повтори фразу/)
  const revised = 'Ask the receptionist for your key.'
  await task.fill(' ')
  await expect(button(page, 'Применить и открыть урок')).toBeDisabled()
  await task.fill(revised)
  await button(page, 'EN').click()
  await expect(page.getByLabel('Lesson task')).toHaveValue(revised)
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(360)
  await button(page, 'Apply and open lesson').click()
  await expect(page.locator('.imported-task')).toContainText(revised)
  await page.reload()
  await expect(page.getByRole('heading', { name: title })).toBeVisible()
  await page.getByText('Source in the saved branch').click()
  await expect(page.locator('.task-source p')).toContainText('Повтори фразу')
  await page.getByText('Today', { exact: true }).click()
  await expect(page.locator('.hero p')).toContainText(revised)
})

test('existing lesson changes only after confirmation and rejects a stale review', async ({ page }) => {
  const course = await (await page.request.post('/api/courses', {
    data: { title: 'Weekend English', explanationLanguage: 'ru', studyLanguage: 'en' },
  })).json()
  const path = '/api/courses/' + course.id + '/conversations'
  const lesson = async () => (await (await page.request.get(path)).json())
    .find((c: {kind: string}) => c.kind === 'lesson')
  const id = (await lesson()).id
  const send = async (text: string) => {
    const response = await page.request.post('/api/conversations/' + id + '/messages', {
      data: { clientMessageId: crypto.randomUUID(), text },
    })
    expect(response.ok()).toBe(true)
  }
  await send('Hello')
  const original = (await lesson()).lastTask
  await preview(page)
  await coursePicker(page).selectOption(course.id)
  await button(page, 'Подтвердить сохранение').click()
  await expect(button(page, 'Восстановить задание')).toBeVisible()
  await page.reload()
  await button(page, 'Сохранённые ветки').click()
  await page.getByRole('button', { name: /Weekend English/ }).click()
  await button(page, 'Восстановить задание').click()
  await expect(page.locator('.prior-task')).toHaveText(original)
  await button(page, 'Отмена').click()
  expect((await lesson()).lastTask).toBe(original)
  await button(page, 'Восстановить задание').click()
  const replace = button(page, 'Заменить задание и открыть урок')
  await expect(replace).toBeEnabled()
  await send('Second answer')
  const latest = (await lesson()).lastTask
  await replace.click()
  await expect(page.getByRole('alert')).toContainText('Урок или источник изменился')
  expect((await lesson()).lastTask).toBe(latest)
  await button(page, 'Отмена').click()
  await button(page, 'Восстановить задание').click()
  await expect(page.locator('.prior-task')).toHaveText(latest)
  await replace.click()
  await expect(page.locator('.imported-task')).toContainText('Повтори фразу')
  await expect(page.locator('.user').getByText('Second answer')).toBeVisible()
  await page.getByLabel('Напишите сообщение…').fill('I have a reservation.')
  await button(page, 'Отправить').click()
  await expect(page.locator('.imported-task')).toHaveCount(0)
  await expect(page.locator('.demo')).toHaveCount(3)
})
