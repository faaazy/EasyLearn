import { useEffect, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  ArrowRight,
  ArrowUpRight,
  Bookmark,
  CalendarDays,
  Images,
  Import,
  LibraryBig,
  Plus,
  Sun,
  X,
} from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { kinds, request, type Course, type Conversation, type Kind } from './api'
import { Badge, Failure } from './shared'
import ImportPage from './import/ImportPage'
import Workspace from './Workspace'

export function Header({ today, importing }: { today: boolean; importing?: boolean }) {
  const { t, i18n } = useTranslation()
  return (
    <header className="topbar">
      <div className="shell">
        <a className="brand" href="#/">
          <img src="/mark.svg" width="42" alt="" />
          EasyLearn
        </a>
        <nav>
          <a aria-current={today ? 'page' : undefined} href="#/">
            <Sun />
            {t('today')}
          </a>
          <a aria-current={!today && !importing ? 'page' : undefined} href="#/courses">
            <LibraryBig />
            {t('courses')}
          </a>
          <a aria-current={importing ? 'page' : undefined} href="#/import">
            <Import />
            {t('import')}
          </a>
        </nav>
        <div role="group" aria-label={t('language')} className="languages">
          {['ru', 'en'].map((lang) => (
            <button
              key={lang}
              aria-pressed={i18n.language === lang}
              onClick={() => i18n.changeLanguage(lang)}
            >
              {lang.toUpperCase()}
            </button>
          ))}
        </div>
      </div>
    </header>
  )
}

function coverFor(courseId: string) {
  return localStorage.getItem('cover/' + courseId) === 'lake' ? 'lake' : 'london'
}

function Today({ course, kind, threads }: { course: Course; kind: Kind; threads: Conversation[] }) {
  const { t, i18n } = useTranslation()
  const date = new Intl.DateTimeFormat(i18n.language, {
    weekday: 'long',
    month: 'long',
    day: 'numeric',
  })
  const taskFor = (branch: Kind) => threads.find((thread) => thread.kind === branch)?.lastTask
  const [cover, setCover] = useState(() => coverFor(course.id))
  const switchCover = () => {
    const next = cover === 'lake' ? 'london' : 'lake'
    localStorage.setItem('cover/' + course.id, next)
    setCover(next)
  }
  return (
    <>
      <div className="section">
        <h1>{t('today')}</h1>
        <span className="date">
          <CalendarDays size={18} />
          <span>{date.format(new Date())}</span>
        </span>
      </div>
      <article className={'hero ' + cover}>
        <div className="heroText">
          <div className="eyebrow">
            <Bookmark size={16} fill="currentColor" />
            <span className="courseLabel">{t('current')} ·</span>
            {t(kind)}
          </div>
          <h2 className="line-clamp-2" title={course.title}>
            {course.title}
          </h2>
          <p className="line-clamp-3">{taskFor(kind) || t(kind + 'Hint')}</p>
          <a className="primary" href={'#/courses/' + course.id + '/' + kind}>
            {t('next')}
            <ArrowRight size={19} />
          </a>
        </div>
        <button
          className="coverButton"
          aria-label={t('cover')}
          title={t('cover')}
          onClick={switchCover}
        >
          <Images size={19} />
        </button>
      </article>
      <div className="section">
        <h2>{t('threads')}</h2>
        <a href="#/courses">
          {t('all')}
          <ArrowRight size={17} />
        </a>
      </div>
      <div className="cards">
        {kinds.map((k) => (
          <a className={'card threadCard ' + k} key={k} href={'#/courses/' + course.id + '/' + k}>
            <img className="spot" src={'/' + k + '.svg'} alt="" width="90" height="68" />
            <span className="jump">
              <ArrowUpRight size={20} />
            </span>
            <div className="threadCopy">
              <h3>{t(k)}</h3>
              <p className="line-clamp-2">
                {k === kind ? t(k + 'Hint') : taskFor(k) || t(k + 'Hint')}
              </p>
            </div>
            {k === kind && (
              <span className="current">
                <span />
                {t('active')}
              </span>
            )}
          </a>
        ))}
      </div>
    </>
  )
}

