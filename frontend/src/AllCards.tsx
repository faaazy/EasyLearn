import { allSources, CardFilters, includesCard, OriginLabel, type Filter, type Origin } from './CardTopics'
import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Layers, X } from 'lucide-react'
import { request, type Course } from './api'
import { Failure } from './shared'
import { reviewTime, reviewTiming, useReviewClock } from './reviews'
import CardPractice, { type PracticeCard } from './CardPractice'

type StudyCard = Origin & PracticeCard & { occurrences: number }

export default function AllCards({ courses }: { courses: Course[] }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  return <>
    <button className="all-cards" aria-haspopup="dialog" onClick={() => setOpen(true)}>
      <Layers size={18} />{t('allCards')}
    </button>
    {open && <Deck courses={courses} close={() => setOpen(false)} />}
  </>
}

function Deck({ courses, close }: { courses: Course[]; close: () => void }) {
  const { t, i18n } = useTranslation()
  const [today, setToday] = useState(true)
  const dialog = useRef<HTMLDialogElement>(null)
  const [session, setSession] = useState<StudyCard[] | null>(null)
  const query = useQuery({
    queryKey: ['cards'],
    queryFn: ({ signal }) => request<StudyCard[]>('cards', 'GET', undefined, signal),
    gcTime: 0,
  })
  useEffect(() => {
    const node = dialog.current!
    node.showModal()
    return () => node.close()
  }, [])
  const names = new Map(courses.map(c => [c.id, c.title]))
  const [filter, setFilter] = useState<Filter>(allSources)
  const all = query.data ?? []
  const now = useReviewClock(all)
  const cards = all.filter(card => includesCard(card, filter))
  const due = cards.filter(c => !c.dueAt || Date.parse(c.dueAt) <= now.getTime())
  const later = cards.filter(c => reviewTiming(c.dueAt, now) === 'laterToday')
    .sort((a, b) => Date.parse(a.dueAt!) - Date.parse(b.dueAt!))
  const visible = today ? [...due, ...later] : cards
  const queue = today ? due : cards
  return <dialog className="vocabulary" ref={dialog} onCancel={close} aria-labelledby="deck-title">
    <header>
      <Layers size={22} />
      <h2 id="deck-title">{t('allCoursesCards')}</h2>
      <button onClick={close} aria-label={t('close')}><X size={20} /></button>
    </header>
    {session ? <CardPractice cards={session} courses={names} leave={() => setSession(null)} />
      : query.isPending ? <p>{t('loading')}</p>
      : query.isError ? <Failure error={query.error} retry={query.refetch} />
      : !all.length ? <p>{t('automaticHint')}</p>
      : <>
        <CardFilters cards={all} filter={filter} change={setFilter} />
        <div className="word-tools review-tabs">
          <button aria-pressed={today} onClick={() => setToday(true)}>{t('dueToday')} · {due.length + later.length}</button>
          <button aria-pressed={!today} onClick={() => setToday(false)}>{t('allDeck')} · {cards.length}</button>
        </div>
        {queue.length ? queue.some(card => card.occurrences >= 2) && <p>{t('frequentFirst')}</p>
          : <p role="status">{t(cards.length ? 'caughtUp' : 'emptySource')}</p>}
        {!!queue.length &&
        <button className="primary practice-start" onClick={() => setSession(queue)}>
          {t('practiceCards')} · {queue.length}
        </button>}
        <ul>{visible.map(card => <li key={card.courseId + '/' + card.id}>
          <div>
            <p className="deck-course">{names.get(card.courseId)}</p>
            <OriginLabel card={card} />
            <h3>{card.front}</h3>
            <p className="deck-course">
              {t(reviewTiming(card.dueAt, now))}
              {card.dueAt && <time dateTime={card.dueAt}> · {reviewTime(card.dueAt, i18n.language)}</time>}
            </p>
            {card.occurrences >= 2 && <span className="frequent-label">{t('frequentMistake')}</span>}
          </div>
        </li>)}</ul>
      </>}
  </dialog>
}
