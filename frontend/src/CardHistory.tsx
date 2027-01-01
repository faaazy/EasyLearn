import { useInfiniteQuery } from '@tanstack/react-query'
import { ArrowLeft, RotateCcw } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { request } from './api'
import type { CardText } from './CardPractice'
import { reviewTime } from './reviews'
import { Failure } from './shared'

const pageSize = 20
type Revision = CardText & { version: number; replacedAt: string }

function Preview({ card }: { card: CardText }) {
  return <>
    <h3>{card.front}</h3>
    <p>{card.back}</p>
    {card.context && <blockquote>{card.context}</blockquote>}
  </>
}

export function CardHistory({ path, current, leave, select }: {
  path: string
  current: CardText & { version: number }
  leave: () => void
  select: (text: CardText) => void
}) {
  const { t, i18n } = useTranslation()
  const history = useInfiniteQuery({
    queryKey: [path, current.version],
    initialPageParam: current.version,
    queryFn: ({ pageParam, signal }) =>
      request<Revision[]>(path + '?limit=' + (pageSize + 1) + '&before=' + pageParam, 'GET', undefined, signal),
    getNextPageParam: page => page.length > pageSize ? page[pageSize - 1].version : undefined,
    gcTime: 0,
  })
  const revisions = history.data?.pages.flatMap(page => page.slice(0, pageSize)) ?? []
  return <section className="card-history">
    <button className="under" autoFocus onClick={leave}><ArrowLeft size={16} />{t('toCards')}</button>
    <article className="current-text">
      <strong>{t('currentText', { version: current.version })}</strong>
      <Preview card={current} />
    </article>
    {history.isPending ? <p>{t('loading')}</p> : revisions.length ? <>
      <p>{t('historyHint')}</p>
      {revisions.map(({ version, replacedAt, front, back, context }) =>
        <article key={version}>
          <strong>{t('previousText', { version })}</strong>
          <time dateTime={replacedAt}>{t('replacedOn', { date: reviewTime(replacedAt, i18n.language) })}</time>
          <Preview card={{ front, back, context }} />
          {front === current.front && back === current.back && context === current.context
            ? <small>{t('sameText')}</small>
            : <button className="make-card" onClick={() => select({ front, back, context })}>
              <RotateCcw size={16} />{t('useText')}
            </button>}
        </article>)}
    </> : !history.isError && <p>{t('noHistory')}</p>}
    {history.isError ? <Failure error={history.error} retry={() =>
      history.isFetchNextPageError ? history.fetchNextPage() : history.refetch()} />
      : history.hasNextPage && <button className="under" disabled={history.isFetching}
        onClick={() => history.fetchNextPage()}>{t('olderTexts')}</button>}
  </section>
}
