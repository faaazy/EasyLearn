import '@testing-library/jest-dom/vitest'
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

  render(<SaveBranch data={data} />)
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
  render(<SaveBranch data={{
    id: 'chat', title: '', index: 0, date: null, active: 'end', branch: 'end',
    branches: [], warnings: [], messages: [message, { ...message, text: 'Revised' }],
  }} />)
  expect(screen.getByRole('alert')).toHaveTextContent('повторяющиеся идентификаторы')
  expect(screen.queryByRole('button')).not.toBeInTheDocument()
  expect(fetch).not.toHaveBeenCalled()
})
