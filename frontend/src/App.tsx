import { PracticePage } from './AllCards'
import { secured } from './session'
import { useActivity, type Activity } from './activity'
import { useEffect, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Plus, X } from 'lucide-react'
import CourseBackup from './CourseBackup'
import Today, { Book } from './Today'
import { Header } from './Header'
import { useTranslation } from 'react-i18next'
import { kinds, request, type Course, type Conversation } from './api'
import { Badge, Failure } from './shared'
import ImportPage from './import/ImportPage'
import Workspace from './Workspace'

function Courses({ courses, coverFor }: { courses: Course[]; coverFor: Activity['coverFor'] }) {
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
        <CourseBackup courses={courses} />
        <button className="primary" onClick={() => dialog.current?.showModal()}>
          <Plus size={19} />
          {t('new')}
        </button>
      </div>
      <div className="library">
        {courses.map((course) => (
          <article key={course.id} className="card courseCard">
            <div className={'coverArt ' + coverFor(course.id)}>
              <Book course={course} kind="lesson" />
            </div>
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

export default function App({ signOut }: { signOut?: () => void }) {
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
  const importing = page === 'import'
  const { t } = useTranslation()
  const practice = page === 'practice'
  const today = !practice && !importing && page !== 'courses'
  const courses = useQuery({
    queryKey: ['courses'],
    // AuthGate already fetched the courses for this session.
    refetchOnMount: !secured,
    enabled: !importing,
    refetchOnWindowFocus: secured,
    queryFn: ({ signal }) => request<Course[]>('courses', 'GET', undefined, signal),
  })
  const activity = useActivity(!importing)
  const { query, save } = activity
  const recent = activity.recent?.courseId
  const lastKind = activity.recent?.kind
  const previous = courses.data?.find((c) => c.id === recent) ?? courses.data?.[0]
  const course = today ? previous : courses.data?.find((c) => c.id === id)
  const kind =
    kinds.find((k) => k === (today && course?.id === recent ? lastKind : branch)) ?? 'lesson'
  const threads = useQuery({
    queryKey: ['threads', course?.id],
    enabled: !importing && !practice && !!course && (!today || !secured || !!query.data),
    queryFn: ({ signal }) =>
      request<Conversation[]>('courses/' + course!.id + '/conversations', 'GET', undefined, signal),
  })
  const active = threads.data?.find((x) => x.kind === kind)
  const opened = page === 'courses' && active ? course?.id : undefined
  useEffect(() => {
    if (opened) activity.change({ type: 'recent', courseId: opened, kind })
  }, [opened, kind])
  return (
    <>
      <Header
        signOut={signOut}
        today={today}
        practice={practice}
        importing={importing}
        recent={importing ? previous : (course ?? previous)}
        lastKind={course && !importing ? kind : (kinds.find((k) => k === lastKind) ?? 'lesson')}
      />
      <main className="shell">
        {!importing && query.isRefetchError && <Failure error={query.error} retry={query.refetch} />}
        {!importing && save.error && <Failure error={save.error} />}
        {importing ? (
          <ImportPage />
        ) : courses.isPending ? (
          <p>{t('loading')}</p>
        ) : courses.isError && !courses.data ? (
          <Failure error={courses.error} retry={courses.refetch} />
        ) : practice ? (
          <PracticePage courses={courses.data} />
        ) : secured && query.isPending ? (
          <p>{t('loading')}</p>
        ) : secured && query.isError && !query.data ? (
          <Failure error={query.error} retry={query.refetch} />
        ) : !course ? (
          <Courses coverFor={activity.coverFor} courses={courses.data} />
        ) : threads.isPending ? (
          <p>{t('loading')}</p>
        ) : threads.isError ? (
          <Failure error={threads.error} retry={threads.refetch} />
        ) : today ? (
          <Today courses={courses.data} activity={activity} key={course.id + kind} course={course} kind={kind} threads={threads.data} />
        ) : active ? (
          <Workspace key={course.id} course={course} active={active} />
        ) : (
          <p>{t('missing')}</p>
        )}
      </main>
    </>
  )
}
