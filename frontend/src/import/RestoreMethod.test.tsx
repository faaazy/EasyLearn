import '@testing-library/jest-dom/vitest'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, expect, test, vi } from 'vitest'
import '../i18n'
import RestoreMethod from './RestoreMethod'

afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
})

const sample = {
  courseId: 'course', courseTitle: 'Travel', method: 'Original method',
  trial: 'Hello!\nHow can I help?', version: 'v1',
}
const path = '/api/imports/example/method'
const profile = ['courses/course/profile']
const button = (name: string) => screen.getByRole('button', { name })
const radio = (name: string) => screen.getByRole('radio', { name })

async function open(method = sample.method) {
  const fetch = vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(Response.json({ ...sample, method }))
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  client.setQueryData(profile, { method, note: 'Keep this note' })
  render(
    <QueryClientProvider client={client}>
      <RestoreMethod importId="example" />
    </QueryClientProvider>,
  )
  expect(fetch).not.toHaveBeenCalled()
  await userEvent.click(button('Перенести методику'))
  const input = await screen.findByLabelText('Инструкция преподавателя')
  expect(input).toHaveValue('')
  expect(fetch).toHaveBeenCalledWith(path, expect.objectContaining({ method: 'GET' }))
  return { fetch, client, input }
}

test('retains the entire pasted text, validates length and cancels without writing', async () => {
  const { fetch, input } = await open()
  expect(screen.getByText(sample.method)).toBeVisible()
  const preview = button('Предпросмотр')
  const change = (value: string) => fireEvent.change(input, { target: { value } })
  change('   ')
  expect(preview).toBeDisabled()
  change('a'.repeat(2001))
  expect(input).toHaveValue('a'.repeat(2001))
  expect(screen.getByRole('alert')).toHaveTextContent('Сократите')
  expect(preview).toBeDisabled()
  change('a'.repeat(2000))
  await userEvent.click(preview)
  expect(button('Заменить методику')).toBeDisabled()
  await userEvent.click(radio('Соответствует'))
  await userEvent.click(button('Изменить инструкцию'))
  expect(screen.getByRole('textbox')).toHaveValue('a'.repeat(2000))
  await userEvent.click(button('Предпросмотр'))
  expect(button('Заменить методику')).toBeDisabled()
  await userEvent.click(button('Отмена'))
  expect(button('Перенести методику')).toBeVisible()
  expect(fetch).toHaveBeenCalledTimes(1)
})

test('keeps ratings local and sends only the reviewed method after explicit consent', async () => {
  const { fetch, input, client } = await open('')
  fetch.mockResolvedValueOnce(new Response(null, { status: 204 }))
  await userEvent.type(input, '  Ask for directions.  ')
  await userEvent.click(button('Предпросмотр'))
  expect(screen.getByText('Ask for directions.')).toBeVisible()
  const trial = screen.getByRole('region', { name: 'Пробный урок' })
  expect(trial.querySelector('p')?.textContent).toBe(sample.trial)
  const save = button('Сохранить методику')
  expect(save).toBeDisabled()
  for (const rating of ['Не соответствует', 'Нельзя оценить']) {
    await userEvent.click(radio(rating))
    expect(save).toBeDisabled()
    await userEvent.click(screen.getByRole('checkbox'))
    expect(save).toBeEnabled()
  }
  expect(fetch).toHaveBeenCalledTimes(1)
  await userEvent.click(save)
  expect(await screen.findByRole('status')).toHaveTextContent('Методика сохранена в курсе «Travel».')
  expect(fetch).toHaveBeenCalledTimes(2)
  expect(fetch).toHaveBeenLastCalledWith(path, expect.objectContaining({
    method: 'POST',
    body: JSON.stringify({ method: 'Ask for directions.', version: 'v1', confirmed: true }),
  }))
  expect(client.getQueryState(profile)?.isInvalidated).toBe(true)
})

test('stale reviews require an explicit reload and fresh rating without losing the draft', async () => {
  const { fetch, input } = await open()
  fetch.mockResolvedValueOnce(new Response(null, { status: 409 }))
    .mockResolvedValueOnce(Response.json({ ...sample, method: 'Updated elsewhere', version: 'v2' }))
    .mockResolvedValueOnce(new Response(null, { status: 204 }))
  await userEvent.type(input, 'Speak slowly.')
  await userEvent.click(button('Предпросмотр'))
  await userEvent.click(radio('Соответствует'))
  await userEvent.click(button('Заменить методику'))
  expect(await screen.findByRole('alert')).toHaveTextContent('Данные курса изменились')
  expect(button('Заменить методику')).toBeDisabled()
  expect(fetch).toHaveBeenCalledTimes(2)
  await userEvent.click(button('Загрузить текущую методику'))
  expect(await screen.findByText('Updated elsewhere')).toBeVisible()
  expect(screen.getByRole('textbox')).toHaveValue('Speak slowly.')
  await userEvent.click(button('Предпросмотр'))
  expect(button('Заменить методику')).toBeDisabled()
  await userEvent.click(radio('Соответствует'))
  await userEvent.click(button('Заменить методику'))
  await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Методика сохранена'))
  expect(JSON.parse(String(fetch.mock.calls[3][1]?.body))).toEqual({
    method: 'Speak slowly.', version: 'v2', confirmed: true,
  })
})
