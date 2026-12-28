import { expect, test, type Page } from '@playwright/test'

const button = (page: Page, name: string) => page.getByRole('button', { name, exact: true })
const instructions = 'Дайте одно короткое задание про завтрак в отеле.'
const trial = 'Спросите по-английски, во сколько начинается завтрак.'

async function saveExample(page: Page, title: string) {
  const response = await page.request.post('/api/courses', {
    data: { title, studyLanguage: 'en', explanationLanguage: 'ru' },
  })
  expect(response.ok()).toBe(true)
  const { id } = await response.json()
  const profile = '/api/courses/' + id + '/profile'
  expect((await page.request.patch(profile, {
    data: { method: 'Previous method', note: 'Keep my note' },
  })).ok()).toBe(true)
  await page.goto('/#/import')
  await button(page, 'Открыть пример').click()
  await page.getByRole('button', { name: /Заселение в отель/ }).click()
  await button(page, 'Сохранить в курс').click()
  await page.getByRole('combobox', { name: 'Курс', exact: true }).selectOption(id)
  await button(page, 'Подтвердить сохранение').click()
  await expect(button(page, 'Перенести методику')).toBeVisible()
  return { profile, lesson: '/#/courses/' + id + '/lesson' }
}

test('review stays local until confirmed and the trial matches the next demo turn', async ({ page }) => {
  const { profile, lesson } = await saveExample(page, 'Method preview')
  const edits: string[] = []
  page.on('request', (request) => {
    if (request.method() !== 'GET') edits.push(request.postData() ?? '')
  })
  await page.setViewportSize({ width: 360, height: 800 })
  await button(page, 'Перенести методику').click()
  await page.getByLabel('Инструкция преподавателя').fill(instructions)
  await button(page, 'Предпросмотр').click()
  await expect(page.locator('.method-trial p')).toHaveText(trial)
  await expect(page.getByText('Previous method', { exact: true })).toBeVisible()
  await button(page, 'EN').click()
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(360)
  await page.getByRole('radio', { name: 'Matches', exact: true }).check()
  expect(edits).toHaveLength(0)
  await button(page, 'Replace method').click()
  await expect.poll(async () => (await (await page.request.get(profile)).json()).method).toBe(instructions)
  expect(edits).toHaveLength(1)
  expect(edits[0]).toContain(instructions)
  expect(edits[0]).not.toMatch(/reservation|Keep my note|Oxford/)
  await button(page, 'RU').click()
  await page.setViewportSize({ width: 1280, height: 840 })
  await page.goto(lesson)
  await expect(page.getByLabel('Методика')).toHaveValue(instructions)
  await expect(page.getByLabel('Общая заметка')).toHaveValue('Keep my note')
  await expect(page.locator('.history article')).toHaveCount(0)
  await page.getByLabel('Напишите сообщение…').fill('Hello!')
  await button(page, 'Отправить').click()
  await expect(page.locator('.demo p')).toHaveText(trial)
})

test('library review and memory editor cannot silently overwrite one another', async ({ page }) => {
  const { lesson, profile } = await saveExample(page, 'Conflict review')
  await page.reload()
  await button(page, 'Сохранённые ветки').click()
  await page.getByRole('button', { name: /Conflict review/ }).click()
  await button(page, 'Перенести методику').click()
  const draft = 'Practice only airport vocabulary.'
  await page.getByLabel('Инструкция преподавателя').fill(draft)
  await button(page, 'Предпросмотр').click()
  const mismatch = page.getByRole('radio', { name: 'Не соответствует', exact: true })
  const approve = page.getByRole('checkbox', { name: 'Сохранить методику, несмотря на результат проверки' })
  const replace = button(page, 'Заменить методику')
  await mismatch.check()
  await expect(replace).toBeDisabled()
  await approve.check()
  const other = await page.context().newPage()
  await other.goto(lesson)
  const method = other.getByLabel('Методика')
  await expect(method).toHaveValue('Previous method')
  await method.fill('Edited elsewhere')
  await button(other, 'Сохранить').click()
  await expect(other.getByRole('status')).toHaveText('Сохранено')
  await method.fill('Unsubmitted draft')
  await other.getByLabel('Общая заметка').fill('Note in progress')
  await replace.click()
  await expect(page.getByRole('alert')).toContainText('Данные курса изменились')
  await button(page, 'Загрузить текущую методику').click()
  await expect(page.getByLabel('Инструкция преподавателя')).toHaveValue(draft)
  await button(page, 'Предпросмотр').click()
  await expect(page.getByText('Edited elsewhere', { exact: true })).toBeVisible()
  await mismatch.check()
  await approve.check()
  await replace.click()
  await expect(page.getByText(/Методика сохранена в курсе/)).toBeVisible()
  await button(other, 'Сохранить').click()
  await expect(other.getByRole('alert')).toContainText('Память курса изменилась')
  await expect(method).toHaveValue('Unsubmitted draft')
  await button(other, 'Отменить правку методики и загрузить актуальную').click()
  await expect(method).toHaveValue(draft)
  await expect(other.getByLabel('Общая заметка')).toHaveValue('Note in progress')
  await button(other, 'Сохранить').click()
  await expect(other.getByRole('status')).toHaveText('Сохранено')
  expect(await (await page.request.get(profile)).json()).toEqual({ method: draft, note: 'Note in progress' })
})
