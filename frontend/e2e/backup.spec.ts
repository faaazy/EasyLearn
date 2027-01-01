import { randomUUID } from 'node:crypto'
import { readFile } from 'node:fs/promises'
import { expect, test } from '@playwright/test'

test('phone downloads only the chosen course, checks the original file and rejects a modified copy', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  const title = 'Travel ' + randomUUID().slice(0, 8)
  const { id } = await (await page.request.post('/api/courses', {
    data: { title, studyLanguage: 'en', explanationLanguage: 'ru' },
  })).json()
  const path = '/api/courses/' + id
  const word = { id: randomUUID(), term: 'reservation', meaning: 'бронь', context: 'I have a reservation.' }
  expect((await page.request.post(path + '/vocabulary', { data: word })).ok()).toBeTruthy()
  await page.goto('/#/courses')
  await page.getByRole('button', { name: 'Резервные копии' }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByRole('combobox').selectOption(id)
  const download = page.waitForEvent('download')
  await dialog.getByText('Скачать копию').click()
  const file = await download
  expect(file.suggestedFilename()).toBe('easylearn-' + id + '.json')
  const bytes = await readFile(await file.path())
  const backup = JSON.parse(bytes.toString())
  expect(backup.data.course.title).toBe(title)
  expect(backup.data.words).toMatchObject([word])
  expect(bytes.toString()).not.toContain('ownerId')
  await dialog.getByRole('button', { name: 'Проверить файл' }).click()
  const input = dialog.getByLabel('Выбрать файл JSON')
  const check = dialog.getByText('Проверить копию')
  await input.setInputFiles({ name: file.suggestedFilename(), mimeType: 'application/json', buffer: bytes })
  const sent = page.waitForResponse('**/courses/backup/check')
  await check.click()
  expect((await sent).status()).toBe(200)
  await expect(dialog.getByRole('status')).toContainText('Пробное восстановление прошло успешно')
  await expect(dialog.getByText(title)).toBeVisible()
  await expect(dialog.locator('dl div').filter({ hasText: 'Записи словаря' })).toContainText('1')
  expect(await dialog.evaluate(el => el.scrollWidth <= el.clientWidth)).toBeTruthy()
  const changed = Buffer.from(bytes.toString().replace('reservation', 'book'))
  expect(changed.equals(bytes)).toBe(false)
  await input.setInputFiles({ name: 'changed.json', mimeType: 'application/json', buffer: changed })
  await check.click()
  await expect(dialog.getByRole('alert')).toContainText('Не удалось проверить копию')
  await expect(dialog.getByRole('status')).toHaveCount(0)
  await dialog.getByLabel('Закрыть').click()
  await page.reload()
  await expect(page.getByRole('heading', { name: title, exact: true })).toHaveCount(1)
  expect(await (await page.request.get(path + '/vocabulary')).json()).toMatchObject([word])
})

test('checking an unrelated file stays local and closing the dialog clears its selection', async ({ page }) => {
  await page.goto('/#/courses')
  await page.getByRole('button', { name: 'EN', exact: true }).click()
  const backups = page.getByRole('button', { name: 'Backups' })
  await backups.click()
  const dialog = page.getByRole('dialog')
  const tab = dialog.getByRole('button', { name: 'Check file' })
  await tab.click()
  const requests: string[] = []
  page.on('request', req => { if (req.method() !== 'GET' || req.url().includes('/api/courses/backup')) requests.push(req.url()) })
  await dialog.getByLabel('Choose JSON file').setInputFiles({
    name: 'conversations.json', mimeType: 'application/json', buffer: Buffer.from('[{"title":"Other"}]'),
  })
  const check = dialog.getByText('Check backup')
  await check.click()
  await expect(dialog.getByRole('alert')).toContainText('Could not verify')
  expect(requests).toEqual([])
  await page.keyboard.press('Escape')
  await backups.click()
  await tab.click()
  await expect(check).toBeDisabled()
  await expect(dialog.getByText('conversations.json')).toHaveCount(0)
})
