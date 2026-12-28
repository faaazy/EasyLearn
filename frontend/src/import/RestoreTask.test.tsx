import '@testing-library/jest-dom/vitest'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, expect, test, vi } from 'vitest'
import '../i18n'
import RestoreTask from './RestoreTask'

afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
})

async function review(text: string | null) {
  const fetch = vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(Response.json({
    courseId: 'course', version: 'v1', currentTask: null,
    source: text ? { id: 'm', role: 'assistant', text } : null,
  }))
  render(
    <QueryClientProvider client={new QueryClient()}>
      <RestoreTask importId="example" />
    </QueryClientProvider>,
  )
  expect(fetch).not.toHaveBeenCalled()
  await userEvent.click(screen.getByText('Восстановить задание'))
  return fetch
}

test('no assistant reply means no suggested or invented task', async () => {
  const fetch = await review(null)
  expect(await screen.findByText(/нет текстового ответа ChatGPT/)).toBeVisible()
  expect(screen.queryByRole('textbox')).toBeNull()
  await userEvent.click(screen.getByText('Отмена'))
  expect(fetch).toHaveBeenCalledTimes(1)
})

test('long sources remain intact while the learner shortens the proposed task', async () => {
  const original = 'a'.repeat(4001)
  const fetch = await review(original)
  const input = await screen.findByLabelText('Задание для урока')
  const apply = screen.getByText('Применить и открыть урок')
  expect(input).toHaveValue(original)
  expect(apply).toBeDisabled()
  await userEvent.clear(input)
  await userEvent.type(input, 'Try again')
  expect(apply).toBeEnabled()
  await userEvent.click(screen.getByText('Источник в сохранённой ветке'))
  expect(screen.getByText(original, { selector: 'p' })).toBeVisible()
  await userEvent.click(screen.getByText('Отмена'))
  expect(fetch).toHaveBeenCalledTimes(1)
})
