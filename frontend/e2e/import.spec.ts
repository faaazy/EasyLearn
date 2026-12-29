import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { expect, test, type Page } from '@playwright/test'
import { TextReader, Uint8ArrayWriter, ZipWriter } from '@zip.js/zip.js/lib/zip-core-native.js'

const file = fileURLToPath(new URL('../fixtures/hotel-demo.json', import.meta.url))
const json = readFileSync(file, 'utf8')
const hotel = 'Заселение в отель'
const train = 'Билеты на поезд'

async function openImport(page: Page) {
  await page.goto('/')
  await expect(page.locator('.hero h2')).toBeVisible()
  const link = page.locator('header').getByRole('link', { name: 'Импорт' })
  await expect(link).toHaveAttribute('href', '#/import')
  await link.click()
  await expect(page.locator('h1')).toHaveText('Импорт из ChatGPT')

  // The production build may load its worker or an additional font on demand.
  const origin = new URL(page.url()).origin
  const requests: string[] = []
  page.context().on('request', (request) => {
    const url = new URL(request.url())
    if (
      request.method() === 'GET' &&
      url.origin === origin &&
      !url.search &&
      /^\/assets\/[\w.-]+\.(js|woff2)$/.test(url.pathname)
    ) {
      return
    }
    requests.push(request.method() + ' ' + request.url())
  })
  return requests
}

async function paste(page: Page, source: string) {
  await page.getByRole('button', { name: 'Вставить JSON' }).click()
  await page.locator('textarea').fill(source)
  await page.getByRole('button', { name: 'Показать диалоги' }).click()
}

async function splitArchive() {
  const zip = new ZipWriter(new Uint8ArrayWriter(), { useWebWorkers: false })
  await zip.add('other.json', new TextReader('{}'))
  for (const [index, chat] of JSON.parse(json).entries()) {
    const part = new TextReader(JSON.stringify([chat]))
    await zip.add('export/conversations-' + (index + 1) + '.json', part)
  }
  return { name: 'export.zip', mimeType: 'application/zip', buffer: Buffer.from(await zip.close()) }
}

for (const source of ['file', 'zip', 'paste']) {
  test('local preview from ' + source + ' shows only the selected branch', async ({ page }) => {
    const requests = await openImport(page)
    if (source === 'paste') {
      await paste(page, json)
    } else {
      const input = page.locator('input[type=file]')
      await expect(input).toHaveJSProperty('multiple', true)
      await input.setInputFiles(source === 'zip' ? await splitArchive() : file)
    }

    const first = page.getByRole('button', { name: hotel })
    const second = page.getByRole('button', { name: train })
    await expect(first).toBeVisible()
    await expect(second).toBeVisible()
    await expect(page.locator('.import-message')).toHaveCount(0)
    await expect(page.locator('body')).not.toContainText(
      /Good evening|breakfast voucher|platform nine/,
    )

    const search = page.getByRole('searchbox')
    await search.fill('поезд')
    await expect(first).toBeHidden()
    await expect(second).toBeVisible()
    await search.fill('Good evening')
    await expect(first).toBeVisible()
    await expect(second).toBeHidden()
    await search.clear()
    await first.click()

    const messages = page.locator('.import-preview .import-message')
    await expect(messages).toHaveCount(4)
    await expect(messages).toContainText([
      'Давай разыграем заселение в отель. Я гость.',
      'Good evening! How can I help you?',
      'I have reservation.',
      'Повтори фразу целиком и добавь, на чьё имя забронирован номер.',
    ])
    await expect(messages.filter({ hasText: /breakfast voucher|platform nine/ })).toHaveCount(0)

    await second.click()
    await expect(messages).toHaveCount(2)
    await expect(messages).toContainText(['One ticket to Oxford', 'platform nine'])
    await page.getByRole('button', { name: 'Очистить' }).click()
    await expect(first).toHaveCount(0)
    await expect(second).toHaveCount(0)
    await expect(page.locator('.import-message')).toHaveCount(0)
    await expect(page.locator('body')).not.toContainText(
      /Good evening|breakfast voucher|platform nine/,
    )
    expect(requests).toEqual([])
  })
}

test('a missing parent triggers a warning without mixing in another answer', async ({ page }) => {
  const requests = await openImport(page)
  const damaged = JSON.parse(json)
  damaged[0].mapping.task.parent = 'missing'
  await paste(page, JSON.stringify(damaged))
  await page.getByRole('button', { name: hotel }).click()
  await expect(page.getByText('Нарушена связь')).toBeVisible()
  const messages = page.locator('.import-preview .import-message')
  await expect(messages).toHaveCount(1)
  await expect(messages).toContainText('Повтори фразу целиком')
  expect(requests).toEqual([])
})

test('the example stays readable in both languages at 360px', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  const requests = await openImport(page)
  await page.getByRole('button', { name: 'Открыть пример' }).click()
  await page.getByRole('button', { name: hotel }).click()
  for (const [language, heading] of [
    ['EN', 'Import from ChatGPT'],
    ['RU', 'Импорт из ChatGPT'],
  ]) {
    await page.getByRole('button', { name: language, exact: true }).click()
    await expect(page.locator('h1')).toHaveText(heading)
    await expect(page.locator('.import-preview .import-message')).toHaveCount(4)
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(360)
  }
  expect(requests).toEqual([])
})

