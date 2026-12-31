import { useEffect, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Archive, ArchiveRestore, BookOpenText, Pencil, Plus, Search, SpellCheck, X } from 'lucide-react'
import { request } from './api'
import { Failure } from './shared'
import { WordExamples } from './WordExamples'
import './vocabulary.css'

export type Clip = { mistakes?: boolean; term?: string; context?: string }
type Entry = {
  id: string
  context: string
  version: number
  archived: boolean
} & ({ term: string; meaning: string } | { original: string; correction: string; explanation: string; occurrences?: number })

const wordFields = ['term', 'meaning', 'context'] as const
const mistakeFields = ['original', 'correction', 'explanation', 'context'] as const
function frequency(entry: Entry) {
  return 'original' in entry ? entry.occurrences ?? 1 : 0
}

function values(entry: Entry) {
  return 'term' in entry ? [entry.term, entry.meaning, entry.context]
    : [entry.original, entry.correction, entry.explanation, entry.context]
}

function blank(clip: Clip = {}): Entry {
  if (clip.mistakes) return {
    id: crypto.randomUUID(), original: '', correction: '', explanation: '', context: '', version: 0, archived: false,
  }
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
  const mistakes = clip.mistakes
  const title = mistakes ? 'mistakes' : 'vocabulary'
  const createLabel = mistakes ? 'newMistake' : 'newWord'
  const searchLabel = mistakes ? 'mistakeSearch' : 'wordSearch'
  const Icon = mistakes ? SpellCheck : BookOpenText
  const path = 'courses/' + courseId + '/' + title
  const [draft, setDraft] = useState<Entry | null>(() => clip.context ? blank(clip) : null)
  const [archived, setArchived] = useState(false)
  const [search, setSearch] = useState('')
  const entries = useQuery({
    queryKey: [path],
    queryFn: ({ signal }) => request<Entry[]>(path, 'GET', undefined, signal),
  })
  const save = useMutation({
    mutationFn: ({ id, version, archived, ...text }: Entry) => version
      ? request<Entry>(path + '/' + id, 'PUT', { version, archived, ...text })
      : request<Entry>(path, 'POST', { id, ...text }),
    async onSuccess(entry) {
      await client.cancelQueries({ queryKey: [path] })
      client.setQueryData<Entry[]>([path], old => [entry, ...(old ?? []).filter(e => e.id !== entry.id)])
      void client.invalidateQueries({ queryKey: [path] })
      if (!('original' in entry && !draft && entry.archived === archived)) setSearch('')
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
    if (draft) ref.current?.querySelector<HTMLInputElement>('original' in draft ? '#word-original' : draft.term ? '#word-meaning' : '#word-term')?.focus()
  }, [draft?.id])

  const list = entries.data ?? []
  const query = search.trim().toLowerCase()
  const matches = list.filter(e => e.archived === archived &&
    values(e).some(value => value.toLowerCase().includes(query)))
  if (mistakes) matches.sort((a, b) => frequency(b) - frequency(a))
  const conflict = save.error?.message === 'conflict'
  const latest = list.find(e => e.id === save.variables?.id)
  const fields = {
    term: 'wordTerm', meaning: 'wordMeaning', context: mistakes ? 'mistakeContext' : 'wordExample',
    original: 'mistakeOriginal', correction: 'correction', explanation: 'explanation',
  } as const
  const limits = { term: 160, meaning: 500, context: 1000, original: 500, correction: 500, explanation: 1000 }
  const same = draft && 'original' in draft && draft.original.trim() && draft.original.trim() === draft.correction.trim()
  const valid = draft && !same && values(draft).slice(0, 2).every(value => value.trim())
  return (
    <dialog ref={ref} className="vocabulary" aria-labelledby="word-title"
      onCancel={event => { event.preventDefault(); if (!save.isPending) close() }}>
      <header>
        <Icon size={23} />
        <h2 id="word-title">{draft ? t(draft.version ? 'editWord' : createLabel) : t(title)}</h2>
        <button aria-label={t('close')} disabled={save.isPending} onClick={close}><X size={20} /></button>
      </header>
      {draft ? (
        <form id="word-form" onSubmit={event => {
          event.preventDefault()
          if (!save.isPending && !conflict && valid) save.mutate(draft)
        }}>
          {('original' in draft ? mistakeFields : wordFields).map((field, index) => {
            const props = {
              id: 'word-' + field,
              value: values(draft)[index],
              maxLength: limits[field],
              disabled: save.isPending,
              required: index < 2,
              onChange: (event: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) =>
                setDraft({ ...draft, [field]: event.target.value }),
            }
            return <label key={field}>{t(fields[field])}
              {field === 'term' ? <input {...props} /> : <textarea {...props} rows={field === 'meaning' ? 2 : 3} />}
            </label>
          })}
          {same && <p role="alert">{t('sameMistake')}</p>}
          {!draft.version && (clip.context?.length ?? 0) > 1000 && <p>{t('truncatedExample')}</p>}
        </form>
      ) : (
        <>
          <div className="word-tools">
            {[false, true].map(tab => (
              <button key={String(tab)} aria-pressed={archived === tab} disabled={save.isPending}
                onClick={() => { setArchived(tab); setSearch(''); save.reset() }}>
                {t(tab ? 'archiveTab' : mistakes ? 'mistakes' : 'wordsTab')} · {list.filter(e => e.archived === tab).length}
              </button>
            ))}
            <button className="primary" disabled={save.isPending} onClick={() => { save.reset(); setDraft(blank({ mistakes })) }}>
              <Plus size={18} />{t(createLabel)}
            </button>
          </div>
          <div className="word-search">
            <Search size={17} />
            <input type="search" aria-label={t(searchLabel)} placeholder={t(searchLabel)} value={search}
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
          disabled={save.isPending || conflict || !valid}>{t('save')}</button>
      </footer> : entries.isPending ? <p>{t('loading')}</p>
        : entries.isError ? <Failure error={entries.error} retry={entries.refetch} />
        : matches.length ? <ul>
          {matches.map(entry => (
            <li key={entry.id}>
              <div>
                {'original' in entry ? <>
                  <p className="mistake-original"><del>{entry.original}</del></p>
                  <h3>{entry.correction}</h3>
                  {entry.explanation && <p>{entry.explanation}</p>}
                </> : <>
                  <h3>{entry.term}</h3>
                  <p>{entry.meaning}</p>
                </>}
                {entry.context && <blockquote>{entry.context}</blockquote>}
                {'original' in entry && <div className="frequency">
                  <span>{t('occurrences')} · {frequency(entry)}</span>
                  {!archived && <>
                    <button aria-label={t('lessOften') + ' · ' + entry.original} title={t('lessOften')}
                      disabled={save.isPending || frequency(entry) <= 1}
                      onClick={() => save.mutate({ ...entry, occurrences: frequency(entry) - 1 })}>−</button>
                    <button aria-label={t('againMistake') + ' · ' + entry.original} title={t('againMistake')}
                      disabled={save.isPending || frequency(entry) >= 1_000_000}
                      onClick={() => save.mutate({ ...entry, occurrences: frequency(entry) + 1 })}>+</button>
                  </>}
                </div>}
                {'term' in entry && <WordExamples key={entry.term} path={path + "/" + entry.id + "/examples"} term={entry.term} />}
              </div>
              <button aria-label={t('editWord') + ' · ' + values(entry)[0]} title={t('editWord')} disabled={save.isPending}
                onClick={() => { save.reset(); setDraft(entry) }}><Pencil size={17} /></button>
              <button aria-label={t(archived ? 'restoreWord' : 'archiveWord') + ' · ' + values(entry)[0]}
                title={t(archived ? 'restoreWord' : 'archiveWord')} disabled={save.isPending}
                onClick={() => save.mutate({ ...entry, archived: !archived })}>
                {archived ? <ArchiveRestore size={18} /> : <Archive size={18} />}
              </button>
            </li>
          ))}
        </ul> : <div className="word-empty">
          <h3>{t(query ? 'noWords' : archived ? 'emptyArchive' : mistakes ? 'emptyMistakes' : 'emptyVocabulary')}</h3>
          {!archived && !query && <p>{t(mistakes ? 'mistakesHint' : 'vocabularyHint')}</p>}
        </div>}
    </dialog>
  )
}
