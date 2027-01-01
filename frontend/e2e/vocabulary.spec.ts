import { randomUUID } from 'node:crypto'
import { expect, test, type Page } from '@playwright/test'

async function lesson(page: Page) {
  const result = await page.request.post('/api/courses', {
    data: { title: 'Vocabulary ' + randomUUID(), studyLanguage: 'en', explanationLanguage: 'ru' },
  })
  expect(result.status()).toBe(201)
  const { id } = await result.json()
  await page.goto('/#/courses/' + id + '/lesson')
  await expect(page.getByRole('log')).toBeVisible()
}

test('clip a phrase, retry a lost response and reuse it across course branches', async ({ page }) => {
  await lesson(page)
  const example = 'I have a reservation.'
  await page.getByLabel('Напишите сообщение…').fill(example)
  await page.getByRole('button', { name: 'Отправить' }).click()
  const message = page.getByRole('log').getByText(example, { exact: true })
  await expect(message).toBeVisible()
  await message.evaluate(node => {
    const range = document.createRange()
    range.setStart(node.firstChild!, 9)
    range.setEnd(node.firstChild!, 20)
    window.getSelection()!.removeAllRanges()
    window.getSelection()!.addRange(range)
  })
  await page.locator('article').filter({ hasText: example }).getByRole('button', { name: 'В словарь' }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog.getByLabel('Слово или фраза')).toHaveValue('reservation')
  await expect(dialog.getByLabel('Пример из урока')).toHaveValue(example)
  await dialog.getByLabel('Значение').fill('бронь')
  const ids: string[] = []
  await page.route('**/vocabulary', async route => {
    if (route.request().method() !== 'POST') return route.continue()
    ids.push(route.request().postDataJSON().id)
    const response = await route.fetch()
    expect(response.status()).toBe(201)
    return ids.length === 1 ? route.abort() : route.fulfill({ response })
  })
  await dialog.getByText('Сохранить').click()
  await expect(dialog.getByRole('alert')).toBeVisible()
  await dialog.getByText('Сохранить').click()
  await expect(dialog.getByRole('listitem')).toHaveCount(1)
  expect(ids).toEqual([expect.any(String), ids[0]])
  await dialog.getByLabel('Закрыть').click()
  await page.locator('.threads').getByText('Грамматика').click()
  await page.getByRole('button', { name: 'Словарь', exact: true }).click()
  await dialog.getByLabel('Изменить · reservation').click()
  await dialog.getByLabel('Значение').fill('бронирование')
  await dialog.getByText('Сохранить').click()
  await expect(dialog.getByText('бронирование')).toBeVisible()
  await page.reload()
  await page.getByRole('button', { name: 'Словарь', exact: true }).click()
  await expect(dialog.getByText('бронирование')).toBeVisible()
  await dialog.getByRole('searchbox').fill('БРОНЬ')
  await expect(dialog.getByText('Ничего не найдено')).toBeVisible()
  await dialog.getByRole('searchbox').fill('БРОНИР')
  await dialog.getByLabel('В архив · reservation').click()
  await dialog.getByLabel('Вернуть · reservation').click()
  await expect(dialog.getByLabel('В архив · reservation')).toBeVisible()
})

