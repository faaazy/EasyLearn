import { allSources, CardFilters, CardTopics, includesCard, OriginLabel, type Filter, type Origin, type Topic } from './CardTopics'
import { useEffect, useRef, useState } from 'react'
import { useIsMutating, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Archive, ArchiveRestore, BookCopy, BookOpenText, Compass, History, Layers, Pencil, Plus, Search, SpellCheck, X } from 'lucide-react'
import { request } from './api'
import { Failure } from './shared'
import { WordExamples } from './WordExamples'
import { reviewTime } from './reviews'
import CardPractice, { type CardText, type PracticeCard } from './CardPractice'
import { CardHistory } from './CardHistory'
import CardBatches from './CardBatches'
import './vocabulary.css'

export type Clip = { cards?: boolean; seed?: CardText & { id?: string }; mistakes?: boolean; term?: string; context?: string }
type Entry = Origin & {
  id: string
  context: string
  reviewVersion?: number
  dueAt?: string | null
  occurrences?: number
  courseId?: string
  version: number
  archived: boolean
} & (CardText | { term: string; meaning: string } | { original: string; correction: string; explanation: string })

const cardFields = ['front', 'back', 'context'] as const
const wordFields = ['term', 'meaning', 'context'] as const
const mistakeFields = ['original', 'correction', 'explanation', 'context'] as const
function values(entry: Entry) {
  if ('front' in entry) return [entry.front, entry.back, entry.context]
  return 'term' in entry ? [entry.term, entry.meaning, entry.context]
    : [entry.original, entry.correction, entry.explanation, entry.context]
}

function blank(clip: Clip = {}): Entry {
  if (clip.cards) return {
    id: crypto.randomUUID(), front: '', back: '', context: '', ...clip.seed, version: 0, archived: false,
  }
  if (clip.mistakes) return {
    id: crypto.randomUUID(), original: '', correction: '', explanation: '', context: '', version: 0, archived: false,
  }
  return {
    id: crypto.randomUUID(), term: clip.term ?? '', meaning: '',
    context: (clip.context ?? '').slice(0, 1000).replace(/[\uD800-\uDBFF]$/, ''),
    version: 0, archived: false,
  }
}

