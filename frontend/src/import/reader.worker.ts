import { matches, preview, type Chat } from './parse'
import { readExport } from './read'

export type Request =
  | { type: 'load'; files: File[] }
  | { type: 'search'; query: string }
  | { type: 'select'; index: number; branch?: string }

export type Summary = Pick<Chat, 'title' | 'date'> & { index: number }
export type Selection = Summary &
  Pick<Chat, 'id' | 'branches' | 'active'> &
  ReturnType<typeof preview> & { branch: string }
export type Reply =
  | { type: 'ready'; list: Summary[] }
  | { type: 'results'; query: string; indices: number[] }
  | { type: 'preview'; selected: Selection }
  | { type: 'error'; reason: 'schema' | 'limit' | 'archive' | 'noFiles' | 'json' }

let chats: Chat[] = []
const reply = (data: Reply) => self.postMessage(data)
const summary = ({ title, date }: Chat, index: number): Summary => ({ title, date, index })

self.onmessage = async ({ data }: MessageEvent<Request>) => {
  try {
    if (data.type === 'load') {
      chats = await readExport(data.files)
      reply({ type: 'ready', list: chats.map(summary) })
    } else if (data.type === 'search') {
      const indices: number[] = []
      chats.forEach((chat, i) => {
        if (matches(chat, data.query)) indices.push(i)
      })
      reply({ type: 'results', query: data.query, indices })
    } else {
      const chat = chats[data.index]
      const branch = data.branch ?? chat.active ?? ''
      reply({
        type: 'preview',
        selected: {
          ...summary(chat, data.index),
          id: chat.id,
          active: chat.active,
          branches: chat.branches,
          branch,
          ...preview(chat, branch),
        },
      })
    }
  } catch (error) {
    const message = error instanceof Error ? error.message : ''
    const reason =
      error instanceof SyntaxError
        ? 'json'
        : message === 'limit' || message === 'schema' || message === 'noFiles'
          ? message
          : 'archive'
    reply({ type: 'error', reason })
  }
}