function Courses({ courses }: { courses: Course[] }) {
  const { t, i18n } = useTranslation()
  const dialog = useRef<HTMLDialogElement>(null)
  const client = useQueryClient()
  const create = useMutation({
    mutationFn: (data: FormData) => request<Course>('courses', 'POST', Object.fromEntries(data)),
    onSuccess(course) {
      client.setQueryData<Course[]>(['courses'], (list) => [course, ...(list || [])])
      dialog.current?.close()
      location.hash = '/courses/' + course.id + '/lesson'
    },
  })
  return (
    <>
      <div className="section">
        <h1>{t('courses')}</h1>
        <button className="primary" onClick={() => dialog.current?.showModal()}>
          <Plus size={19} />
          {t('new')}
        </button>
      </div>
      <div className="library">
        {courses.map((course) => (
          <article key={course.id} className="card courseCard">
            <div className={'coverArt ' + coverFor(course.id)} />
            <div className="courseCopy">
              <div className="eyebrow">{t(course.studyLanguage)}</div>
              <h2>
                <a href={'#/courses/' + course.id + '/lesson'}>{course.title}</a>
              </h2>
              <p>
                {t('explain')} · {t(course.explanationLanguage)}
              </p>
              <div className="shortcuts">
                {kinds.map((k) => (
                  <a key={k} href={'#/courses/' + course.id + '/' + k}>
                    <Badge kind={k} />
                    {t(k)}
                  </a>
                ))}
              </div>
            </div>
          </article>
        ))}
      </div>
      <dialog ref={dialog} aria-labelledby="create">
        <form
          className="grid gap-5"
          onSubmit={(event) => {
            event.preventDefault()
            create.mutate(new FormData(event.currentTarget))
          }}
        >
          <div className="flex justify-between">
            <h2 id="create">{t('new')}</h2>
            <button type="button" aria-label={t('cancel')} onClick={() => dialog.current?.close()}>
              <X />
            </button>
          </div>
          <label>
            {t('title')}
            <input autoFocus required pattern=".*\S.*" name="title" maxLength={120} />
          </label>
          <label>
            {t('study')}
            <select name="studyLanguage">
              <option value="en">{t('en')}</option>
            </select>
          </label>
          <label>
            {t('explain')}
            <select name="explanationLanguage" defaultValue={i18n.language}>
              <option value="ru">{t('ru')}</option>
              <option value="en">{t('en')}</option>
            </select>
          </label>
          {create.error && <Failure error={create.error} />}
          <button disabled={create.isPending} className="primary">
            {t('create')}
          </button>
        </form>
      </dialog>
    </>
  )
}

export default function App() {
  const [hash, setHash] = useState(location.hash)
  useEffect(() => {
    const changed = () => {
      setHash(location.hash)
      window.scrollTo(0, 0)
    }
    window.addEventListener('hashchange', changed)
    return () => window.removeEventListener('hashchange', changed)
  }, [])
  const [, page, id, branch] = hash.split('/')
  if (page === 'import')
    return (
      <>
        <Header today={false} importing />
        <main className="shell">
          <ImportPage />
        </main>
      </>
    )
  return <Learning page={page} id={id} branch={branch} />
}

function Learning({ page, id, branch }: { page: string; id: string; branch: string }) {
  const { t } = useTranslation()
  const today = page !== 'courses'
  const courses = useQuery({
    queryKey: ['courses'],
    queryFn: ({ signal }) => request<Course[]>('courses', 'GET', undefined, signal),
  })
  const [recent, lastKind] = (localStorage.getItem('recent') || '').split('/')
  const course =
    courses.data?.find((c) => c.id === (today ? recent : id)) ??
    (today ? courses.data?.[0] : undefined)
  const kind =
    kinds.find((k) => k === (today && course?.id === recent ? lastKind : branch)) ?? 'lesson'
  const threads = useQuery({
    queryKey: ['threads', course?.id],
    enabled: !!course,
    queryFn: ({ signal }) =>
      request<Conversation[]>('courses/' + course!.id + '/conversations', 'GET', undefined, signal),
  })
  useEffect(() => {
    if (!today && course) localStorage.setItem('recent', course.id + '/' + kind)
  }, [course, kind, today])
  const active = threads.data?.find((x) => x.kind === kind)
  return (
    <>
      <Header today={today} />
      <main className="shell">
        {courses.isPending ? (
          <p>{t('loading')}</p>
        ) : courses.isError ? (
          <Failure error={courses.error} retry={courses.refetch} />
        ) : !course ? (
          <Courses courses={courses.data} />
        ) : threads.isPending ? (
          <p>{t('loading')}</p>
        ) : threads.isError ? (
          <Failure error={threads.error} retry={threads.refetch} />
        ) : today ? (
          <Today key={course.id} course={course} kind={kind} threads={threads.data} />
        ) : active ? (
          <Workspace key={course.id} course={course} active={active} />
        ) : (
          <p>{t('missing')}</p>
        )}
      </main>
    </>
  )
}
