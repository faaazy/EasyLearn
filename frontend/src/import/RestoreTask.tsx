import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { request } from '../api'
import { Failure } from '../shared'
import type { Entry } from './parse'
import './restore.css'

type Suggestion = {
  courseId: string
  version: string
  currentTask: string | null
  source: Entry | null
}

function useSuggestion(importId: string) {
  return useQuery({
    queryKey: ['taskSource', importId],
    queryFn: ({ signal }) =>
      request<Suggestion>('imports/' + importId + '/task', 'GET', undefined, signal),
    gcTime: 0,
    // Keep the version the learner actually reviewed until they reopen the form.
    refetchOnReconnect: false,
    refetchOnWindowFocus: false,
  })
}

export function TaskSource({ importId }: { importId: string }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  return (
    <details className="task-source" onToggle={(e) => setOpen(e.currentTarget.open)}>
      <summary>{t('original')}</summary>
      {open && <SourceMessage importId={importId} />}
    </details>
  )
}

function SourceMessage({ importId }: { importId: string }) {
  const { t } = useTranslation()
  const query = useSuggestion(importId)
  if (query.isPending) return <p>{t('loading')}</p>
  if (query.error) return <Failure error={query.error} retry={query.refetch} />
  return <p>{query.data.source?.text ?? t('noAssistant')}</p>
}

export default function RestoreTask({ importId }: { importId: string }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  if (!open) return <div><button className="under" onClick={() => setOpen(true)}>{t('restore')}</button></div>
  return <TaskEditor importId={importId} close={() => setOpen(false)} />
}

function TaskEditor({ importId, close }: { importId: string; close: () => void }) {
  const { t } = useTranslation()
  const client = useQueryClient()
  const query = useSuggestion(importId)
  const [draft, setDraft] = useState<string>()
  const source = query.data?.source
  const text = draft ?? source?.text ?? ''
  const apply = useMutation({
    mutationFn: async (review: Suggestion) => {
      await request<void>('imports/' + importId + '/task', 'POST', {
        version: review.version,
        sourceId: review.source!.id,
        text: text.trim(),
        confirmed: true,
      })
      return review.courseId
    },
    gcTime: 0,
  })
  const conflict = apply.error?.message === 'conflict'
  return (
    <div className="task-review">
      <h3>{t('restore')}</h3>
      {query.isPending && <p role="status">{t('loading')}</p>}
      {query.error && <Failure error={query.error} retry={query.refetch} />}
      {query.isSuccess && !source && <p>{t('noAssistant')}</p>}
      {source && (
        <>
          <p>{t('restoreHint')}</p>
          <details className="task-source">
            <summary>{t('original')}</summary>
            <p>{source.text}</p>
          </details>
          {query.data?.currentTask && (
            <div>
              <strong>{t('currentTask')}</strong>
              <p className="prior-task">{query.data.currentTask}</p>
            </div>
          )}
          <label>
            {t('proposedTask')}
            <textarea rows={4} value={text} disabled={apply.isPending} autoComplete="off"
              onChange={(e) => setDraft(e.target.value)} />
          </label>
          {text.length > 4000 && <p role="alert">{t('longTask')}</p>}
          {conflict ? <p role="alert">{t('taskChanged')}</p> : apply.error && <Failure error={apply.error} />}
        </>
      )}
      <div className="import-actions">
        {source && query.data && (
          <button className="primary"
            disabled={!text.trim() || text.length > 4000 || apply.isPending || conflict}
            onClick={() => apply.mutate(query.data, {
              onSuccess(courseId) {
                client.removeQueries({ queryKey: ['threads', courseId] })
                location.hash = '/courses/' + courseId + '/lesson'
              },
            })}>
            {t(apply.isPending ? 'pending' : query.data.currentTask ? 'replaceTask' : 'applyTask')}
          </button>
        )}
        <button disabled={apply.isPending} onClick={close}>{t('cancel')}</button>
      </div>
    </div>
  )
}