test('phone vocabulary keeps a conflicting draft until the latest version is requested', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  await lesson(page)
  await page.getByRole('button', { name: 'Словарь', exact: true }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByText('Добавить слово').click()
  await dialog.getByLabel('Слово или фраза').fill('platform')
  await dialog.getByLabel('Значение').fill('платформа')
  const created = page.waitForResponse(r => r.url().endsWith('/vocabulary') && r.request().method() === 'POST')
  await dialog.getByText('Сохранить').click()
  const response = await created
  const { id, version } = await response.json()
  await dialog.getByLabel('Изменить · platform').click()
  await dialog.getByLabel('Значение').fill('мой вариант')
  const changed = await page.request.put(response.url() + '/' + id, {
    data: { version, archived: false, term: 'platform', meaning: 'перрон', context: '' },
  })
  expect(changed.ok()).toBe(true)
  await dialog.getByText('Сохранить').click()
  await expect(dialog.getByRole('alert')).toContainText('Запись изменена')
  await expect(dialog.getByLabel('Значение')).toHaveValue('мой вариант')
  await dialog.getByText('Открыть актуальную версию').click()
  await expect(dialog.getByLabel('Значение')).toHaveValue('перрон')
  expect(await dialog.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
  await page.keyboard.press('Escape')
  await page.getByRole('button', { name: 'EN', exact: true }).click()
  await page.getByRole('button', { name: 'Vocabulary', exact: true }).click()
  await expect(dialog.getByText('перрон')).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(360)
})

test('archiving a stale entry shows the newer meaning and leaves it active', async ({ page }) => {
  await lesson(page)
  const courseId = page.url().split('/').at(-2)
  const url = '/api/courses/' + courseId + '/vocabulary'
  const entry = { id: randomUUID(), term: 'ticket', meaning: 'билет', context: '' }
  const created = await page.request.post(url, { data: entry })
  expect(created.status()).toBe(201)
  const { version } = await created.json()
  await page.getByRole('button', { name: 'Словарь', exact: true }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog.getByText('билет')).toBeVisible()
  const changed = await page.request.put(url + '/' + entry.id, {
    data: { version, archived: false, term: entry.term, meaning: 'проездной билет', context: '' },
  })
  expect(changed.ok()).toBe(true)
  await dialog.getByLabel('В архив · ticket').click()
  await expect(dialog.getByRole('alert')).toContainText('Проверьте новую версию')
  await expect(dialog.getByText('проездной билет')).toBeVisible()
  await expect(dialog.getByLabel('В архив · ticket')).toBeVisible()
})

test('course examples and local speech work without sending a lookup to a dictionary', async ({ page }) => {
  await page.addInitScript(() => {
    Object.defineProperty(window, 'speechSynthesis', { value: {
      cancel() {},
      getVoices: () => [{ lang: 'en-US', localService: false }, { lang: 'en-GB', localService: true }],
      speak: (phrase: SpeechSynthesisUtterance) => {
        document.body.dataset.spoken = phrase.voice?.lang + ' ' + phrase.text
      },
    } })
    Object.defineProperty(window, 'SpeechSynthesisUtterance', {
      value: class { constructor(public text: string) {} },
    })
  })
  await lesson(page)
  const courseId = page.url().split('/').at(-2)
  await page.request.post('/api/courses/' + courseId + '/vocabulary', {
    data: { id: randomUUID(), term: 'check in', meaning: 'зарегистрироваться' },
  })
  const example = 'Can we check in early?'
  await page.getByLabel('Напишите сообщение…').fill(example)
  await page.getByRole('button', { name: 'Отправить' }).click()
  await expect(page.getByRole('log').getByText(example, { exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Словарь', exact: true }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog.getByLabel('Послушать · check in')).toBeVisible()
  const centers = await dialog.locator('.example-actions button').evaluateAll(buttons =>
    buttons.map(button => {
      const label = document.createRange()
      label.selectNodeContents(button.lastChild!)
      const box = label.getBoundingClientRect()
      return box.y + box.height / 2
    }))
  expect(centers).toHaveLength(2)
  expect(Math.abs(centers[0] - centers[1])).toBeLessThan(1)
  await dialog.getByLabel('Послушать · check in').click()
  await expect(page.locator('body')).toHaveAttribute('data-spoken', 'en-GB check in')
  await dialog.getByText('Примеры', { exact: true }).click()
  await dialog.getByLabel('Послушать · ' + example).click()
  await expect(page.locator('body')).toHaveAttribute('data-spoken', 'en-GB ' + example)
  await expect(dialog.getByRole('link')).toHaveAttribute('href', /\?q=check%20in$/)
  await page.evaluate(() => { window.speechSynthesis.getVoices = () => [] })
  await dialog.getByLabel('Послушать · check in').click()
  await expect(dialog.getByRole('status')).toContainText('нет доступного английского голоса')
})
