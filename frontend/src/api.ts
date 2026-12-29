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

export async function request<T>(
  path: string,
  method = 'GET',
  body?: unknown,
  signal?: AbortSignal,
): Promise<T> {
  const timeout = AbortSignal.timeout(15000)
  try {
    const response = await fetch('/api/' + path, {
      method,
      signal: signal ? AbortSignal.any([signal, timeout]) : timeout,
      headers: {
        'Accept-Language': document.documentElement.lang,
        ...(body ? { 'Content-Type': 'application/json' } : {}),
      },
      body: JSON.stringify(body),
    })
    if (!response.ok) {
      const codes: Record<number, string> = { 400: 'invalid', 404: 'missing', 409: 'conflict' }
      throw new Error(codes[response.status] || 'unavailable')
    }
    return response.status === 204 ? (undefined as T) : await response.json()
  } catch (error) {
    if (error instanceof Error && ['invalid', 'missing', 'conflict'].includes(error.message)) throw error
    throw new Error('unavailable')
  }
}
