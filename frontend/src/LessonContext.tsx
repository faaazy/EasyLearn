import { useEffect, useId, useRef, useState } from 'react'
import { ListTree, LockKeyhole, X } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { request, type Course, type Kind, type Message } from './api'
import { Failure } from './shared'
import Usage from './Usage'
import './lesson-context.css'

type Context = Pick<Course, 'studyLanguage' | 'explanationLanguage'> & {
  kind: Kind
  method: string
  methodVersion: number
  lastTask: string | null
  history: Pick<Message, 'role' | 'text'>[]
  externalAllowed: false
  budgetUsd: 0
}

export default function LessonContext({ conversationId }: { conversationId: string }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  return (
    <>
      <button className="context-trigger" aria-haspopup="dialog" onClick={() => setOpen(true)}>
        <ListTree size={16} aria-hidden="true" />
        {t('lessonContext')}
      </button>
      {open && (
        <ContextDialog key={conversationId} conversationId={conversationId} close={() => setOpen(false)} />
      )}
    </>
  )
}

function ContextDialog({ conversationId, close }: { conversationId: string; close: () => void }) {
  const { t } = useTranslation()
  const heading = useId()
  const [active, setActive] = useState('overview')
  const tabs = ['overview', 'usage']
  const dialog = useRef<HTMLDialogElement>(null)
  const [data, setData] = useState<Context>()
  const [error, setError] = useState<Error>()
  const [attempt, setAttempt] = useState(0)

  useEffect(() => { dialog.current?.showModal() }, [])
  useEffect(() => {
    const controller = new AbortController()
    const { signal } = controller
    request<Context>('conversations/' + conversationId + '/lesson-context', 'GET', undefined, signal)
      .then((context) => {
        if (signal.aborted) return
        if (context.externalAllowed !== false || context.budgetUsd !== 0) throw new Error('unavailable')
        setData(context)
      })
      .catch((reason) => {
        if (!signal.aborted) setError(reason)
      })
    return () => controller.abort()
  }, [conversationId, attempt])

  return (
    <dialog ref={dialog} className="lesson-context" aria-labelledby={heading} onClose={close}>
      <div className="context-heading">
        <h3 id={heading}>{t('lessonContext')}</h3>
        <button aria-label={t('close')} onClick={() => dialog.current?.close()}><X size={20} /></button>
      </div>
      <div role="tablist" aria-labelledby={heading} className="context-tabs">
        {tabs.map((tab) => (
          <button key={tab} role="tab" id={heading + tab} aria-controls={heading + tab + '-panel'}
            aria-selected={active === tab} tabIndex={active === tab ? 0 : -1}
            onClick={() => setActive(tab)}
            onKeyDown={(event) => {
              if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return
              event.preventDefault()
              const next = event.key === 'Home' ? 'overview' : event.key === 'End' ? 'usage'
                : tab === 'overview' ? 'usage' : 'overview'
              setActive(next)
              document.getElementById(heading + next)?.focus()
            }}>
            {t(tab)}
          </button>
        ))}
      </div>
      <div role="tabpanel" id={heading + 'overview-panel'} aria-labelledby={heading + 'overview'}
        hidden={active !== 'overview'} tabIndex={0}>
        {error ? (
          <Failure error={error} retry={() => {
            setError(undefined)
            setAttempt(attempt + 1)
          }} />
        ) : data ? (
          <ContextDetails data={data} />
        ) : (
          <p role="status">{t('loading')}</p>
        )}
      </div>
      <div role="tabpanel" id={heading + 'usage-panel'} aria-labelledby={heading + 'usage'}
        hidden={active !== 'usage'} tabIndex={0}>
        {active === 'usage' && <Usage conversationId={conversationId} />}
      </div>
    </dialog>
  )
}

function ContextDetails({ data }: { data: Context }) {
  const { t } = useTranslation()
  return (
    <div className="context-details">
      <div className="context-policy">
        <LockKeyhole size={18} aria-hidden="true" />
        <div>
          <strong>{t('externalBlocked')}</strong>
          <p>{t('mode')} · {t('contextBudget', { amount: data.budgetUsd })}</p>
        </div>
      </div>
      <dl>
        <div><dt>{t('contextThread')}</dt><dd>{t(data.kind)}</dd></div>
        <div><dt>{t('study')}</dt><dd>{t(data.studyLanguage)}</dd></div>
        <div><dt>{t('explain')}</dt><dd>{t(data.explanationLanguage)}</dd></div>
      </dl>
      <div>
        <strong>{t('contextMethod', { version: data.methodVersion })}</strong>
        <p>{data.method || t('contextNoMethod')}</p>
      </div>
      <div>
        <strong>{t('contextTask')}</strong>
        <p>{data.lastTask || t('contextNoTask')}</p>
      </div>
      <div>
        <strong>{t('contextHistory')}</strong>
        {data.history.length ? (
          <ol>
            {data.history.map(({ role, text }, index) => (
              <li key={index}>
                <strong>{t(role === 'user' ? 'you' : 'demo')}</strong>
                <p>{text}</p>
              </li>
            ))}
          </ol>
        ) : <p>{t('contextNoHistory')}</p>}
      </div>
    </div>
  )
}
