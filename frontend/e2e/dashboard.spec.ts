import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'

async function expectNoHorizontalScroll(page: Page) {
  const { scrollWidth, clientWidth } = await page.evaluate(() => ({
    scrollWidth: document.documentElement.scrollWidth,
    clientWidth: document.documentElement.clientWidth,
  }))
  expect(scrollWidth).toBe(clientWidth)
}

for (const width of [360, 1280]) {
  test('dashboard and lesson at ' + width, async ({ page }) => {
    const checkContrast = async () => {
      const result = await new AxeBuilder({ page }).withRules(['color-contrast']).analyze()
      expect(
        result.violations.flatMap((v) => v.nodes.map((n) => [n.target, n.failureSummary])),
      ).toEqual([])
    }
    await page.setViewportSize({ width, height: 840 })
    await page.goto('/')
    await expect(page.locator('.hero h2')).toBeVisible()
    await page.keyboard.press('Tab')
    expect(await page.locator(':focus').evaluate((el) => getComputedStyle(el).outlineStyle)).toBe(
      'solid',
    )
    for (const language of ['EN', 'RU']) {
      await page.getByRole('button', { name: language, exact: true }).click()
      await expect(page.locator('html')).toHaveAttribute('lang', language.toLowerCase())
      await expectNoHorizontalScroll(page)
    }
    await checkContrast()
    await page.getByText('Продолжить занятие').click()
    await expect(page.getByRole('heading', { name: 'Основной урок' })).toBeVisible()
    await checkContrast()
    const toggle = page.getByRole('button', { name: 'Память курса' })
    if (width < 960) await toggle.click()
    await expect(page.locator('.memory')).toBeVisible()
    await expectNoHorizontalScroll(page)
    await toggle.click()
    await expect(page.locator('.memory')).toBeHidden()
    await page.getByText('Разговорная практика').click()
    await expect(page.locator('.chat h2')).toHaveText('Разговорная практика')
    await expectNoHorizontalScroll(page)
  })
}

test('tablet opens a conversation from Today and resumes it in English after reload', async ({
  page,
}) => {
  await page.setViewportSize({ width: 768, height: 1024 })
  await page.goto('/')
  await page.getByRole('button', { name: 'EN', exact: true }).click()
  const grammar = page.getByRole('link', { name: /Grammar/ })
  await expect(grammar).toBeVisible()
  await expectNoHorizontalScroll(page)
  await grammar.click()
  await expect(page.locator('.chat h2')).toHaveText('Grammar')
  await expectNoHorizontalScroll(page)

  await page.getByRole('navigation').getByRole('link', { name: 'Today' }).click()
  const resume = page.getByRole('link', { name: 'Continue lesson' })
  await expect(resume).toBeVisible()
  await page.reload()
  await resume.click()
  await expect(page.locator('.chat h2')).toHaveText('Grammar')
  await expect(page.getByRole('textbox', { name: 'Write a message…' })).toBeEditable()
})

test('course cover persists on Today and Courses, with shortcuts to the right assignment', async ({
  page,
}) => {
  await page.goto('/')
  const title = await page.locator('.hero h2').innerText()
  const cover = page.getByRole('button', { name: 'Сменить обложку курса' })
  const image = () =>
    page.locator('.hero').evaluate((el) => getComputedStyle(el, '::before').backgroundImage)
  const original = await image()
  await cover.click()
  const changed = await image()
  expect(changed).not.toBe(original)
  await page.reload()
  expect(await image()).toBe(changed)
  await page.getByRole('link', { name: 'Все курсы' }).click()
  const course = page
    .locator('.courseCard')
    .filter({ has: page.getByRole('heading', { name: title, exact: true }) })
  await expect(course.locator('.coverArt')).toHaveCSS('background-image', changed)
  await course.getByRole('link', { name: 'Разговорная практика' }).click()
  await expect(page.locator('.chat h2')).toHaveText('Разговорная практика')
  await page.getByRole('link', { name: 'Сегодня' }).click()
  await expect(page.locator('.hero .eyebrow')).toContainText('Разговорная практика')
  await cover.click()
  expect(await image()).toBe(original)
})

