import { useId, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { request, type EvidenceItem } from '../api'
import { Failure } from '../shared'
import './restore-method.css'

type Method = {
  courseId: string
  courseTitle: string
  method: string
  trial: string
  version: string
}
const maxLength = 2000
const ratings = ['matches', 'differs', 'uncertain'] as const

export default function RestoreMethod({ importId }: { importId: string }) {
  const { t } = useTranslation('import')
  const [open, setOpen] = useState(false)
  const [saved, setSaved] = useState('')
  if (open) {
    return <MethodEditor key={importId} importId={importId} close={(course = '') => {
      setSaved(course)
      setOpen(false)
    }} />
  }
  return (
    <div>
      {saved && <p role="status">{t('methodSaved', { course: saved })}</p>}
      <button className="under" onClick={() => setOpen(true)}>{t('transferMethod')}</button>
    </div>
  )
}

function MethodEditor({ importId, close }: { importId: string; close: (course?: string) => void }) {
  const { t } = useTranslation('import')
  const client = useQueryClient()
  const group = useId()
  const path = 'imports/' + importId + '/method'
  const query = useQuery({
    queryKey: [path],
    queryFn: ({ signal }) => request<Method>(path, 'GET', undefined, signal),
    staleTime: Infinity,
    gcTime: 0,
  })
  const [draft, setDraft] = useState('')
  const [selected, setSelected] = useState<EvidenceItem[]>([])
  const [preview, setPreview] = useState<Method>()
  const [rating, setRating] = useState<(typeof ratings)[number]>()
  const [approved, setApproved] = useState(false)
  const method = draft.trim()
  const lines = new Set(draft.split('\n').map(line => line.trim()))
  const sources = selected.filter(item => lines.has(item.quote))
    .map(({ sourceId, kind, quote }) => ({ sourceId, kind, quote }))
  const current = preview ?? query.data
  const save = useMutation({
    mutationFn: ({ version }: Method) =>
      request<void>(path, 'POST', { method, version, confirmed: true, sources: sources.length ? sources : undefined }),
    onSuccess: (_, { courseId }) =>
      client.invalidateQueries({ queryKey: ['courses/' + courseId + '/profile'] }),
    gcTime: 0,
  })
  const conflict = save.error?.message === 'conflict'
  const locked = save.isPending || conflict
  const needsApproval = rating && rating !== 'matches'

  function edit() {
    setPreview(undefined)
    setRating(undefined)
    setApproved(false)
    save.reset()
    if (conflict) void query.refetch()
  }

  return (
    <div className="method-review">
      <h3>{t('transferMethod')}</h3>
      {query.isFetching && <p role="status">{t('fetching')}</p>}
      {query.error && <Failure error={query.error} retry={query.refetch} />}
      {current && query.isSuccess && !query.isFetching && (
        <>
          <div>
            <strong>{t('currentMethod', { course: current.courseTitle })}</strong>
            <p className="method-text">{current.method || t('noMethod')}</p>
          </div>
          {!preview ? (
            <>
              <p>{t('methodPrivacy')}</p>
              <MethodEvidence importId={importId} draft={draft} lines={lines} add={(next, item) => {
                setSelected([...selected.filter(s => s.quote !== item.quote), item])
                setDraft(next)
              }} />
              <label>
                {t('teacherInstructions')}
                <textarea rows={5} autoComplete="off" spellCheck={false} value={draft}
                  aria-describedby={group} onChange={(e) => setDraft(e.target.value)} />
              </label>
              <p id={group} role={draft.length > maxLength ? 'alert' : undefined}>
                {t('methodLength', { count: draft.length, max: maxLength })}
                {draft.length > maxLength && ' · ' + t('methodTooLong')}
                {selected.length > 0 && ' · ' + t('translation:sourceHint')}
              </p>
            </>
          ) : (
            <>
              <div>
                <strong>{t('nextMethod')}</strong>
                <p className="method-text">{method}</p>
                {sources.length > 0 && <p>{t('translation:methodSources')} · {sources.length}</p>}
              </div>
              <section className="method-trial" aria-label={t('trialLesson')}>
                <strong>{t('trialLesson')}</strong>
                <p className="method-text">{preview.trial}</p>
              </section>
              <p>{t('trialHint')}</p>
              <fieldset disabled={locked}>
                <legend>{t('assessTrial')}</legend>
                {ratings.map((option) => (
                  <label key={option}>
                    <input type="radio" name={group} checked={rating === option}
                      onChange={() => {
                        setRating(option)
                        setApproved(false)
                      }} />
                    {t(option)}
                  </label>
                ))}
                {needsApproval && (
                  <label>
                    <input type="checkbox" checked={approved}
                      onChange={(e) => setApproved(e.target.checked)} />
                    {t('approveTrial')}
                  </label>
                )}
              </fieldset>
              {conflict ? <p role="alert">{t('methodConflict')}</p> : save.error && <Failure error={save.error} />}
            </>
          )}
        </>
      )}
      <div className="import-actions">
        {preview ? (
          <>
            <button className="primary" disabled={locked || !rating || (needsApproval && !approved)}
              onClick={() => save.mutate(preview, { onSuccess: () => close(preview.courseTitle) })}>
              {t(save.isPending ? 'translation:pending' : preview.method ? 'replaceMethod' : 'saveMethod')}
            </button>
            <button disabled={save.isPending} onClick={edit}>
              {t(conflict ? 'reloadMethod' : 'editMethod')}
            </button>
          </>
        ) : query.isSuccess && !query.isFetching && (
          <button className="primary" disabled={!method || draft.length > maxLength}
            onClick={() => setPreview(query.data)}>
            {t('previewMethod')}
          </button>
        )}
        <button disabled={save.isPending} onClick={() => close()}>{t('cancel')}</button>
      </div>
    </div>
  )
}

type Evidence = {
  scanned: number
  total: number
  items: EvidenceItem[]
}

function MethodEvidence({ importId, draft, lines, add }: {
  importId: string; draft: string; lines: Set<string>; add: (text: string, item: EvidenceItem) => void
}) {
  const { t } = useTranslation('import')
  const [open, setOpen] = useState(false)
  const path = 'imports/' + importId + '/evidence'
  const { data, error, refetch } = useQuery({
    queryKey: [path], enabled: open, gcTime: 0, retry: false,
    queryFn: ({ signal }) => request<Evidence>(path, 'GET', undefined, signal),
  })
  return (
    <div className="method-evidence">
      <button className="under" aria-expanded={open} onClick={() => setOpen(!open)}>
        {t(open ? 'hideEvidence' : 'findEvidence')}
      </button>
      {open && (error ? <Failure error={error} retry={() => void refetch()} /> : !data ?
        <p role="status">{t('fetching')}</p> : <>
          <p role="status">{t('scanned', { scanned: data.scanned, total: data.total })}</p>
          {!data.items.length && <p>{t('noEvidence')}</p>}
          <ol>
            {data.items.map(item => {
              const next = draft + (draft && !draft.endsWith('\n') ? '\n' : '') + item.quote
              const added = lines.has(item.quote)
              const full = next.length > maxLength
              return (
                <li key={item.sourceId + '/' + item.kind}>
                  <strong>{t('markers.' + item.kind)}</strong>
                  <span>{t(item.role === 'user' ? 'user' : 'sourceAssistant')} · {t('sourceNumber', { n: item.position })}</span>
                  <blockquote>{item.quote}</blockquote>
                  <button disabled={added || full} onClick={() => add(next, item)}>
                    {t(added ? 'addedQuote' : full ? 'quoteTooLong' : 'addQuote')}
                  </button>
                </li>
              )
            })}
          </ol>
        </>)}
    </div>
  )
}