export default function Vocabulary({ courseId, clip, close, makeCard }: {
  courseId: string
  clip: Clip
  close: () => void
  makeCard: (seed: NonNullable<Clip["seed"]>) => void
}) {
  const { t, i18n } = useTranslation()
  const ref = useRef<HTMLDialogElement>(null)
  const client = useQueryClient()
  const { mistakes, cards } = clip
  const [batches, setBatches] = useState(false)
  const [history, setHistory] = useState<(Entry & CardText) | null>(null)
  const [practice, setPractice] = useState<PracticeCard[] | null>(null)
  const title = cards ? 'cards' : mistakes ? 'mistakes' : 'vocabulary'
  const createLabel = cards ? 'newCard' : mistakes ? 'newMistake' : 'newWord'
  const searchLabel = cards ? 'cardSearch' : mistakes ? 'mistakeSearch' : 'wordSearch'
  const Icon = cards ? Layers : mistakes ? SpellCheck : BookOpenText
  const path = 'courses/' + courseId + '/' + title
  const [choosing, setChoosing] = useState(false)
  const [filter, setFilter] = useState<Filter>(allSources)
  const [created, setCreated] = useState<number>()
  const topicPath = path + '/topics'
  const topics = useQuery({
    queryKey: [topicPath], enabled: !!cards, gcTime: 0,
    queryFn: ({ signal }) => request<Topic[]>(topicPath, 'GET', undefined, signal),
  })
  const starting = useIsMutating({ mutationKey: [topicPath] }) > 0
  const batchPending = useIsMutating({ mutationKey: [path + '/batches'] }) > 0 || starting
  const [draft, setDraft] = useState<Entry | null>(() => clip.context || clip.seed ? blank(clip) : null)
  const [archived, setArchived] = useState(false)
  const [search, setSearch] = useState('')
  const entries = useQuery({
    queryKey: [path],
    gcTime: cards || mistakes ? 0 : undefined,
    queryFn: ({ signal }) => request<Entry[]>(path, 'GET', undefined, signal),
  })
  // Reopen a manually saved copy instead of posting another card for the same mistake.
  const sourceCard = clip.seed?.id ? entries.data?.find(e => e.id === clip.seed?.id) : undefined
  useEffect(() => {
    if (sourceCard) setDraft(current => current?.version === 0 && current.id === sourceCard.id ? sourceCard : current)
  }, [sourceCard])
  const save = useMutation({
    mutationFn: ({ id, version, archived, occurrences, courseId, dueAt, reviewVersion, source, topicId, topicTitleRu, topicTitleEn, ...text }: Entry) => version
      ? request<Entry>(path + '/' + id, 'PUT', { version, archived, ...text })
      : request<Entry>(path, 'POST', { id, ...text }),
    async onSuccess(entry) {
      await client.cancelQueries({ queryKey: [path] })
      client.setQueryData<Entry[]>([path], old => [entry, ...(old ?? []).filter(e => e.id !== entry.id)])
      void client.invalidateQueries({ queryKey: [path] })
      if (mistakes) void client.invalidateQueries({ queryKey: ['courses/' + courseId + '/cards'] })
      setSearch('')
      if (!save.variables?.version) setFilter(allSources)
      setCreated(undefined)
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
    if (!draft) return
    const field = 'front' in draft ? 'front' : 'original' in draft ? 'original' : draft.term ? 'meaning' : 'term'
    ref.current?.querySelector<HTMLElement>('#word-' + field)?.focus()
  }, [draft?.id])

  const list = entries.data ?? []
  const query = search.trim().toLowerCase()
  const filtered = cards ? list.filter(e => includesCard(e, filter)) : list
  const matches = filtered.filter(e => e.archived === archived &&
    ('front' in e ? [e.front] : values(e)).some(value => value.toLowerCase().includes(query)))
  if (mistakes || cards) matches.sort((a, b) => (b.occurrences ?? 0) - (a.occurrences ?? 0))
  const conflict = save.error?.message === 'conflict'
  const latest = list.find(e => e.id === save.variables?.id)
  const fields = {
    front: 'cardFront', back: 'cardBack',
    term: 'wordTerm', meaning: 'wordMeaning', context: cards ? 'cardContext' : mistakes ? 'mistakeContext' : 'wordExample',
    original: 'mistakeOriginal', correction: 'correction', explanation: 'explanation',
  } as const
  const limits = { front: 500, back: 1000, term: 160, meaning: 500, context: 1000, original: 500, correction: 500, explanation: 1000 }
  const same = draft && 'original' in draft && draft.original.trim() && draft.original.trim() === draft.correction.trim()
  const valid = draft && !(clip.seed?.id && entries.isPending) && !same && values(draft).slice(0, 2).every(value => value.trim())
  return (
    <dialog ref={ref} className="vocabulary" aria-labelledby="word-title"
      onCancel={event => { event.preventDefault(); if (!save.isPending && !batchPending) close() }}>
      <header>
        <Icon size={23} />
        <h2 id="word-title">{choosing ? t('startTopic') : batches ? t('batchTitle') : history ? t('cardHistory') : draft ? t(draft.version ? 'editWord' : createLabel) : t(title)}</h2>
        <button aria-label={t('close')} disabled={save.isPending || batchPending} onClick={close}><X size={20} /></button>
      </header>
      {choosing ? <CardTopics path={path} topics={topics.data ?? []} leave={() => setChoosing(false)}
        select={(topic, count) => {
          setChoosing(false)
          setCreated(count)
          setFilter({ source: 'topic', topic })
          setSearch('')
        }} /> : batches ? <CardBatches path={path} leave={() => setBatches(false)} />
        : history ? <CardHistory current={history} path={path + '/' + history.id + '/history'}
        leave={() => setHistory(null)} select={text => {
          setDraft({ ...history, ...text })
          setHistory(null)
        }} /> : practice ? <CardPractice cards={practice} leave={() => setPractice(null)} /> : draft ? (
        <form id="word-form" onSubmit={event => {
          event.preventDefault()
          if (!save.isPending && !conflict && valid) save.mutate(draft)
        }}>
          {('front' in draft ? cardFields : 'original' in draft ? mistakeFields : wordFields).map((field, index) => {
            const props = {
              id: 'word-' + field,
              value: values(draft)[index],
              maxLength: limits[field],
              disabled: save.isPending || !!(clip.seed?.id && entries.isPending),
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
                onClick={() => { setCreated(undefined); setArchived(tab); setSearch(''); save.reset() }}>
                {t(tab ? 'archiveTab' : cards ? 'activeCards' : mistakes ? 'mistakes' : 'wordsTab')} · {filtered.filter(e => e.archived === tab).length}
              </button>
            ))}
            <button className="primary" disabled={save.isPending} onClick={() => { save.reset(); setDraft(blank({ mistakes, cards })) }}>
              <Plus size={18} />{t(createLabel)}
            </button>
          </div>
          {cards && <CardFilters cards={list} catalog={topics.data} filter={filter} change={next => {
            setFilter(next)
            setCreated(undefined)
            setSearch('')
          }} />}
          {cards && !archived && <div className="deck-actions">
            {!!topics.data?.length && <button className="practice-start" disabled={save.isPending}
              onClick={() => { save.reset(); setChoosing(true) }}>
              <Compass size={17} />{t('startTopic')}
            </button>}
            <button className="practice-start" disabled={save.isPending}
              onClick={() => { save.reset(); setSearch(''); setBatches(true) }}>
              <BookCopy size={17} />{t('batchTitle')}
            </button>
            {matches.length > 0 && <button className="practice-start"
              disabled={save.isPending} onClick={() => setPractice(matches.filter(e => 'front' in e).map(e => ({
                ...e, courseId, reviewVersion: e.reviewVersion ?? 0, dueAt: e.dueAt ?? null,
              })))}>
              <Layers size={17} />{t('practiceCards')} · {matches.length}
            </button>}
          </div>}
          {cards && !archived && created !== undefined && <p className="auto-hint" role="status">
            {t(created ? 'topicAdded' : 'topicUnchanged', { n: created })}
          </p>}
          {cards && topics.isError && <Failure error={topics.error} retry={topics.refetch} />}
          {mistakes && !archived && <p className="auto-hint">{t('autoCounting')}</p>}
          <div className="word-search">
            <Search size={17} />
            <input type="search" aria-label={t(searchLabel)} placeholder={t(searchLabel)} value={search}
              onChange={event => setSearch(event.target.value)} />
          </div>
        </>
      )}
      {!practice && save.error && (conflict ? <div role="alert">
        <p>{t(draft ? 'wordConflict' : 'archiveConflict')}</p>
        {latest && !entries.isFetching && !entries.isError
          ? <button className="under" onClick={() => { setDraft(latest); save.reset() }}>{t('latestWord')}</button>
          : draft && entries.isError && <Failure error={entries.error} retry={entries.refetch} />}
      </div> : <Failure error={save.error} />)}
      {practice || history || batches || choosing ? null : draft ? <footer>
        <button disabled={save.isPending} onClick={() => { save.reset(); setDraft(null) }}>{t('cancel')}</button>
        <button className="primary" form="word-form"
          disabled={save.isPending || conflict || !valid}>{t('save')}</button>
      </footer> : entries.isPending ? <p>{t('loading')}</p>
        : entries.isError ? <Failure error={entries.error} retry={entries.refetch} />
        : matches.length ? <ul>
          {matches.map(entry => (
            <li key={entry.id}>
              <div>
                {'front' in entry ? <><OriginLabel card={entry} /><h3>{entry.front}</h3></> : 'original' in entry ? <>
                  <p className="mistake-original"><del>{entry.original}</del></p>
                  <h3>{entry.correction}</h3>
                  {entry.explanation && <p>{entry.explanation}</p>}
                </> : <>
                  <h3>{entry.term}</h3>
                  <p>{entry.meaning}</p>
                </>}
                {!('front' in entry) && entry.context && <blockquote>{entry.context}</blockquote>}
                {'front' in entry && entry.dueAt && <p className="deck-course">
                  {t('nextReview')} · {reviewTime(entry.dueAt, i18n.language)}
                </p>}
                {(entry.occurrences ?? 0) >= 2 && <span className="frequent-label">
                  {t('frequentMistake')}
                </span>}
                {'front' in entry && entry.version > 1 && <button className="make-card"
                  aria-label={t('cardHistory') + ' · ' + entry.front} disabled={save.isPending}
                  onClick={() => { save.reset(); setHistory(entry) }}>
                  <History size={16} />{t('cardHistory')}
                </button>}
                {'term' in entry && <WordExamples key={entry.term} path={path + "/" + entry.id + "/examples"} term={entry.term} />}
                {!archived && !('front' in entry) && (entry.occurrences ?? 0) < 2 && <button className="make-card"
                  disabled={save.isPending} onClick={() => makeCard('term' in entry
                    ? { front: entry.meaning, back: entry.term, context: entry.context }
                    : { id: entry.id, front: entry.original, back: entry.correction, context: entry.context || entry.explanation })}>
                  <Layers size={16} />{t('makeCard')}
                </button>}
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
          <h3>{t(query ? 'noWords' : filter.source !== 'all' ? 'emptySource' : archived ? 'emptyArchive' : cards ? 'emptyCards' : mistakes ? 'emptyMistakes' : 'emptyVocabulary')}</h3>
          {!archived && !query && filter.source === 'all' && <p>{t(cards ? topics.data?.length ? 'readyTopics' : 'cardsHint' : mistakes ? 'mistakesHint' : 'vocabularyHint')}</p>}
        </div>}
    </dialog>
  )
}
