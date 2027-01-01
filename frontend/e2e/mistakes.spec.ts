import { test, expect } from '@playwright/test'

test('a correction can be found, edited and archived from another branch on a phone', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 800 })
  const created = await page.request.post('/api/courses', {
    data: { title: 'Travelling', studyLanguage: 'en', explanationLanguage: 'ru' },
  })
  const { id } = await created.json()
  await page.goto('/#/courses/' + id + '/lesson')
  const open = page.getByRole('button', { name: 'Ошибки', exact: true })
  await open.click()
  const dialog = page.getByRole('dialog')
  await dialog.getByText('Добавить ошибку').click()
  await dialog.getByLabel('Мой вариант').fill('I am agree.')
  await dialog.getByLabel('Исправление').fill('I am agree.')
  await expect(dialog.getByText('Сохранить')).toBeDisabled()
  await dialog.getByLabel('Исправление').fill('I agree.')
  await dialog.getByLabel('Почему так').fill('Agree — глагол.')
  await dialog.getByLabel('Пример или контекст').fill('I agree with you.')
  await dialog.getByText('Сохранить').click()
  await expect(dialog.getByRole('heading', { name: 'I agree.', exact: true })).toBeVisible()
  expect(await dialog.evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true)
  await dialog.getByLabel('Закрыть').click()
  await page.locator('.threads').getByText('Грамматика').click()
  await expect(page.getByRole('log', { name: 'Грамматика' })).toBeVisible()
  await page.reload()
  await open.click()
  await dialog.getByRole('searchbox').fill('ГЛАГОЛ')
  await dialog.getByLabel('Изменить · I am agree.').click()
  await dialog.getByLabel('Почему так').fill('Здесь am лишнее.')
  await dialog.getByText('Сохранить').click()
  await expect(dialog.getByText('Здесь am лишнее.')).toBeVisible()
  await dialog.getByLabel('В архив · I am agree.').click()
  await dialog.getByLabel('Вернуть · I am agree.').click()
  await expect(dialog.getByLabel('В архив · I am agree.')).toBeVisible()
  await dialog.getByLabel('Закрыть').click()
  await page.getByRole('button', { name: 'Словарь', exact: true }).click()
  await expect(dialog.getByText('В словаре пока пусто')).toBeVisible()
})

test('repeated messages in one course create a priority card in both decks', async ({ page }) => {
  const created = await page.request.post('/api/courses', {
    data: { title: 'Frequent mistakes', studyLanguage: 'en', explanationLanguage: 'ru' },
  })
  const { id } = await created.json()
  for (const [original, correction] of [['I am agree', 'I agree'], ['She work', 'She works']]) {
    const saved = await page.request.post('/api/courses/' + id + '/mistakes', {
      data: { id: crypto.randomUUID(), original, correction },
    })
    expect(saved.status()).toBe(201)
  }
  await page.goto('/#/courses/' + id + '/lesson')
  const open = page.getByRole('button', { name: 'Ошибки', exact: true })
  await open.click()
  const first = page.getByRole('dialog').getByRole('listitem').first()
  await expect(first).toContainText('She works')
  await expect(page.getByRole('button', { name: /число случаев|повтор ошибки/ })).toHaveCount(0)
  const dialog = page.getByRole('dialog')
  await dialog.getByLabel('Закрыть').click()
  const conversations = await (await page.request.get('/api/courses/' + id + '/conversations')).json()
  for (const [index, thread] of conversations.slice(0, 2).entries()) {
    const response = await page.request.post('/api/conversations/' + thread.id + '/messages', {
      data: { clientMessageId: crypto.randomUUID(), text: 'I am agree.' },
    })
    expect(response.ok()).toBeTruthy()
    if (index === 0) expect(await (await page.request.get('/api/courses/' + id + '/cards')).json()).toEqual([])
  }
  const other = await page.request.post('/api/courses', {
    data: { title: 'Separate course', studyLanguage: 'en', explanationLanguage: 'ru' },
  })
  const otherId = (await other.json()).id
  const saved = await page.request.post('/api/courses/' + otherId + '/cards', {
    data: { id: crypto.randomUUID(), front: 'A separate prompt', back: 'Another course' },
  })
  expect(saved.ok()).toBeTruthy()
  await page.reload()
  await open.click()
  await expect(first).toContainText('I agree')
  await expect(first).toContainText('Частая ошибка')
  await dialog.getByLabel('Закрыть').click()
  await page.getByRole('button', { name: 'Карточки', exact: true }).click()
  await expect(dialog.getByRole('listitem')).toHaveCount(1)
  await expect(first).toContainText('I am agree')
  await dialog.getByLabel('Закрыть').click()
  await page.goto('/#/')
  await page.getByRole('button', { name: 'Все карточки' }).click()
  await expect(first).toContainText('Frequent mistakes')
  await expect(dialog.getByText('A separate prompt')).toBeVisible()
  await dialog.getByRole('button', { name: /Тренировка/ }).click()
  await expect(dialog.getByText('I am agree', { exact: true })).toBeVisible()
  await expect(dialog.getByText('I agree', { exact: true })).toHaveCount(0)
  const question = dialog.locator(".question-card")
  const top = await question.evaluate(el => el.getBoundingClientRect().top)
  await dialog.getByText('Не помню').click()
  await expect(dialog.getByText('I agree', { exact: true })).toBeVisible()
  await expect(dialog.locator('.answer-card')).toHaveCSS('animation-name', 'draw-answer')
  expect(await question.evaluate(el => el.getBoundingClientRect().top)).toBeCloseTo(top, 0)
  await page.emulateMedia({ reducedMotion: 'reduce' })
  await expect(dialog.locator('.answer-card')).toHaveCSS('animation-name', 'none')
})
