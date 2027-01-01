import { authorization } from './session'

export type Course = { id: string; title: string; studyLanguage: 'en'; explanationLanguage: 'ru' | 'en' }
export const kinds = ['lesson', 'grammar', 'speaking'] as const
export type Kind = (typeof kinds)[number]
export type Conversation = { id: string; kind: Kind; lastTask: string | null; taskImportId?: string | null }
export type EvidenceItem = {
  sourceId: string
  position: number
  role: 'user' | 'assistant'
  kind: string
  quote: string
}
export type MethodSource = EvidenceItem & { importId: string }
export type Profile = { method: string; note: string; sources: MethodSource[] }
export type Message = {
  id: string
  role: 'user' | 'demo'
  text: string
  clientMessageId: string | null
  createdAt: string
}
export type Page = { items: Message[]; nextBefore: string | null }

// The first read may wake the free Render instance. Writes keep their shorter
// deadline and are never replayed by this transport.
export function requestCoursesForSession(): Promise<Course[]> {
  return send<Course[]>('courses', 'GET', undefined, undefined, 70_000)
}

export function request<T>(
  path: string,
  method = 'GET',
  body?: unknown,
  signal?: AbortSignal,
): Promise<T> {
  return send<T>(path, method, body, signal, 15_000)
}

export function downloadBackup(id: string, signal: AbortSignal) {
  return send<Blob>('courses/' + id + '/backup', 'GET', undefined, signal, 70_000, 'blob')
}

export type BackupReport = {
  title: string; conversations: number; messages: number; importedMessages: number
  marks: number; words: number; mistakes: number; cards: number; reviews: number; batches: number
}

export function checkBackup(file: Blob, signal: AbortSignal) {
  return send<BackupReport>('courses/backup/check', 'POST', file, signal, 70_000)
}

async function send<T>(
  path: string,
  method: string,
  body: unknown,
  signal: AbortSignal | undefined,
  timeoutMs: number,
  format: 'json' | 'blob' = 'json',
): Promise<T> {
  const timeout = AbortSignal.timeout(timeoutMs)
  try {
    const auth = authorization()
    const signals = [timeout]
    if (signal) signals.push(signal)
    if (auth.signal) signals.push(auth.signal)
    const response = await fetch('/api/' + path, {
      method,
      signal: AbortSignal.any(signals),
      redirect: 'error',
      cache: 'no-store',
      headers: {
        ...(auth.token ? { Authorization: 'Bearer ' + auth.token } : {}),
        'Accept-Language': document.documentElement.lang,
        ...(body ? { 'Content-Type': 'application/json' } : {}),
      },
      body: body instanceof Blob ? body : JSON.stringify(body),
    })
    if (response.status === 401 || response.status === 403) auth.reject()
    if (!response.ok) {
      const codes: Record<number, string> = { 400: 'invalid', 404: 'missing', 409: 'conflict' }
      if (format === 'blob' || body instanceof Blob) codes[413] = 'backupLarge'
      throw new Error(codes[response.status] || 'unavailable')
    }
    const result = response.status === 204 ? undefined : format === 'blob' ? await response.blob() : await response.json()
    auth.signal?.throwIfAborted()
    return result as T
  } catch (error) {
    if (error instanceof Error && ['invalid', 'missing', 'conflict', 'backupLarge'].includes(error.message)) throw error
    throw new Error('unavailable')
  }
}
