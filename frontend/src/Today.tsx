import type { Activity } from './activity'
import { useEffect, useState } from 'react'
import {
  ArrowRight,
  ArrowUpRight,
  CalendarDays,
  Check,
  ChevronRight,
  Images,
  Import,
} from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { kinds, type Course, type Conversation, type Kind } from './api'
import AllCards from './AllCards'
import './today.css'

export function Book({ course, kind }: { course: Course; kind: Kind }) {
  const { t } = useTranslation()
  return (
    <div className={'book ' + kind} aria-hidden="true">
      <div className="binding">
        <small>EASYLEARN &nbsp; / &nbsp; EN</small>
        <strong>{course.title}</strong>
        <svg viewBox="0 0 184 166" stroke="currentColor" fill="none">
          {kind === 'lesson' &&
            Array.from({ length: 29 }, (_, i) => (
              <ellipse
                key={i}
                cx="92"
                cy="82"
                rx={30 + i * 1.98}
                ry={76 - i * 1.7}
                transform={'rotate(' + (-46 + i * 4) + ' 92 82)'}
              />
            ))}
          {kind === 'grammar' &&
            Array.from({ length: 16 }, (_, i) => (
              <path key={i} d={`M${18 + i * 1.4} ${49 + i * 6} l60 -34 64 34 -60 34Z`} />
            ))}
          {kind === 'speaking' &&
            Array.from({ length: 23 }, (_, i) => (
              <ellipse
                key={i}
                cx={46 + i * 4.2}
                cy="83"
                rx="33"
                ry={20 + 49 * Math.sin((i * Math.PI) / 22)}
              />
            ))}
        </svg>
        <small>{t(kind)}</small>
      </div>
    </div>
  )
}

function dateKey(day: Date) {
  return [day.getFullYear(), day.getMonth() + 1, day.getDate()]
    .map((n) => String(n).padStart(2, '0')).join('-')
}

function useProgress(courseId: string, activity: Activity) {
  const [day, setDay] = useState(() => new Date())
  useEffect(() => {
    const update = () => setDay(new Date())
    const next = new Date(day.getFullYear(), day.getMonth(), day.getDate() + 1)
    const timer = setTimeout(update, Math.max(1, next.getTime() - Date.now()))
    window.addEventListener('focus', update)
    window.addEventListener('storage', update)
    return () => {
      clearTimeout(timer)
      window.removeEventListener('focus', update)
      window.removeEventListener('storage', update)
    }
  }, [day])
  const done = (date: Date, kind: Kind) => activity.done({ courseId, day: dateKey(date), kind })
  const toggle = (kind: Kind) => {
    const now = new Date()
    activity.change({ type: 'mark', courseId, kind, day: dateKey(now), done: !done(now, kind) })
    setDay(now)
  }
  const week = Array.from({ length: 7 }, (_, i) => {
    const date = new Date(
      day.getFullYear(),
      day.getMonth(),
      day.getDate() - ((day.getDay() + 6) % 7) + i,
    )
    return {
      date,
      today: dateKey(day) === dateKey(date),
      count: kinds.filter((k) => done(date, k)).length,
    }
  })
  return { day, week, toggle, done }
}

export default function Today({
  courses,
  course,
  kind,
  activity,
  threads,
}: {
  courses: Course[]
  course: Course
  kind: Kind
  activity: Activity
  threads: Conversation[]
}) {
  const { t, i18n } = useTranslation()
  const [selected, select] = useState(kind)
  const cover = activity.coverFor(course.id)
  const { day, week, toggle, done } = useProgress(course.id, activity)
  const format = (date: Date, options: Intl.DateTimeFormatOptions) =>
    date.toLocaleDateString(i18n.language, options)
  const task = (k: Kind) => threads.find((thread) => thread.kind === k)?.lastTask || t(k + 'Hint')
  const path = (k: Kind) => '#/courses/' + course.id + '/' + k
  return (
    <>
      <div className="section today-heading">
        <h1>{t('today')}</h1>
        <span className="date">
          <CalendarDays size={18} />
          <span>{format(day, { weekday: 'long', month: 'long', day: 'numeric' })}</span>
        </span>
        <AllCards courses={courses} />
      </div>
      <div className="dashboard">
        <section className="panel calendar" aria-label={t('week')}>
          <div className="row-title">
            <h2>
              {format(day, { month: 'long' })} <span>{day.getFullYear()}</span>
            </h2>
            <span role="status">
              {t('completed')}{' '}
              <b>{t('progress', { n: week.find((d) => d.today)?.count, total: kinds.length })}</b>
            </span>
          </div>
          <div className="week">
            {week.map(({ date, today, count }) => (
              <div className="day" key={dateKey(date)} aria-current={today ? 'date' : undefined}>
                <span>{format(date, { weekday: 'short' })}</span>
                <div
                  className="progress-ring"
                  role="img"
                  aria-label={
                    format(date, { month: 'long', day: 'numeric' }) +
                    ' · ' +
                    t('progress', { n: count, total: kinds.length })
                  }
                >
                  <svg viewBox="0 0 40 40" aria-hidden="true">
                    <circle cx="20" cy="20" r="18" />
                    {count > 0 && (
                      <circle
                        className="arc"
                        cx="20"
                        cy="20"
                        r="18"
                        pathLength="100"
                        strokeDasharray={(100 * count) / kinds.length + ' 100'}
                      />
                    )}
                  </svg>
                  {date.getDate()}
                </div>
              </div>
            ))}
          </div>
        </section>
        <section className="panel tasks">
          <div className="row-title">
            <h2>{t('tasks')}</h2>
            <a href="#/courses">
              {t('all')}
              <ChevronRight size={16} />
            </a>
          </div>
          {kinds.map((k) => (
            <div key={k} className="task" data-selected={k === selected}>
              <button
                className="tick"
                disabled={activity.save.isPending}
                aria-label={t('mark') + ' · ' + t(k)}
                aria-pressed={done(day, k)}
                onClick={() => toggle(k)}
              >
                <span>{done(day, k) && <Check size={15} />}</span>
              </button>
              <button className="pick-task" aria-pressed={selected === k} onClick={() => select(k)}>
                <strong>{t(k)}</strong>
                <span>{task(k)}</span>
              </button>
              <a aria-label={t('openTask') + ' · ' + t(k)} href={path(k)}>
                {selected === k ? <ArrowUpRight size={19} /> : <ChevronRight size={18} />}
              </a>
            </div>
          ))}
        </section>
        <a className="panel import-link" href="#/import">
          <span>
            <Import size={23} />
          </span>
          <div>
            <strong>{t('bring')}</strong>
            <p>{t('localPreview')}</p>
          </div>
          <ArrowRight size={19} />
        </a>
        <article className={'panel hero ' + cover}>
          <div className="book-stage">
            <Book course={course} kind={selected} />
          </div>
          <button
            className="coverButton"
            disabled={activity.save.isPending}
            aria-label={t('cover')}
            title={t('cover')}
            onClick={() => {
              const next = cover === 'lake' ? 'london' : 'lake'
              activity.change({ type: 'cover', courseId: course.id, cover: next })
            }}
          >
            <Images size={18} />
          </button>
          <div className="hero-text" aria-live="polite">
            <div className="eyebrow">
              {t(course.studyLanguage)} <span /> {t(selected)}
            </div>
            <h2>{course.title}</h2>
            <p>{task(selected)}</p>
            <a className="primary" href={path(selected)}>
              {t('next')}
              <ArrowRight size={19} />
            </a>
          </div>
        </article>
      </div>
    </>
  )
}