test('ambiguous export requires a branch choice and forgets it on navigation', async ({ page }) => {
  await openImport(page)
  const [chat] = JSON.parse(json)
  delete chat.current_node
  await paste(page, JSON.stringify(chat))
  await page.getByRole('button', { name: hotel }).click()
  const messages = page.locator('.import-message')
  await expect(messages).toHaveCount(0)
  const branches = page.locator('.import-preview select')
  await branches.selectOption('archive')
  await expect(messages.last()).toContainText('breakfast voucher')
  await branches.selectOption('task')
  await expect(messages.last()).toContainText('Повтори фразу')
  await expect(messages.filter({ hasText: 'breakfast voucher' })).toHaveCount(0)
  await page.getByRole('navigation').getByRole('link', { name: 'Курсы' }).click()
  await page.getByRole('navigation').getByRole('link', { name: 'Импорт' }).click()
  await expect(page.getByRole('button', { name: hotel })).toHaveCount(0)
})

test('malformed, unsupported and oversized files can be replaced without a reload', async ({
  page,
}) => {
  const requests = await openImport(page)
  for (const [text, reason] of [
    ['{', 'повреждён'],
    ['{}', 'распознать'],
    [JSON.stringify(Array(50001).fill(null)), 'лимит'],
  ]) {
    await paste(page, text)
    await expect(page.getByRole('alert')).toContainText(reason)
  }
  await page.getByRole('button', { name: 'Открыть пример' }).click()
  await page.locator('summary').click()
  await page.locator('input[type=date]').first().fill('2030-01-01')
  await expect(page.getByText('Ничего не найдено')).toBeVisible()
  expect(requests).toEqual([])
})

test('the import route needs no API, even when opened directly', async ({ page }) => {
  const apiRequests: string[] = []
  await page.route('**/api/**', (route) => {
    apiRequests.push(route.request().url())
    return route.abort()
  })
  await page.goto('/#/import')
  await page.getByRole('button', { name: 'Открыть пример' }).click()
  await page.getByRole('button', { name: hotel }).click()
  await expect(page.locator('.import-message')).toHaveCount(4)
  expect(apiRequests).toEqual([])
})

test('save only the selected branch, retry a lost response and reopen after reload', async ({ page }) => {
  await openImport(page)
  const posts: string[] = []
  let lost = false
  await page.route('**/api/**', async (route) => {
    const request = route.request()
    if (request.method() === 'POST') posts.push(request.postData() || '')
    if (!lost && request.url().endsWith('/batches')) {
      lost = true
      const result = await route.fetch()
      expect(result.ok()).toBe(true)
      return route.abort()
    }
    await route.continue()
  })
  const button = (name: string) => page.getByRole('button', { name })
  await button('Открыть пример').click()
  await button(hotel).click()
  await button('Сохранить в курс').click()
  await page.getByRole('combobox', { name: 'Курс', exact: true }).selectOption({ label: 'Создать новый курс' })
  await page.getByLabel('Название курса').fill('Branch retry')
  await expect(button('Подтвердить сохранение')).toBeEnabled()
  expect(posts).toHaveLength(0)
  await button('Подтвердить сохранение').click()
  await button('Повторить').click()
  await expect(page.getByText('Ветка сохранена в курсе', { exact: false })).toBeVisible()
  expect(lost).toBe(true)
  expect(posts.join('')).toContain('Повтори фразу')
  expect(posts.join('')).not.toMatch(/voucher|Oxford|platform nine|Билеты на поезд|mapping/)
  await page.reload()
  await button('Сохранённые ветки').click()
  await button('Branch retry').filter({ hasText: 'Повтори фразу' }).click()
  const messages = page.locator('.import-message')
  await expect(messages).toHaveCount(4)
  await expect(messages.last()).toContainText('Повтори фразу')
})

test('incomplete history requires explicit consent and is paged in order', async ({ page }) => {
  await openImport(page)
  const mapping = Object.fromEntries(Array.from({ length: 51 }, (_, i) => [
    String(i), {
      parent: i ? String(i - 1) : 'missing',
      message: { id: String(i), author: { role: 'user' }, content: { parts: ['Step ' + i] } },
    },
  ]))
  await paste(page, JSON.stringify({ id: 'steps', title: 'Steps', mapping, current_node: '50' }))
  const button = (name: string) => page.getByRole('button', { name })
  await button('Steps').click()
  await button('Сохранить в курс').click()
  await expect(button('Подтвердить сохранение')).toBeDisabled()
  await page.getByRole('checkbox', { name: 'Согласен сохранить неполную историю' }).check()
  await button('Подтвердить сохранение').click()
  await expect(page.getByText('Ветка сохранена в курсе', { exact: false })).toBeVisible()
  await button('Очистить').click()
  await button('Сохранённые ветки').click()
  await button('Step 50').click()
  await expect(page.getByText('Неполная история', { exact: true })).toBeVisible()
  const messages = page.locator('.import-message')
  await expect(messages).toHaveCount(40)
  await button('Показать предыдущие').click()
  await expect(messages).toHaveCount(51)
  await expect(messages.first()).toContainText('Step 0')
  await expect(messages.last()).toContainText('Step 50')
})
