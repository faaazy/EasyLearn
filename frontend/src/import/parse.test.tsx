import { expect, test } from 'vitest'
import sample from '../../fixtures/hotel-demo.json'
import { matches, parseExport, preview } from './parse'

function parse(value: unknown) {
  return parseExport(value, { remaining: 50_000 })
}

function node(parent: string | null, ...parts: unknown[]) {
  return { parent, message: { author: { role: 'user' }, content: { content_type: 'text', parts } } }
}

test('recovers the current branch in parent order, without the edited answer or second chat', () => {
  const [hotel, train] = parse(sample)
  expect(hotel).toMatchObject({ id: 'hotel-demo', active: 'task', date: 1768824300000 })
  expect(hotel.branches.map((b) => b.id)).toEqual(['task', 'archive'])
  const { messages, warnings } = preview(hotel, hotel.active!)
  expect(warnings).toEqual([])
  expect(messages.map((m) => [m.id, m.role])).toEqual([
    ['intro', 'user'],
    ['greeting', 'assistant'],
    ['reply', 'user'],
    ['task', 'assistant'],
  ])
  expect(preview(hotel, 'archive').messages.map((m) => m.id)).toEqual([
    'intro',
    'greeting',
    'reply',
    'archive',
  ])
  expect(preview(train, train.active!).messages.map((m) => m.id)).toEqual(['question', 'answer'])
  expect(matches(hotel, '  ОТЕЛЬ ')).toBe(true)
  expect(matches(hotel, 'Breakfast voucher')).toBe(true)
  expect(matches(hotel, 'Oxford')).toBe(false)
})

test('offers ambiguous leaves and respects a current node before the fork', () => {
  const mapping = { b: node('a', 'B'), c: node('a', 'C'), a: node(null, 'A') }
  const raw = { conversation_id: 'chat', mapping, create_time: 123 }
  const [chat] = parse(raw)
  expect(chat).toMatchObject({ active: null, id: 'chat', date: 123000 })
  expect(chat.branches).toEqual([
    { id: 'b', label: 'B' },
    { id: 'c', label: 'C' },
  ])
  expect(preview(chat, '')).toEqual({ messages: [], warnings: [] })
  expect(preview(chat, 'c').messages.map((m) => m.text)).toEqual(['A', 'C'])
  const [earlier] = parse({ ...raw, current_node: 'a' })
  expect(earlier.active).toBe('a')
  expect(preview(earlier, earlier.active!).messages.map((m) => m.text)).toEqual(['A'])
})

test('never substitutes an unrelated leaf for a missing current node or parent', () => {
  const [lost] = parse({ id: 'chat', current_node: 'missing', mapping: { a: node(null, 'A') } })
  expect(lost.active).toBeNull()
  expect(preview(lost, '')).toEqual({ messages: [], warnings: ['broken'] })
  const mapping = { a: node(null, 'A'), b: node('missing', 'B') }
  const [chat] = parse({ id: 'chat', current_node: 'b', mapping })
  expect(preview(chat, 'b')).toEqual({
    messages: [{ id: 'b', role: 'user', text: 'B' }],
    warnings: ['broken'],
  })
  expect(preview(chat, 'a').warnings).toEqual([])
})

test('stops at a repeated parent and reports cycles even without a leaf', () => {
  const mapping = { a: node('b', 'A'), b: node('a', 'B') }
  const [chat] = parse({ id: 'chat', current_node: 'b', mapping })
  const selection = preview(chat, 'b')
  expect(selection.warnings).toEqual(['broken'])
  expect(selection.messages.map((m) => m.id)).toEqual(['a', 'b'])
  const [noLeaf] = parse({ id: 'chat', mapping })
  expect(preview(noLeaf, '')).toEqual({ messages: [], warnings: ['broken'] })
})

test('keeps message IDs, roles and text, warning only about media on the selected path', () => {
  const mapping = {
    a: {
      parent: null,
      message: {
        id: 'source',
        author: { role: 'tool' },
        metadata: { attachments: [{ name: 'screenshot' }] },
        content: {
          content_type: 'multimodal_text',
          parts: [
            'Question',
            { content_type: 'audio_asset_pointer', asset_pointer: 'private' },
            { content_type: 'audio_transcription', text: 'Transcript' },
            { content_type: 'image_asset_pointer' },
          ],
        },
      },
    },
    b: node('a', '  ', { content_type: 'unrecognized' }),
    c: node('a', 'C'),
  }
  const [chat] = parse({ id: 'chat', mapping })
  const selection = preview(chat, 'b')
  expect(selection.messages).toEqual([{ id: 'source', role: 'tool', text: 'Question\nTranscript' }])
  expect(selection.warnings.sort()).toEqual(['attachment', 'audio', 'empty', 'unknown'])
  expect(preview(chat, 'c').warnings.sort()).toEqual(['attachment', 'audio'])
  expect(matches(chat, 'private')).toBe(false)
})

test('reports missing text without generating messages', () => {
  const [chat] = parse({ id: 'chat', mapping: { root: { parent: null, message: null } } })
  expect(preview(chat, chat.active!)).toEqual({ messages: [], warnings: ['empty'] })
  const [blank] = parse({ id: 'chat', mapping: { a: node(null, '   ') } })
  expect(preview(blank, blank.active!)).toEqual({ messages: [], warnings: ['empty'] })
})

test('preserves unfamiliar roles and reports unavailable ancestors', () => {
  const mapping = {
    inaccessible: null,
    a: {
      parent: 'inaccessible',
      message: {
        author: { role: 'reviewer' },
        content: { content_type: 'code', text: '1 + 1' },
      },
    },
  }
  const [chat] = parse({ id: 'chat', mapping })
  const selection = preview(chat, chat.active!)
  expect(selection.messages).toEqual([{ id: 'a', role: 'reviewer', text: '1 + 1' }])
  expect(selection.warnings.sort()).toEqual(['broken', 'unknown'])
})

test('rejects unknown schemas and counts both chats and nodes across files', () => {
  for (const invalid of [
    null,
    [],
    {},
    { id: 'chat', mapping: [] },
    { mapping: {} },
    [sample[0], {}],
  ]) {
    expect(() => parse(invalid)).toThrow('schema')
  }
  const budget = { remaining: 11 }
  parseExport(sample[0], budget)
  expect(budget.remaining).toBe(4)
  parseExport(sample[1], budget)
  expect(budget.remaining).toBe(0)
  expect(() => parseExport(sample, budget)).toThrow('limit')
  expect(() => parseExport(sample, { remaining: 10 })).toThrow('limit')
})

test('walks deep paths iteratively', () => {
  const mapping: Record<string, unknown> = {}
  for (let i = 0; i < 15_000; i++) mapping[i] = node(i ? String(i - 1) : null, String(i))
  const [chat] = parse({ id: 'chat', mapping })
  expect(chat.active).toBe('14999')
  expect(preview(chat, chat.active!).messages).toHaveLength(15_000)
})
