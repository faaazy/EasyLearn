import { allSources, CardFilters, CardTopics, type Topic, includesCard, OriginLabel, type Filter, type Origin } from './CardTopics'
import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Layers, X, Play, Compass } from 'lucide-react'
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
  const { t } = useTranslation()
  const dialog = useRef<HTMLDialogElement>(null)
  useEffect(() => {
    const node = dialog.current!
    node.showModal()
    return () => node.close()
  }, [])
  return <dialog className="vocabulary" ref={dialog} onCancel={close} aria-labelledby="deck-title">
    <header>
      <Layers size={22} />
      <h2 id="deck-title">{t('allCoursesCards')}</h2>
      <button onClick={close} aria-label={t('close')}><X size={20} /></button>
    </header>
    <DeckBody courses={courses} />
  </dialog>
}

export function PracticePage({ courses }: { courses: Course[] }) {
  const { t } = useTranslation()
  return <section className="practice-page vocabulary">
    <h1>{t('practiceCards')}</h1>
    <DeckBody courses={courses} page />
  </section>
}

function DeckBody({ courses, page = false }: { courses: Course[]; page?: boolean }) {
  const { t, i18n } = useTranslation()
  const [today, setToday] = useState(!page)
  const [course, setCourse] = useState('all')
  const [choosing, setChoosing] = useState(false)
  const [session, setSession] = useState<StudyCard[] | null>(null)
  const query = useQuery({
    queryKey: ['cards'],
    queryFn: ({ signal }) => request<StudyCard[]>('cards', 'GET', undefined, signal),
    gcTime: 0,
  })
  const names = new Map(courses.map(c => [c.id, c.title]))
  const [filter, setFilter] = useState<Filter>(allSources)
  const all = query.data ?? []
  const now = useReviewClock(all)
  const scoped = course === 'all' ? all : all.filter(card => card.courseId === course)
  const cards = scoped.filter(card => includesCard(card, filter))
  const due = cards.filter(c => !c.dueAt || Date.parse(c.dueAt) <= now.getTime())
  const later = cards.filter(c => reviewTiming(c.dueAt, now) === 'laterToday')
    .sort((a, b) => Date.parse(a.dueAt!) - Date.parse(b.dueAt!))
  const visible = today ? [...due, ...later] : cards
  const ready = today ? due : cards
  const topicCourse = course === 'all' && courses.length === 1 ? courses[0].id : course
  const path = 'courses/' + topicCourse + '/cards'
  const topics = useQuery({
    queryKey: [path + '/topics'], enabled: page && topicCourse !== 'all', gcTime: 0,
    queryFn: ({ signal }) => request<Topic[]>(path + '/topics', 'GET', undefined, signal),
  })
  if (session) return <CardPractice cards={session} courses={names} leave={() => setSession(null)} />
  if (query.isPending) return <p>{t('loading')}</p>
  if (query.isError) return <Failure error={query.error} retry={query.refetch} />
  if (!page && !all.length) return <p>{t('automaticHint')}</p>
  if (choosing) return <div className="panel practice-settings">
    <CardTopics path={path} topics={topics.data ?? []} leave={() => setChoosing(false)}
      select={topic => {
        setChoosing(false)
        setFilter({ source: 'topic', topic })
        setToday(false)
      }} />
  </div>
  const preview = page ? ready : visible
  return <div className={page ? 'practice-layout' : undefined}>
    <div className={page ? 'panel practice-settings' : undefined}>
      {page && <label>{t('practiceCourse')}
        <select value={course} onChange={event => {
          setCourse(event.target.value)
          setFilter(allSources)
        }}>
          <option value="all">{t('practiceAll')}</option>
          {courses.map(c => <option key={c.id} value={c.id}>{c.title}</option>)}
        </select>
      </label>}
      <CardFilters cards={scoped} filter={filter} change={setFilter} tabs={page} catalog={topics.data} />
      <div className="word-tools review-tabs">
        <button aria-pressed={today} onClick={() => setToday(true)}>
          {t(page ? 'practiceNow' : 'dueToday')} · {due.length + (page ? 0 : later.length)}
        </button>
        <button aria-pressed={!today} onClick={() => setToday(false)}>
          {t(page ? 'practiceAnytime' : 'allDeck')} · {cards.length}
        </button>
      </div>
      {ready.length ? <>
        {ready.some(card => card.occurrences >= 2) && <p>{t('frequentFirst')}</p>}
        <button className="primary practice-start" onClick={() => {
          if (page) window.scrollTo(0, 0)
          setSession(ready)
        }}>
          {page && <Play size={17} />}{t(page ? 'beginTopic' : 'practiceCards')} · {ready.length}
        </button>
      </> : <p role="status">{t(cards.length ? page ? 'practiceNoDue' : 'caughtUp'
        : !scoped.length && filter.source === 'all' ? 'practiceEmpty' : 'emptySource')}</p>}
      {page && topics.isError && <Failure error={topics.error} retry={topics.refetch} />}
      {page && !!topics.data?.length && <button className="under topic-shortcut" onClick={() => setChoosing(true)}>
        <Compass size={17} />{t('startTopic')}
      </button>}
      {page && !courses.length && <a className="under" href="#/courses">{t('courses')}</a>}
      {page && topicCourse === 'all' && courses.length > 1 && (filter.source === 'topic' || !all.length)
        && <p className="auto-hint">{t('chooseTopicCourse')}</p>}
    </div>
    {!!preview.length && <div className={page ? 'panel practice-preview' : undefined}>
      {page && <h2><Layers size={21} />{t('practicePreview')}</h2>}
        <ul>{preview.map(card => <li key={card.courseId + '/' + card.id}>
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
    </div>}
  </div>
}
