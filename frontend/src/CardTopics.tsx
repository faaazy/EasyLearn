import { useMutation, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, BookOpen, Coffee, Hotel, TrainFront } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { request } from './api'
import { Failure } from './shared'
import './topics.css'

const sources = { all: 'sourceAll', topic: 'sourceTopic', manual: 'sourceManual', mistake: 'sourceMistake', vocabulary: 'sourceVocabulary' } as const
export type Origin = {
  source?: Exclude<keyof typeof sources, 'all'>
  topicId?: string | null
  topicTitleRu?: string | null
  topicTitleEn?: string | null
}
export type Topic = { id: string; titleRu: string; titleEn: string; count: number; started: boolean }
export type Filter = { source: keyof typeof sources; topic: string }
export const allSources: Filter = { source: 'all', topic: 'all' }

export function includesCard(card: Origin, filter: Filter) {
  return filter.source === 'all' || ((card.source ?? 'manual') === filter.source &&
    (filter.topic === 'all' || filter.topic === card.topicId))
}

export function CardFilters({ cards, filter, change, catalog, tabs }: {
  cards: Origin[]; tabs?: boolean; catalog?: Topic[]; filter: Filter; change: (filter: Filter) => void
}) {
  const { t, i18n } = useTranslation()
  const topics = new Map<string, string>()
  for (const card of cards) {
    const title = i18n.language === 'ru' ? card.topicTitleRu : card.topicTitleEn
    if (card.topicId && title) topics.set(card.topicId, title)
  }
  const selected = catalog?.find(topic => topic.id === filter.topic)
  if (selected) topics.set(selected.id, i18n.language === 'ru' ? selected.titleRu : selected.titleEn)
  return <div className="card-filters">
    {tabs ? <div className="source-options" role="group" aria-label={t('cardSource')}>
      {(Object.keys(sources) as Filter['source'][]).map(source =>
        <button key={source} aria-pressed={filter.source === source}
          onClick={() => change({ source, topic: 'all' })}>{t(sources[source])}</button>)}
    </div> : <select aria-label={t('cardSource')} value={filter.source}
      onChange={event => change({ source: event.target.value as Filter['source'], topic: 'all' })}>
      {Object.entries(sources).map(([key, label]) => <option key={key} value={key}>{t(label)}</option>)}
    </select>}
    {filter.source === 'topic' && <select aria-label={t('topicLabel')} value={filter.topic}
      onChange={event => change({ ...filter, topic: event.target.value })}>
      <option value="all">{t('everyTopic')}</option>
      {Array.from(topics, ([id, title]) => <option key={id} value={id}>{title}</option>)}
    </select>}
  </div>
}

export function OriginLabel({ card }: { card: Origin }) {
  const { t, i18n } = useTranslation()
  const name = i18n.language === 'ru' ? card.topicTitleRu : card.topicTitleEn
  return <span className="origin-label">{name || t(sources[card.source ?? 'manual'])}</span>
}

const icons = new Map([['hotel', Hotel], ['travel', TrainFront], ['cafe', Coffee]])
export function CardTopics({ path, topics, leave, select }: {
  path: string; topics: Topic[]; leave: () => void; select: (id: string, created: number) => void
}) {
  const { t, i18n } = useTranslation()
  const client = useQueryClient()
  const url = path + '/topics'
  const start = useMutation({
    mutationKey: [url],
    mutationFn: (id: string) => request<{ created: number }>(url + '/' + id, 'POST', {}),
    async onSuccess(result, id) {
      await Promise.all([path, url, 'cards'].map(key => client.invalidateQueries({ queryKey: [key] })))
      select(id, result.created)
    },
  })
  return <section className="topic-list">
    <button className="under" autoFocus disabled={start.isPending} onClick={leave}>
      <ArrowLeft size={16} />{t('toCards')}
    </button>
    <p>{t('topicIntro')}</p>
    {start.isError && <Failure error={start.error} retry={() => start.mutate(start.variables)} />}
    {topics.map(topic => {
      const Icon = icons.get(topic.id) ?? BookOpen
      return <article key={topic.id}>
        <Icon size={22} />
        <div><h3>{i18n.language === 'ru' ? topic.titleRu : topic.titleEn}</h3>
          <small>{t('topicSize', { n: topic.count })}</small></div>
        <button className="primary" disabled={start.isPending} onClick={() => start.mutate(topic.id)}>
          {t(start.isPending && start.variables === topic.id ? 'loading' : topic.started ? 'resumeTopic' : 'beginTopic')}
        </button>
      </article>
    })}
  </section>
}
