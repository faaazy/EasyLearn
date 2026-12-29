import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useReducer } from 'react'
import { request, type Kind } from './api'
import { authorization, secured } from './session'

type Recent = { courseId: string; kind: Kind }
type Cover = { courseId: string; cover: 'lake' | 'london' }
type Mark = Recent & { day: string }
type Snapshot = { version: number; recent: Recent | null; covers: Cover[]; marks: Mark[] }
type Change =
  | ({ type: 'recent' } & Recent)
  | ({ type: 'cover' } & Cover)
  | ({ type: 'mark'; done: boolean } & Mark)

// Keep the original, unpadded date keys for existing demo calendars.
function markKey({ courseId, day, kind }: Mark) {
  return 'done/' + courseId + '/' + day.split('-').map(Number).join('-') + '/' + kind
}

function saveDemo(change: Change) {
  if (change.type === 'recent') localStorage.setItem('recent', change.courseId + '/' + change.kind)
  else if (change.type === 'cover') localStorage.setItem('cover/' + change.courseId, change.cover)
  else if (change.done) localStorage.setItem(markKey(change), '1')
  else localStorage.removeItem(markKey(change))
}

const queryKey = ['activity']
export type Activity = ReturnType<typeof useActivity>

export function useActivity(enabled: boolean) {
  const client = useQueryClient()
  const [, refresh] = useReducer((n) => n + 1, 0)
  const query = useQuery({
    queryKey,
    enabled: secured && enabled,
    refetchOnWindowFocus: true,
    queryFn: ({ signal }) => request<Snapshot>('activity', 'GET', undefined, signal),
  })
  const { data } = query
  const save = useMutation({
    scope: { id: 'activity' },
    mutationFn: ({ change, signal }: { change: Change; signal?: AbortSignal }) => {
      signal?.throwIfAborted()
      const body = change.type === 'recent' ? change : { ...change, version: data?.version }
      return request<Snapshot>('activity', 'PATCH', body, signal)
    },
    async onSuccess(snapshot) {
      await client.cancelQueries({ queryKey })
      client.setQueryData(queryKey, snapshot)
    },
    onError: () => client.invalidateQueries({ queryKey }),
  })
  const [id, branch] = secured ? [] : (localStorage.getItem('recent') || '').split('/')
  return {
    query,
    save,
    recent: secured ? data?.recent : { courseId: id, kind: branch },
    coverFor(courseId: string) {
      const value = secured
        ? data?.covers.find((c) => c.courseId === courseId)?.cover
        : localStorage.getItem('cover/' + courseId)
      return value === 'lake' ? 'lake' : 'london'
    },
    done(mark: Mark) {
      return secured
        ? !!data?.marks.some((m) =>
            m.courseId === mark.courseId && m.day === mark.day && m.kind === mark.kind)
        : localStorage.getItem(markKey(mark)) === '1'
    },
    change(change: Change) {
      if (secured) save.mutate({ change, signal: authorization().signal })
      else {
        saveDemo(change)
        refresh()
      }
    },
  }
}
