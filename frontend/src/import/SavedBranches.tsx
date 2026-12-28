import { useState } from 'react'
import { useInfiniteQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { request } from '../api'
import { Failure } from '../shared'
import RestoreTask from './RestoreTask'
import RestoreMethod from './RestoreMethod'
import type { Entry } from './parse'

type Saved = { id: string; course: string; total: number; incomplete: boolean; excerpt: string }
type History = { messages: Entry[]; before: number | null }

export default function SavedBranches({ close }: { close: () => void }) {
  const { t } = useTranslation('import')
  const [selected, select] = useState<Saved>()
  const list = useInfiniteQuery({
    queryKey: ['savedBranches'],
    initialPageParam: 0,
    queryFn: ({ pageParam, signal }) =>
      request<Saved[]>('imports?skip=' + pageParam, 'GET', undefined, signal),
    getNextPageParam: (last, _, skip) => last.length === 20 ? skip + last.length : undefined,
    gcTime: 0,
  })
  return (
    <>
      <div><button className="under" onClick={close}>{t('back')}</button></div>
      <div className="import-grid">
        <section className="panel import-list">
          <h2>{t('library')}</h2>
          {list.isPending && <p role="status">{t('fetching')}</p>}
          {list.data?.pages[0].length === 0 && <p>{t('noneSaved')}</p>}
          {list.data?.pages.flat().map((branch) => (
            <button key={branch.id} aria-pressed={selected?.id === branch.id} onClick={() => select(branch)}>
              {branch.course} · {branch.total}
              <small>{branch.excerpt}</small>
            </button>
          ))}
          {list.error && <Failure error={list.error} retry={() => list.refetch()} />}
          {list.hasNextPage && (
            <button disabled={list.isFetching} onClick={() => list.fetchNextPage()}>{t('more')}</button>
          )}
        </section>
        {selected && <SavedHistory key={selected.id} branch={selected} />}
      </div>
    </>
  )
}

function SavedHistory({ branch }: { branch: Saved }) {
  const { t } = useTranslation('import')
  const history = useInfiniteQuery({
    queryKey: ['savedHistory', branch.id],
    initialPageParam: branch.total,
    queryFn: ({ pageParam, signal }) =>
      request<History>('imports/' + branch.id + '?before=' + pageParam, 'GET', undefined, signal),
    getNextPageParam: (page) => page.before,
    gcTime: 0,
  })
  return (
    <article className="panel import-preview">
      <h2>{branch.course}</h2>
      {branch.incomplete && <p>{t('partial')}</p>}
      <RestoreTask importId={branch.id} />
      <RestoreMethod importId={branch.id} />
      {history.isPending && <p role="status">{t('fetching')}</p>}
      {history.error && <Failure error={history.error} retry={() => history.refetch()} />}
      {history.hasNextPage && (
        <button disabled={history.isFetching} onClick={() => history.fetchNextPage()}>{t('earlier')}</button>
      )}
      {history.data?.pages.slice().reverse().flatMap((page) => page.messages).map(({ id, role, text }) => (
        <div key={id} className="import-message">
          <strong>{role === 'user' ? t('user') : 'ChatGPT'}</strong>
          <p>{text}</p>
        </div>
      ))}
    </article>
  )
}
