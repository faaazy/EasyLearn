import { useEffect, useMemo, useRef, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { request, type Course } from '../api'
import { Failure } from '../shared'
import type { Selection } from './reader.worker'
import RestoreTask from './RestoreTask'
import RestoreMethod from './RestoreMethod'

type Cursor = { id: string; nextOffset: number }
type Phase = 'idle' | 'loading' | 'ready' | 'saving' | 'paused' | 'done'
const batchSize = 50
const newCourse = 'new'
const titleLimit = 120

function suggestedTitle(title: string) {
  // Avoid splitting a surrogate pair at the API's UTF-16 length limit.
  return title.replace(/[\r\n\0]+/g, ' ').trim().slice(0, titleLimit).replace(/[\uD800-\uDBFF]$/, '')
}

function prepare(data: Selection) {
  const messages = data.messages.filter(({ role }) => role === 'user' || role === 'assistant')
  if (!messages.length) return { messages, issue: 'noText' }
  const ids = new Set<string>()
  for (const { id, text } of messages) {
    if (ids.has(id) || id.includes('\0') || text.includes('\0')) return { messages, issue: 'invalidEntry' }
    if (id.length > 128 || text.length > 64_000) return { messages, issue: 'saveLimit' }
    ids.add(id)
  }
  if (data.id.length > 128 || data.branch.length > 128) return { messages, issue: 'saveLimit' }
  if (data.id.includes('\0') || data.branch.includes('\0')) return { messages, issue: 'invalidEntry' }
  return { messages }
}

export default function SaveBranch({ data }: { data: Selection }) {
  const { t, i18n } = useTranslation('import')
  const client = useQueryClient()
  const [courses, setCourses] = useState<Course[]>()
  const [courseId, setCourseId] = useState('')
  const [title, setTitle] = useState('')
  const [language, setLanguage] = useState('ru')
  const [created, setCreated] = useState<Course>()
  const requestId = useRef<string | null>(null)
  const [approved, setApproved] = useState(false)
  const [cursor, setCursor] = useState<Cursor>()
  const [phase, setPhase] = useState<Phase>('idle')
  const [error, setError] = useState<Error>()
  const controller = useRef<AbortController | null>(null)
  useEffect(() => () => controller.current?.abort(), [])

  const { messages, issue } = useMemo(() => prepare(data), [data])
  const total = messages.length
  const skipped = total < data.messages.length
  const incomplete = skipped || data.warnings.length > 0
  const creating = courseId === newCourse && !created

  async function run(action: 'loading' | 'saving') {
    controller.current = new AbortController()
    const { signal } = controller.current
    setError(undefined)
    setPhase(action)
    try {
      if (action === 'loading') {
        const list = await request<Course[]>('courses', 'GET', undefined, signal)
        if (signal.aborted) return
        setCourses(list)
        setCourseId(list[0]?.id ?? newCourse)
        setTitle(suggestedTitle(data.title))
        setLanguage(i18n.language === 'en' ? 'en' : 'ru')
        setPhase('ready')
        return
      }
      let target = created?.id ?? courseId
      if (creating) {
        // The server may have committed the course even if the response was lost.
        requestId.current ??= crypto.randomUUID()
        const course = await request<Course>('courses', 'POST', {
          title: title.trim(),
          studyLanguage: 'en',
          explanationLanguage: language,
          clientRequestId: requestId.current,
        }, signal)
        if (signal.aborted) return
        setCreated(course)
        client.setQueryData(['courses'], [course, ...(courses ?? [])])
        target = course.id
      }
      // Only a confirmed batch in this preview proves that its content matches.
      let offset = cursor?.nextOffset ?? 0
      const { id } = cursor ?? await request<Cursor>('courses/' + target + '/imports', 'POST', {
        externalChatId: data.id,
        branchId: data.branch,
        total,
        incomplete,
        confirmedIncomplete: approved,
      }, signal)
      while (!signal.aborted && offset < total) {
        const batch = messages.slice(offset, offset + batchSize)
        const result = await request<Cursor>('imports/' + id + '/batches', 'POST', {
          offset, messages: batch,
        }, signal)
        if (signal.aborted) return
        if (result.id !== id || result.nextOffset !== offset + batch.length) throw new Error('conflict')
        offset = result.nextOffset
        setCursor(result)
      }
      if (!signal.aborted) setPhase('done')
    } catch (reason) {
      if (signal.aborted) return
      setError(reason as Error)
      setPhase(action === 'loading' ? 'idle' : 'paused')
    }
  }

  function cancel() {
    controller.current?.abort()
    setError(undefined)
    if (phase === 'saving') return setPhase('paused')
    requestId.current = null
    setCreated(undefined)
    setApproved(false)
    setCursor(undefined)
    setCourses(undefined)
    setPhase('idle')
  }

  if (issue) return <p role="alert">{t(issue)}</p>
  if (phase === 'done') {
    const course = created?.title ?? courses?.find((item) => item.id === courseId)?.title
    return (
      <>
        <p role="status">{t('saved', { course })}</p>
        <RestoreTask importId={cursor!.id} />
        <RestoreMethod importId={cursor!.id} />
      </>
    )
  }
  if (phase === 'idle') {
    return (
      <div>
        <button className="primary" onClick={() => run('loading')}>{t('saveBranch')}</button>
        {error && <Failure error={error} retry={() => run('loading')} />}
      </div>
    )
  }
  const locked = phase === 'saving' || phase === 'paused'
  return (
    <div className="save-branch">
      {!courses ? (
        <p role="status">{t('loadCourses')}</p>
      ) : (
        <>
          <label>
            {t('course')}
            <select disabled={locked} value={courseId} onChange={(e) => setCourseId(e.target.value)}>
              {courses.map(({ id, title }) => <option key={id} value={id}>{title}</option>)}
              <option value={newCourse}>{created?.title ?? t('newCourse')}</option>
            </select>
          </label>
          {creating && (
            <fieldset disabled={locked} className="import-course">
              <label>
                {t('translation:title')}
                <input required autoComplete="off" spellCheck={false} maxLength={titleLimit}
                  value={title} onChange={(e) => setTitle(e.target.value)} />
              </label>
              <label>
                {t('translation:study')}
                <select>
                  <option value="en">{t('translation:en')}</option>
                </select>
              </label>
              <label>
                {t('translation:explain')}
                <select value={language} onChange={(e) => setLanguage(e.target.value)}>
                  <option value="ru">{t('translation:ru')}</option>
                  <option value="en">{t('translation:en')}</option>
                </select>
              </label>
              <p>{t('createScope')}</p>
            </fieldset>
          )}
          <p>{t('scope', { total })}</p>
          <p>{t('private')}</p>
          {skipped && <p>{t('excluded')}</p>}
          {incomplete && (
            <label className="save-approval">
              <input type="checkbox" disabled={locked} checked={approved}
                onChange={(e) => setApproved(e.target.checked)} />
              {t('approve')}
            </label>
          )}
          {locked && <p role="status">{t('progress', { offset: cursor?.nextOffset ?? 0, total })}</p>}
          {error && <Failure error={error} />}
          {phase === 'paused' && (
            <p>{created
              ? t('createdPaused', { course: created.title })
              : t(creating ? 'creationPaused' : 'paused')}</p>
          )}
        </>
      )}
      <div className="import-actions">
        {courses && phase !== 'saving' && (
          <button
            className="primary"
            disabled={(creating && !title.trim()) || (incomplete && !approved)}
            onClick={() => run('saving')}
          >
            {phase === 'paused' ? t('translation:retry') : t('confirm')}
          </button>
        )}
        <button onClick={cancel}>{t('cancel')}</button>
      </div>
    </div>
  )
}
