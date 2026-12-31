import { useEffect, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Archive, ArchiveRestore, BookOpenText, Pencil, Plus, Search, X } from 'lucide-react'
import { request } from './api'
import { Failure } from './shared'
import { WordExamples } from './WordExamples'
import './vocabulary.css'

export type Clip = { term?: string; context?: string }
type Entry = {
  id: string
  term: string
  meaning: string
  context: string
  version: number
  archived: boolean
}

function blank(clip: Clip = {}): Entry {
  return {
    id: crypto.randomUUID(), term: clip.term ?? '', meaning: '',
    context: (clip.context ?? '').slice(0, 1000).replace(/[\uD800-\uDBFF]$/, ''),
    version: 0, archived: false,
  }
}

export default function Vocabulary({ courseId, clip, close }: {
  courseId: string
  clip: Clip
  close: () => void
}) {
  const { t } = useTranslation()
  const ref = useRef<HTMLDialogElement>(null)
  const client = useQueryClient()
  const path = 'courses/' + courseId + '/vocabulary'
  const [draft, setDraft] = useState<Entry | null>(() => clip.context ? blank(clip) : null)
  const [archived, setArchived] = useState(false)
  const [search, setSearch] = useState('')
  const entries = useQuery({
    queryKey: [path],
    queryFn: ({ signal }) => request<Entry[]>(path, 'GET', undefined, signal),
  })
  const save = useMutation({
    mutationFn: ({ id, version, term, meaning, context, archived }: Entry) => version
      ? request<Entry>(path + '/' + id, 'PUT', { version, term, meaning, context, archived })
      : request<Entry>(path, 'POST', { id, term, meaning, context }),
    async onSuccess(entry) {
      await client.cancelQueries({ queryKey: [path] })
      client.setQueryData<Entry[]>([path], old => [entry, ...(old ?? []).filter(e => e.id !== entry.id)])
      void client.invalidateQueries({ queryKey: [path] })
      setSearch('')
      setArchived(entry.archived)
      setDraft(null)
    },
    onError(error) {
      if (error.message === 'conflict') void entries.refetch()
    },
  })
  useEffect(() => {
    const dialog = ref.current!
    dialog.showModal()
    return () => dialog.close()
  }, [])
  useEffect(() => {
    if (draft) ref.current?.querySelector<HTMLInputElement>(draft.term ? '#word-meaning' : '#word-term')?.focus()
  }, [draft?.id])

  const list = entries.data ?? []
  const query = search.trim().toLowerCase()
  const matches = list.filter(e => e.archived === archived &&
    [e.term, e.meaning, e.context].some(value => value.toLowerCase().includes(query)))
  const conflict = save.error?.message === 'conflict'
  const latest = list.find(e => e.id === save.variables?.id)
  const fields = { term: 'wordTerm', meaning: 'wordMeaning', context: 'wordExample' } as const
  const limits = { term: 160, meaning: 500, context: 1000 }
  return (
    <dialog ref={ref} className="vocabulary" aria-labelledby="word-title"
      onCancel={event => { event.preventDefault(); if (!save.isPending) close() }}>
      <header>
        <BookOpenText size={23} />
        <h2 id="word-title">{draft ? t(draft.version ? 'editWord' : 'newWord') : t('vocabulary')}</h2>
        <button aria-label={t('close')} disabled={save.isPending} onClick={close}><X size={20} /></button>
      </header>
      {draft ? (
        <form id="word-form" onSubmit={event => {
          event.preventDefault()
          if (!save.isPending && !conflict && draft.term.trim() && draft.meaning.trim()) save.mutate(draft)
        }}>
          {(['term', 'meaning', 'context'] as const).map(field => {
            const props = {
              id: 'word-' + field,
              value: draft[field],
              maxLength: limits[field],
              disabled: save.isPending,
              required: field !== 'context',
              onChange: (event: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) =>
                setDraft({ ...draft, [field]: event.target.value }),
            }
            return <label key={field}>{t(fields[field])}
              {field === 'term' ? <input {...props} /> : <textarea {...props} rows={field === 'meaning' ? 2 : 3} />}
            </label>
          })}
          {!draft.version && (clip.context?.length ?? 0) > 1000 && <p>{t('truncatedExample')}</p>}
        </form>
      ) : (
        <>
          <div className="word-tools">
            {[false, true].map(tab => (
              <button key={String(tab)} aria-pressed={archived === tab} disabled={save.isPending}
                onClick={() => { setArchived(tab); setSearch(''); save.reset() }}>
                {t(tab ? 'archiveTab' : 'wordsTab')} · {list.filter(e => e.archived === tab).length}
              </button>
            ))}
            <button className="primary" disabled={save.isPending} onClick={() => { save.reset(); setDraft(blank()) }}>
              <Plus size={18} />{t('newWord')}
            </button>
          </div>
          <div className="word-search">
            <Search size={17} />
            <input type="search" aria-label={t('wordSearch')} placeholder={t('wordSearch')} value={search}
              onChange={event => setSearch(event.target.value)} />
          </div>
        </>
      )}
      {save.error && (conflict ? <div role="alert">
        <p>{t(draft ? 'wordConflict' : 'archiveConflict')}</p>
        {latest && !entries.isFetching && !entries.isError
          ? <button className="under" onClick={() => { setDraft(latest); save.reset() }}>{t('latestWord')}</button>
          : draft && entries.isError && <Failure error={entries.error} retry={entries.refetch} />}
      </div> : <Failure error={save.error} />)}
      {draft ? <footer>
        <button disabled={save.isPending} onClick={() => { save.reset(); setDraft(null) }}>{t('cancel')}</button>
        <button className="primary" form="word-form"
          disabled={save.isPending || conflict || !draft.term.trim() || !draft.meaning.trim()}>{t('save')}</button>
      </footer> : entries.isPending ? <p>{t('loading')}</p>
        : entries.isError ? <Failure error={entries.error} retry={entries.refetch} />
        : matches.length ? <ul>
          {matches.map(entry => (
            <li key={entry.id}>
              <div>
                <h3>{entry.term}</h3>
                <p>{entry.meaning}</p>
                {entry.context && <blockquote>{entry.context}</blockquote>}
                <WordExamples key={entry.term} path={path + "/" + entry.id + "/examples"} term={entry.term} />
              </div>
              <button aria-label={t('editWord') + ' · ' + entry.term} title={t('editWord')} disabled={save.isPending}
                onClick={() => { save.reset(); setDraft(entry) }}><Pencil size={17} /></button>
              <button aria-label={t(archived ? 'restoreWord' : 'archiveWord') + ' · ' + entry.term}
                title={t(archived ? 'restoreWord' : 'archiveWord')} disabled={save.isPending}
                onClick={() => save.mutate({ ...entry, archived: !archived })}>
                {archived ? <ArchiveRestore size={18} /> : <Archive size={18} />}
              </button>
            </li>
          ))}
        </ul> : <div className="word-empty">
          <h3>{t(query ? 'noWords' : archived ? 'emptyArchive' : 'emptyVocabulary')}</h3>
          {!archived && !query && <p>{t('vocabularyHint')}</p>}
        </div>}
    </dialog>
  )
}
