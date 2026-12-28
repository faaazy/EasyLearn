import '@testing-library/jest-dom/vitest'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, expect, test, vi } from 'vitest'
import '../i18n'
import SaveBranch from './SaveBranch'
import type { Selection } from './reader.worker'

afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
})

function renderBranch(data: Selection) {
  const client = new QueryClient()
  render(
    <QueryClientProvider client={client}>
      <SaveBranch data={data} />
    </QueryClientProvider>,
  )
  return client
}

test('asks permission, skips service messages and retries only the unconfirmed batch', async () => {
  const messages = Array.from({ length: 51 }, (_, n) => ({
    id: String(n), role: n % 2 ? 'user' : 'assistant', text: 'Example ' + n,
  }))
  const data: Selection = {
    id: 'chat', title: 'Private title', index: 0, date: null, active: 'end', branch: 'end',
    branches: [], warnings: ['attachment'],
    messages: [{ id: 'hidden', role: 'system', text: 'Do not send' }, ...messages],
  }
  const reply = (nextOffset: number) => Response.json({ id: 'demo', nextOffset })
  const fetch = vi.spyOn(globalThis, 'fetch')
    .mockResolvedValueOnce(Response.json([{ id: 'a', title: 'A' }, { id: 'b', title: 'B' }]))
    .mockResolvedValueOnce(reply(50))
    .mockResolvedValueOnce(reply(50))
    .mockRejectedValueOnce(new Error('offline'))
    .mockResolvedValueOnce(reply(51))

  renderBranch(data)
  expect(fetch).not.toHaveBeenCalled()
  await userEvent.click(screen.getByText('Сохранить в курс'))
  await userEvent.selectOptions(await screen.findByRole('combobox'), 'b')
  const confirm = screen.getByText('Подтвердить сохранение')
  expect(confirm).toBeDisabled()
  await userEvent.click(screen.getByRole('checkbox'))
  expect(fetch).toHaveBeenCalledTimes(1)
  await userEvent.click(confirm)
  expect(await screen.findByRole('status')).toHaveTextContent('50 из 51')
  await userEvent.click(await screen.findByText('Повторить'))
  expect(await screen.findByText('Ветка сохранена в курсе «B».')).toBeVisible()

  const requests = fetch.mock.calls.map(([url, init]) => [
    url, init?.method, init?.body && JSON.parse(String(init.body)),
  ])
  const batch = '/api/imports/demo/batches'
  expect(requests).toEqual([
    ['/api/courses', 'GET', undefined],
    ['/api/courses/b/imports', 'POST', {
      externalChatId: 'chat', branchId: 'end', total: 51, incomplete: true, confirmedIncomplete: true,
    }],
    [batch, 'POST', { offset: 0, messages: messages.slice(0, 50) }],
    [batch, 'POST', { offset: 50, messages: messages.slice(50) }],
    [batch, 'POST', { offset: 50, messages: messages.slice(50) }],
  ])
})

test('rejects duplicate source IDs before starting a partial import', () => {
  const fetch = vi.spyOn(globalThis, 'fetch')
  const message = { id: 'm', role: 'user', text: 'Example' }
  renderBranch({
    id: 'chat', title: '', index: 0, date: null, active: 'end', branch: 'end',
    branches: [], warnings: [], messages: [message, { ...message, text: 'Revised' }],
  })
  expect(screen.getByRole('alert')).toHaveTextContent('повторяющиеся идентификаторы')
  expect(screen.queryByRole('button')).not.toBeInTheDocument()
  expect(fetch).not.toHaveBeenCalled()
})

const example: Selection = {
  id: 'chat', title: 'Hotel', index: 0, date: null, active: 'end', branch: 'end',
  branches: [], warnings: [], messages: [{ id: 'm', role: 'assistant', text: 'Example' }],
}

test('with no courses, suggests a short title and allows cancelling without writes', async () => {
  const fetch = vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(Response.json([]))
  renderBranch({ ...example, title: 'a'.repeat(119) + '😀 extra' })
  await userEvent.click(screen.getByText('Сохранить в курс'))
  const title = await screen.findByRole('textbox', { name: 'Название курса' })
  expect(title).toHaveValue('a'.repeat(119))
  expect(title).toHaveAttribute('maxlength', '120')
  expect(screen.getByLabelText('Изучаемый язык')).toHaveValue('en')
  expect(screen.getByLabelText('Язык объяснений')).toHaveValue('ru')
  await userEvent.clear(title)
  await userEvent.type(title, '  ')
  expect(screen.getByText('Подтвердить сохранение')).toBeDisabled()
  await userEvent.click(screen.getByText('Отмена'))
  expect(screen.queryByRole('textbox')).not.toBeInTheDocument()
  expect(fetch).toHaveBeenCalledTimes(1)
  expect(fetch.mock.calls[0][1]?.method).toBe('GET')
})

test('retries course creation with the same ID and continues in the created course', async () => {
  const course = { id: 'b', title: 'Travel', studyLanguage: 'en', explanationLanguage: 'en' }
  const fetch = vi.spyOn(globalThis, 'fetch')
    .mockResolvedValueOnce(Response.json([{ id: 'a', title: 'Old' }]))
    .mockRejectedValueOnce(new Error('lost response'))
    .mockResolvedValueOnce(Response.json(course))
    .mockRejectedValueOnce(new Error('offline'))
    .mockResolvedValueOnce(Response.json({ id: 'demo', nextOffset: 0 }))
    .mockResolvedValueOnce(Response.json({ id: 'demo', nextOffset: 1 }))
  const client = renderBranch(example)
  expect(fetch).not.toHaveBeenCalled()
  await userEvent.click(screen.getByText('Сохранить в курс'))
  const target = await screen.findByLabelText('Курс')
  expect(target).toHaveValue('a')
  await userEvent.selectOptions(target, 'Создать новый курс')
  const title = screen.getByLabelText('Название курса')
  expect(title).toHaveValue('Hotel')
  await userEvent.clear(title)
  await userEvent.type(title, 'Travel')
  await userEvent.selectOptions(screen.getByLabelText('Язык объяснений'), 'en')
  expect(fetch).toHaveBeenCalledTimes(1)
  await userEvent.click(screen.getByText('Подтвердить сохранение'))
  expect(title).toBeDisabled()
  await userEvent.click(await screen.findByText('Повторить'))
  expect(await screen.findByText(/Курс «Travel» уже создан/)).toBeVisible()
  expect(client.getQueryData(['courses'])).toEqual([course, { id: 'a', title: 'Old' }])
  await userEvent.click(screen.getByText('Повторить'))
  expect(await screen.findByText('Ветка сохранена в курсе «Travel».')).toBeVisible()
  expect(fetch.mock.calls.map(([url]) => url)).toEqual([
    '/api/courses', '/api/courses', '/api/courses',
    '/api/courses/b/imports', '/api/courses/b/imports', '/api/imports/demo/batches',
  ])
  expect(fetch.mock.calls[1][1]?.body).toBe(fetch.mock.calls[2][1]?.body)
  expect(JSON.parse(String(fetch.mock.calls[1][1]?.body))).toEqual({
    title: 'Travel', studyLanguage: 'en', explanationLanguage: 'en',
    clientRequestId: expect.stringMatching(/^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i),
  })
})
