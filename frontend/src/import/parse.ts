export type Entry = { id: string; role: string; text: string }
export type Warning = 'attachment' | 'audio' | 'unknown' | 'empty' | 'broken'
type Node = { parent: string | null; entry?: Entry; warnings: Warning[] }
export type Chat = {
  id: string
  title: string
  date: number | null
  branches: { id: string; label: string }[]
  active: string | null
  nodes: Map<string, Node>
  broken: boolean
}

function record(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function string(value: unknown) {
  return typeof value === 'string' && value.trim() ? value : ''
}

function timestamp(seconds: unknown) {
  if (typeof seconds !== 'number') return null
  const ms = new Date(seconds * 1000).getTime()
  return Number.isFinite(ms) ? ms : null
}

function media(type: string): Warning {
  if (/audio|voice/.test(type)) return 'audio'
  if (/image|file|video|attachment/.test(type)) return 'attachment'
  return 'unknown'
}

function readText(content: unknown, warnings: Set<Warning>): string {
  if (!record(content)) {
    warnings.add('unknown')
    return ''
  }
  const type = string(content.content_type)
  if (type && !['text', 'multimodal_text', 'code'].includes(type)) warnings.add(media(type))
  if (!Array.isArray(content.parts)) {
    if (content.parts != null || !type) warnings.add('unknown')
    return ['text', 'code', 'audio_transcription'].includes(type) ? string(content.text) : ''
  }

  const parts: string[] = []
  for (const part of content.parts) {
    if (typeof part === 'string') {
      parts.push(part)
    } else if (record(part)) {
      const kind = string(part.content_type)
      if (kind !== 'text') warnings.add(media(kind))
      if (kind === 'text' || kind === 'audio_transcription') {
        const text = string(part.text)
        if (text) parts.push(text)
        else warnings.add('empty')
      }
    } else {
      warnings.add('unknown')
    }
  }
  return parts.join('\n')
}

function readNode(id: string, value: unknown): Node {
  if (!record(value)) return { parent: null, warnings: ['broken'] }
  const parent = string(value.parent) || null
  const warnings = new Set<Warning>()
  if (!parent && value.parent !== null) warnings.add('broken')
  const message = value.message
  // The export normally starts with a structural root that has no message.
  if (message === null) return { parent, warnings: [...warnings] }
  if (!record(message)) return { parent, warnings: [...warnings, 'unknown'] }

  const role = record(message.author) ? string(message.author.role) : ''
  if (!['user', 'assistant', 'tool', 'system', 'developer'].includes(role)) warnings.add('unknown')
  if (record(message.metadata)) {
    const files = message.metadata.attachments
    if (Array.isArray(files) && files.length) warnings.add('attachment')
    if (message.metadata.voice_mode_message) warnings.add('audio')
  }

  const text = readText(message.content, warnings)
  if (!text.trim()) {
    warnings.add('empty')
    return { parent, warnings: [...warnings] }
  }
  const entry = { id: string(message.id) || id, role: role || 'unknown', text }
  return { parent, entry, warnings: [...warnings] }
}

export function parseExport(value: unknown, budget: { remaining: number }): Chat[] {
  const chats = Array.isArray(value) ? value : [value]
  if (!chats.length) throw new Error('schema')
  if (chats.length > budget.remaining) throw new Error('limit')
  budget.remaining -= chats.length

  return chats.map((raw: unknown) => {
    if (!record(raw) || !record(raw.mapping)) throw new Error('schema')
    const id = string(raw.id) || string(raw.conversation_id)
    if (!id) throw new Error('schema')
    const keys = Object.keys(raw.mapping)
    if (keys.length > budget.remaining) throw new Error('limit')
    budget.remaining -= keys.length
    const nodes = new Map<string, Node>()
    const parents = new Set<string>()
    for (const key of keys) {
      if (!key.trim()) throw new Error('schema')
      const node = readNode(key, raw.mapping[key])
      nodes.set(key, node)
      if (node.parent) parents.add(node.parent)
    }

    // A selected node can be an ancestor of a later edit. Keep it selectable as-is.
    const current = string(raw.current_node)
    const branches = keys
      .filter((key) => !parents.has(key) || key === current)
      .map((key) => ({ id: key, label: (nodes.get(key)?.entry?.text.trim() || key).slice(0, 80) }))
    let active = nodes.has(current) ? current : null
    if (raw.current_node == null && branches.length === 1) active = branches[0].id
    return {
      id,
      title: string(raw.title),
      date: timestamp(raw.update_time) ?? timestamp(raw.create_time),
      active,
      branches,
      nodes,
      broken: (raw.current_node != null && !active) || (nodes.size > 0 && !branches.length),
    }
  })
}

export function preview(chat: Chat, branch: string): { messages: Entry[]; warnings: Warning[] } {
  const messages: Entry[] = []
  const warnings = new Set<Warning>()
  if (chat.broken) warnings.add('broken')
  if (!chat.nodes.size) warnings.add('empty')
  const seen = new Set<string>()
  let id: string | null = branch
  while (id) {
    const node = chat.nodes.get(id)
    if (!node || seen.has(id)) {
      warnings.add('broken')
      break
    }
    seen.add(id)
    for (const warning of node.warnings) warnings.add(warning)
    if (node.entry) messages.push(node.entry)
    id = node.parent
  }
  if (branch && !messages.length) warnings.add('empty')
  return { messages: messages.reverse(), warnings: [...warnings] }
}

export function matches(chat: Chat, query: string): boolean {
  const term = query.trim().toLowerCase()
  if (chat.title.toLowerCase().includes(term)) return true
  for (const node of chat.nodes.values()) {
    if (node.entry?.text.toLowerCase().includes(term)) return true
  }
  return false
}
