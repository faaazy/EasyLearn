import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, Check, Undo2 } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { request } from './api'
import { reviewTime } from './reviews'
import { Failure } from './shared'
import type { CardText } from './CardPractice'
import './batches.css'

type Source = { id: string; version: number }
type Batch = { id: string; fronts: string[]; createdAt: string; count: number; undoneAt: string | null; archivedCount: number }
type Overview = { candidates: (Source & CardText)[]; batches: Batch[] }
type Action = { id: string; items: Source[] } | { undo: string }
const limit = 50

export default function CardBatches({ path, leave }: { path: string; leave: () => void }) {
  const { t, i18n } = useTranslation()
  const client = useQueryClient()
  const url = path + '/batches'
  const [past, setPast] = useState(false)
  const [selected, setSelected] = useState<Source[]>([])
  const [confirm, setConfirm] = useState<string>()
  const overview = useQuery({
    queryKey: [url], gcTime: 0,
    // Keep the preview stable until the learner submits or explicitly refreshes.
    staleTime: Infinity,
    queryFn: ({ signal }) => request<Overview>(url, 'GET', undefined, signal),
  })
  const change = useMutation({
    mutationKey: [url],
    mutationFn: (action: Action) => 'undo' in action
      ? request<Batch>(url + '/' + action.undo + '/undo', 'POST', {})
      : request<Batch>(url, 'POST', action),
    async onSuccess() {
      setSelected([])
      setConfirm(undefined)
      setPast(true)
      await client.invalidateQueries({ queryKey: [url] })
    },
    onSettled() {
      void client.invalidateQueries({ queryKey: [path] })
      void client.invalidateQueries({ queryKey: ['cards'] })
    },
  })
  const { candidates = [], batches = [] } = overview.data ?? {}
  const busy = change.isPending || overview.isFetching
  const locked = busy || change.isError
  const result = change.data
  return <section className="card-batches">
    <button className="under" autoFocus disabled={change.isPending} onClick={leave}>
      <ArrowLeft size={16} />{t('toCards')}
    </button>
    <div className="word-tools">
      {[false, true].map(tab => <button key={String(tab)} aria-pressed={tab === past}
        disabled={locked} onClick={() => { setPast(tab); setConfirm(undefined); change.reset() }}>
        {t(tab ? 'savedBatches' : 'batchWords')} · {tab ? batches.length : candidates.length}
      </button>)}
    </div>
    {change.isError && (change.error.message === 'unavailable'
      ? <Failure error={change.error} retry={() => change.mutate(change.variables)} />
      : <div role="alert">{t('batchStale')} <button className="under" disabled={busy} onClick={() => {
          change.reset()
          setSelected([])
          setConfirm(undefined)
          void overview.refetch()
        }}>{t('batchRefresh')}</button></div>)}
    {result && <p role="status"><Check size={17} />{result.undoneAt
      ? t('batchArchived', { n: result.archivedCount, total: result.count })
      : t('batchCreated', { n: result.count })}</p>}
    {overview.isPending ? <p>{t('loading')}</p>
      : overview.isError ? <Failure error={overview.error} retry={overview.refetch} />
      : past ? <>
        <p>{t(batches.length ? 'undoHint' : 'noBatches')}</p>
        {batches.map(batch => <article key={batch.id}>
          <div>
            <strong>{t('batchSize', { n: batch.count })}</strong>
            <time dateTime={batch.createdAt}>{reviewTime(batch.createdAt, i18n.language)}</time>
          </div>
          {batch.undoneAt ? <small>{t('undoneBatch', { n: batch.archivedCount })}</small>
            : confirm === batch.id ? <div className="batch-confirm">
              <button disabled={locked} onClick={() => setConfirm(undefined)}>{t('keepBatch')}</button>
              <button className="primary" disabled={locked}
                onClick={() => change.mutate({ undo: batch.id })}>{t('confirmUndo')}</button>
            </div> : <button className="make-card" disabled={locked}
              onClick={() => { change.reset(); setConfirm(batch.id) }}><Undo2 size={16} />{t('undoBatch')}</button>}
          <details>
            <summary>{t('batchContents')}</summary>
            {batch.fronts.map((front, i) => <p key={i}>{front}</p>)}
          </details>
        </article>)}
      </> : !candidates.length ? <p>{t('noBatchWords')}</p> : <>
        <p>{t('batchHint')}</p>
        <div className="batch-toolbar">
          <button className="under" disabled={locked} onClick={() =>
            setSelected(selected.length ? [] : candidates.slice(0, limit).map(({ id, version }) => ({ id, version })))}>
            {t(selected.length ? 'clearBatch' : candidates.length > limit ? 'selectFifty' : 'selectBatch')}
          </button>
          <button className="primary" disabled={locked || !selected.length}
            onClick={() => change.mutate({ id: crypto.randomUUID(), items: selected })}>
            {t('createBatch')} · {selected.length}
          </button>
        </div>
        <div className="batch-words">
          {candidates.map(({ id, version, front, back, context }) => {
            const checked = selected.some(item => item.id === id)
            return <label key={id}>
              <input type="checkbox" checked={checked} disabled={locked || (!checked && selected.length >= limit)}
                onChange={() => setSelected(checked ? selected.filter(item => item.id !== id) : [...selected, { id, version }])} />
              <span><strong>{front}</strong>{back}{context && <small>{context}</small>}</span>
            </label>
          })}
        </div>
      </>}
  </section>
}
