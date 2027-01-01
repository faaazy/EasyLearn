import { test, expect, type Page } from '@playwright/test'
import { randomUUID } from 'node:crypto'

async function course(page: Page) {
  const response = await page.request.post('/api/courses', {
    data: { title: 'Card practice ' + randomUUID().slice(0, 8), studyLanguage: 'en', explanationLanguage: 'ru' },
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

test('a lost rating receipt can be retried once and the date survives a card edit', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  const path = await course(page)
  const id = randomUUID()
  const front = 'забронировать ' + id.slice(0, 6)
  const created = await page.request.post(path + '/cards', { data: { id, front, back: 'to book' } })
  expect(created.status()).toBe(201)
  const events: string[] = []
  await page.route('**/cards/' + id + '/reviews', async route => {
    const body = route.request().postDataJSON()
    events.push(body.eventId)
    expect(body).toMatchObject({ reviewVersion: 0, rating: 4, cardVersion: 1 })
    const response = await route.fetch()
    expect(response.status()).toBe(200)
    return events.length === 1 ? route.abort() : route.fulfill({ response })
  })
  const open = page.getByRole('button', { name: 'Карточки', exact: true })
  const dialog = page.getByRole('dialog')
  await open.click()
  await dialog.getByText('Тренировка · 1').click()
  const easy = dialog.getByRole('button', { name: 'Легко' })
  await expect(easy).toHaveCount(0)
  await dialog.getByText('Не помню').click()
  await expect(dialog.getByRole('group').getByRole('button')).toHaveCount(4)
  await easy.click()
  await dialog.getByRole('button', { name: 'Повторить' }).click()
  const receipt = dialog.locator('time')
  await expect(receipt).toBeVisible()
  expect(events).toEqual([expect.any(String), events[0]])
  const when = await receipt.getAttribute('datetime')
  await dialog.getByText('К списку').click()
  await dialog.getByLabel('Изменить · ' + front).click()
  await dialog.getByRole('textbox', { name: 'Ответ', exact: true }).fill('to reserve')
  await dialog.getByText('Сохранить').click()
  await expect(dialog.getByText(/Следующий повтор/)).toBeVisible()
  const [stored] = await (await page.request.get(path + '/cards')).json()
  expect(stored).toMatchObject({ dueAt: when, reviewVersion: 1, version: 2, back: 'to reserve' })
  await dialog.getByLabel('Закрыть').click()
  await page.goto('/#/')
  await page.getByRole('button', { name: 'Все карточки' }).click()
  await expect(dialog.getByRole('button', { name: /^На сегодня/ })).toHaveAttribute('aria-pressed', 'true')
  await expect(dialog.getByText(front)).toHaveCount(0)
  await dialog.getByRole('button', { name: /^Все ·/ }).click()
  await expect(dialog.getByText(front)).toBeVisible()
})

test.describe('local review day', () => {
  test.use({ timezoneId: 'America/New_York' })
  test('queue separates upcoming cards at local midnight and unlocks at the due instant', async ({ page }) => {
    await page.clock.install({ time: new Date('2026-03-08T03:59:00Z') })
    await page.route('**/api/cards', route => route.fulfill({ json: [
      { front: 'tonight', dueAt: '2026-03-08T04:30:00Z' },
      { front: 'tomorrow', dueAt: '2026-03-08T05:00:00Z' },
      { front: 'after DST', dueAt: '2026-03-09T04:00:00Z' },
    ].map(card => ({ ...card, id: randomUUID(), courseId: 'course', back: 'answer', occurrences: 0 })) }))
    await page.goto('/')
    await expect(page.getByRole('button', { name: 'Все карточки' })).toBeVisible()
    await page.getByRole('button', { name: 'Все карточки' }).click()
    const dialog = page.getByRole('dialog')
    await expect(dialog.getByText('tonight')).toBeVisible()
    await page.clock.pauseAt(new Date('2026-03-08T04:00:00Z'))
    await expect(dialog.getByText('tomorrow')).toHaveCount(0)
    await expect(dialog.getByText(/Тренировка/)).toHaveCount(0)
    await page.clock.fastForward(30 * 60 * 1000)
    await expect(dialog.getByText('Тренировка · 1')).toBeVisible()
    await page.clock.fastForward(30 * 60 * 1000)
    await expect(dialog.getByText('Тренировка · 2')).toBeVisible()
    await expect(dialog.getByText('after DST')).toHaveCount(0)
  })
})

test('phone restores a previous card text only after saving, keeping the review and the newer text', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  const path = await course(page) + '/cards'
  const id = randomUUID()
  const original = { front: 'Можно заселиться раньше?', back: 'Can I check in early?', context: 'My flight arrives at noon.' }
  const edited = { front: 'В какое время можно заселиться?', back: 'What time is check-in?', context: 'We arrive on Friday.' }
  expect((await page.request.post(path, { data: { id, ...original } })).status()).toBe(201)
  const review = await page.request.post(path + '/' + id + '/reviews', {
    data: { eventId: randomUUID(), cardVersion: 1, reviewVersion: 0, rating: 3 },
  })
  const { dueAt } = await review.json()
  expect((await page.request.put(path + '/' + id, { data: { ...edited, archived: false, version: 1 } })).ok()).toBeTruthy()
  await page.getByRole('button', { name: 'Карточки', exact: true }).click()
  const dialog = page.getByRole('dialog')
  const history = dialog.getByRole('button', { name: /^История изменений/ })
  await history.click()
  await expect(dialog.getByText(edited.back)).toBeVisible()
  await expect(dialog.getByText(original.context)).toBeVisible()
  expect(await dialog.evaluate(el => el.scrollWidth <= el.clientWidth)).toBeTruthy()
  const restore = dialog.getByText('Вернуть этот текст')
  await restore.click()
  await expect(dialog.getByLabel('Вопрос')).toHaveValue(original.front)
  await dialog.getByText('Отмена', { exact: true }).click()
  await expect(dialog.getByText(edited.front)).toBeVisible()
  await history.click()
  await restore.click()
  await dialog.getByText('Сохранить').click()
  await expect(dialog.getByRole('heading', { name: original.front, exact: true })).toBeVisible()
  const [stored] = await (await page.request.get(path)).json()
  expect(stored).toMatchObject({ ...original, version: 3, dueAt, reviewVersion: 1 })
  await history.click()
  await expect(dialog.getByText(edited.back)).toBeVisible()
  await expect(dialog.getByText('Совпадает с текущим текстом')).toBeVisible()
  await expect(restore).toHaveCount(1)
})

test('older card revisions load on demand and a stale restore cannot overwrite a concurrent edit', async ({ page }) => {
  const path = await course(page) + '/cards'
  const id = randomUUID()
  const front = 'У меня есть бронь'
  expect((await page.request.post(path, { data: { id, front, back: 'I have a reservation.' } })).ok()).toBeTruthy()
  const edit = (version: number) => page.request.put(path + '/' + id, {
    data: { front, back: 'Reservation ' + version, version, archived: false },
  })
  for (let version = 1; version <= 21; version++) expect((await edit(version)).ok()).toBeTruthy()
  await page.getByRole('button', { name: 'Карточки', exact: true }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByRole('button', { name: /^История изменений/ }).click()
  const older = dialog.getByText('Более ранние версии')
  await expect(older).toBeVisible()
  const first = dialog.getByRole('article').filter({ hasText: 'I have a reservation.' })
  await expect(first).toHaveCount(0)
  await older.click()
  await first.getByText('Вернуть этот текст').click()
  expect((await edit(22)).ok()).toBeTruthy()
  await dialog.getByText('Сохранить').click()
  await expect(dialog.getByRole('alert')).toContainText('изменена на другом устройстве')
  const answer = dialog.getByRole('textbox', { name: 'Ответ', exact: true })
  await expect(answer).toHaveValue('I have a reservation.')
  await dialog.getByText('Открыть актуальную версию').click()
  await expect(answer).toHaveValue('Reservation 22')
})
