import AxeBuilder from '@axe-core/playwright'
import { expect, test } from '@playwright/test'

for (const width of [360, 1280]) {
  test('dashboard and lesson at ' + width, async ({ page }) => {
    const checkContrast = async () => {
      const result = await new AxeBuilder({ page }).withRules(['color-contrast']).analyze()
      expect(result.violations.flatMap((v) => v.nodes.map((n) => [n.target, n.failureSummary]))).toEqual(
        [],
      )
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
      expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(width)
    }
    await checkContrast()
    await page.getByText('Продолжить занятие').click()
    await expect(page.getByRole('heading', { name: 'Основной урок' })).toBeVisible()
    await checkContrast()
    const toggle = page.getByRole('button', { name: 'Память курса' })
    if (width < 960) await toggle.click()
    await expect(page.locator('.memory')).toBeVisible()
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(width)
    await toggle.click()
    await expect(page.locator('.memory')).toBeHidden()
    await page.getByText('Разговорная практика').click()
    await expect(page.locator('.chat h2')).toHaveText('Разговорная практика')
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(width)
  })
}