test('task selection changes the book, only manual ticks fill the calendar', async ({ page }) => {
  await page.goto('/')
  const status = page.locator('.calendar [role=status]')
  const arc = page.locator('[aria-current=date] .arc')
  await expect(status).toContainText('0 из 3')
  await expect(arc).toHaveCount(0)
  await page.locator('.pick-task').filter({ hasText: 'Грамматика' }).click()
  await expect(page.locator('.hero .book.grammar')).toBeVisible()
  await expect(page.locator('.hero .primary')).toHaveAttribute('href', /\/grammar$/)
  await expect(arc).toHaveCount(0)
  const ticks = page.locator('.tick')
  for (let n = 1; n <= 3; n++) {
    await ticks.nth(n - 1).click()
    await expect(status).toContainText(n + ' из 3')
    expect(parseFloat((await arc.getAttribute('stroke-dasharray'))!)).toBeCloseTo((n * 100) / 3)
  }
  await ticks.last().click()
  await page.getByRole('button', { name: 'Тёмная тема' }).click()
  await page.reload()
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark')
  await expect(status).toContainText('2 из 3')
  await expect(ticks.last()).toHaveAttribute('aria-pressed', 'false')
  const result = await new AxeBuilder({ page }).withRules(['color-contrast']).analyze()
  expect(
    result.violations.flatMap((v) => v.nodes.map((n) => [n.target, n.failureSummary])),
  ).toEqual([])
  await page.getByRole('button', { name: 'Боковое меню' }).click()
  await expect(page.locator('nav')).toBeHidden()
  await page.getByRole('button', { name: 'Боковое меню' }).click()
  await expect(page.locator('nav')).toBeVisible()
  await page.locator('.hero .primary').click()
  await expect(page.locator('.chat h2')).toBeVisible()
  const chat = await new AxeBuilder({ page }).withRules(['color-contrast']).analyze()
  expect(chat.violations.flatMap((v) => v.nodes.map((n) => [n.target, n.failureSummary]))).toEqual(
    [],
  )
})

test('today uses local midnights and keeps checkmarks with the original course', async ({
  page,
}) => {
  await page.clock.install({
    time: new Date(await page.evaluate(() => new Date(2026, 0, 13, 23, 59, 30).toISOString())),
  })
  await page.goto('/')
  const status = page.locator('.calendar [role=status]')
  await page.locator('.tick').first().click()
  await expect(status).toContainText('1 из 3')
  await page.clock.fastForward(60000)
  await expect(status).toContainText('0 из 3')
  await expect(page.locator('.day .arc')).toHaveCount(1)
  await page.locator('.tick').first().click()
  await page.getByRole('navigation').getByText('Курсы').click()
  await page.getByRole('button', { name: 'Новый курс' }).click()
  const title = 'Английский для самостоятельных путешествий по Великобритании'
  await page.getByLabel('Название курса').fill(title)
  await page.getByRole('button', { name: 'Создать курс' }).click()
  await expect(page.locator('.chat h2')).toBeVisible()
  await page.getByRole('navigation').getByText('Сегодня').click()
  await expect(status).toContainText('0 из 3')
  await expect(page.locator('.day .arc')).toHaveCount(0)
  for (const width of [360, 768, 1051, 1440]) {
    await page.setViewportSize({ width, height: 850 })
    await expect(page.locator('.hero h2')).toHaveText(title)
    await expectNoHorizontalScroll(page)
    const brand = page.locator('.brand')
    expect(await brand.evaluate((el) => el.scrollWidth <= el.clientWidth + 1)).toBeTruthy()
  }
})

test('the open lesson uses wide screens and fits a phone after resizing', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto('/')
  await page.getByText('Продолжить занятие').click()
  const chat = page.getByRole('log')
  await expect(chat).toBeVisible()
  for (const [width, height, minimum] of [[1440, 900, 560], [1920, 1200, 880]]) {
    await page.setViewportSize({ width, height })
    await expect(page.locator('.threads')).toBeVisible()
    await expect(page.locator('.memory')).toBeVisible()
    expect(await chat.evaluate(el => el.clientWidth)).toBeGreaterThanOrEqual(minimum)
    const bottom = await page.locator('.workspace').evaluate(el => el.getBoundingClientRect().bottom)
    expect(height - bottom).toBeGreaterThanOrEqual(0)
    expect(height - bottom).toBeLessThanOrEqual(48)
    await expectNoHorizontalScroll(page)
  }
  await page.setViewportSize({ width: 360, height: 800 })
  await expect(page.locator('.memory')).toBeHidden()
  await expect(chat).toBeVisible()
  await expectNoHorizontalScroll(page)
})
