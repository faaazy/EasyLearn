import { useEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import {
  Archive,
  ArrowRight,
  ClipboardPaste,
  FolderOpen,
  LockKeyhole,
  MessagesSquare,
  X,
} from 'lucide-react'
import sample from '../../fixtures/hotel-demo.json?raw'
import type { Reply, Request, Selection, Summary } from './reader.worker'
import SaveBranch from './SaveBranch'
import SavedBranches from './SavedBranches'
import './import.css'

const pageSize = 30

export default function ImportPage() {
  const { t } = useTranslation('import')
  const input = useRef<HTMLInputElement>(null)
  const worker = useRef<Worker | null>(null)
  const [paste, setPaste] = useState(false)
  const [library, setLibrary] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [list, setList] = useState<Summary[]>([])
  const [selection, setSelection] = useState<Selection>()
  const [matches, setMatches] = useState<Set<number>>()
  const query = useRef('')

  const stop = () => {
    worker.current?.terminate()
    worker.current = null
  }
  useEffect(() => stop, [])
  function clear(reason = '') {
    stop()
    setBusy(false)
    setList([])
    setSelection(undefined)
    setError(reason)
    setPaste(false)
    query.current = ''
    setMatches(undefined)
  }
  function send(message: Request) {
    worker.current?.postMessage(message)
  }
  function load(files: File[]) {
    clear()
    setBusy(true)
    try {
      const reader = new Worker(new URL('./reader.worker.ts', import.meta.url), { type: 'module' })
      worker.current = reader
      reader.onerror = reader.onmessageerror = () => clear('failed')
      reader.onmessage = ({ data }: MessageEvent<Reply>) => {
        if (reader !== worker.current) return
        switch (data.type) {
          case 'ready':
            setBusy(false)
            setList(data.list)
            break
          case 'error':
            clear(data.reason)
            break
          case 'results':
            if (data.query === query.current) setMatches(new Set(data.indices))
            break
          case 'preview':
            setSelection(data.selected)
        }
      }
      send({ type: 'load', files })
    } catch {
      clear('failed')
    }
  }
  const loadText = (text: string) => load([new File([text], 'conversations.json')])
  if (library) {
    return (
      <section className="import-page">
        <h1>{t('title')}</h1>
        <SavedBranches close={() => setLibrary(false)} />
      </section>
    )
  }
  return (
    <section className="import-page">
      <div className="section">
        <h1>{t('title')}</h1>
        {(busy || list.length > 0) && (
          <button className="reset-import" onClick={() => clear()}>
            <X size={18} />
            {t(busy ? 'cancel' : 'clear')}
          </button>
        )}
      </div>
      <div className="privacy">
        <LockKeyhole size={20} />
        <p>
          <strong>{t('local')}. </strong>
          {t('privacy')}
        </p>
      </div>
      {busy ? (
        <p role="status">{t('loading')}</p>
      ) : list.length ? (
        <div className="import-grid">
          <ChatList
            list={list}
            matches={matches}
            selected={selection?.index}
            search={(value) => {
              query.current = value
              if (value) send({ type: 'search', query: value })
              else setMatches(undefined)
            }}
            choose={(index) => send({ type: 'select', index })}
          />
          {selection ? (
            <Preview
              key={selection.index + ':' + selection.branch}
              data={selection}
              choose={(branch) => send({ type: 'select', index: selection.index, branch })}
            />
          ) : (
            <div className="panel blank-import">
              <MessagesSquare size={34} />
              <h2>{t('choose')}</h2>
              <p>{t('pick')}</p>
            </div>
          )}
        </div>
      ) : (
        <div className="panel import-start">
          <Archive size={42} />
          <h2>{t('description')}</h2>
          <p>{t('limits')}</p>
          {error && <p role="alert">{t(error)}</p>}
          {paste ? (
            <form
              onSubmit={(event) => {
                event.preventDefault()
                loadText(event.currentTarget.raw.value)
              }}
            >
              <textarea
                name="raw"
                aria-label="JSON"
                rows={6}
                required
                autoFocus
                autoComplete="off"
                spellCheck={false}
              />
              <div className="import-actions">
                <button className="primary">{t('read')}</button>
                <button type="button" onClick={() => setPaste(false)}>
                  {t('cancel')}
                </button>
              </div>
            </form>
          ) : (
            <>
              <input
                ref={input}
                hidden
                type="file"
                accept=".zip,.json"
                multiple
                onChange={(event) => {
                  const files = Array.from(event.currentTarget.files ?? [])
                  event.currentTarget.value = ''
                  if (files.length) load(files)
                }}
              />
              <div className="import-actions">
                <button className="primary" onClick={() => input.current?.click()}>
                  <FolderOpen size={19} />
                  {t('select')}
                </button>
                <button onClick={() => setPaste(true)}>
                  <ClipboardPaste size={18} />
                  {t('paste')}
                </button>
              </div>
              <p>{t('hint')}</p>
              <button onClick={() => setLibrary(true)}>{t('library')}</button>
              <button onClick={() => loadText(sample)}>
                {t('demo')}
                <ArrowRight size={17} />
              </button>
            </>
          )}
        </div>
      )}
    </section>
  )
}

function ChatList({
  list,
  matches,
  selected,
  search,
  choose,
}: {
  list: Summary[]
  matches?: Set<number>
  selected?: number
  search: (term: string) => void
  choose: (index: number) => void
}) {
  const { t, i18n } = useTranslation('import')
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [limit, setLimit] = useState(pageSize)
  const first = from ? new Date(from + 'T00:00:00').getTime() : -Infinity
  const last = to ? new Date(to + 'T23:59:59.999').getTime() : Infinity
  const items = list.filter(
    ({ index, date }) =>
      (!matches || matches.has(index)) &&
      (date === null ? !from && !to : date >= first && date <= last),
  )
  return (
    <section className="panel import-list">
      <h2>
        {t('found')} · {items.length}
      </h2>
      <input
        type="search"
        autoComplete="off"
        spellCheck={false}
        placeholder={t('search')}
        aria-label={t('search')}
        onChange={(e) => {
          setLimit(pageSize)
          search(e.target.value.trim())
        }}
      />
      <details>
        <summary>{t('filter')}</summary>
        <label>
          {t('from')}
          <input type="date" value={from} onChange={(e) => setFrom(e.target.value)} />
        </label>
        <label>
          {t('to')}
          <input type="date" value={to} onChange={(e) => setTo(e.target.value)} />
        </label>
      </details>
      {!items.length && <p>{t('noResults')}</p>}
      {items.slice(0, limit).map((chat) => (
        <button
          key={chat.index}
          aria-pressed={selected === chat.index}
          onClick={() => choose(chat.index)}
        >
          {chat.title || t('untitled')}
          {chat.date !== null && (
            <small>
              {new Date(chat.date).toLocaleDateString(i18n.language, { dateStyle: 'medium' })}
            </small>
          )}
        </button>
      ))}
      {items.length > limit && (
        <button onClick={() => setLimit(limit + pageSize)}>{t('more')}</button>
      )}
    </section>
  )
}

function Preview({ data, choose }: { data: Selection; choose: (id: string) => void }) {
  const { t } = useTranslation('import')
  const [limit, setLimit] = useState(pageSize)
  return (
    <article className="panel import-preview">
      <h2>{data.title || t('untitled')}</h2>
      <p>
        {t('messages')} · {data.messages.length}
      </p>
      {(data.branches.length > 1 || (!data.active && data.branches.length > 0)) && (
        <label>
          {t('branch')}
          <select value={data.branch} onChange={(e) => choose(e.target.value)}>
            {!data.branch && (
              <option value="" disabled>
                {t('selectBranch')}
              </option>
            )}
            {data.branches.map(({ id, label }, i) => (
              <option key={id} value={id}>
                {t('branch')} {i + 1}
                {data.active === id ? ' · ' + t('active') : ''}
                {!data.active ? ' · ' + label : ''}
              </option>
            ))}
          </select>
        </label>
      )}
      {data.warnings.map((w) => (
        <p role="alert" key={w}>
          {t(w)}
        </p>
      ))}
      {data.branch && <SaveBranch data={data} />}
      {data.messages.length > limit && (
        <button onClick={() => setLimit(limit + pageSize)}>{t('earlier')}</button>
      )}
      {data.messages.slice(-limit).map(({ role, text }, i) => (
        <div key={i} className="import-message">
          <strong>{role === 'user' ? t('user') : role === 'assistant' ? 'ChatGPT' : role}</strong>
          <p>{text}</p>
        </div>
      ))}
    </article>
  )
}
