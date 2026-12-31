import LessonContext from './LessonContext'
import { useEffect, useRef, useState } from 'react'
import { useInfiniteQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { BookmarkPlus, Feather, MessageCirclePlus, Send } from 'lucide-react'
import { request, type Conversation, type Page } from './api'
import { TaskSource } from './import/RestoreTask'
import { Failure } from './shared'
import type { Clip } from './Vocabulary'

type Outgoing = { clientMessageId: string; text: string }

export default function Chat({ courseId, active, addWord }: {
  courseId: string
  active: Conversation
  addWord: (clip: Clip) => void
}) {
  const { t } = useTranslation()
  const client = useQueryClient()
  const path = 'conversations/' + active.id + '/messages'
  const key = 'pending/' + active.id
  const [draft, setDraft] = useState('')
  const [pending, setPending] = useState<Outgoing | null>(() =>
    JSON.parse(sessionStorage.getItem(key) || 'null'),
  )
  const history = useInfiniteQuery({
    queryKey: [path],
    initialPageParam: null as string | null,
    queryFn: ({ pageParam, signal }) =>
      request<Page>(
        path + (pageParam ? '?before=' + encodeURIComponent(pageParam) : ''),
        'GET',
        undefined,
        signal,
      ),
    getNextPageParam: (page) => page.nextBefore,
  })
  const send = useMutation({
    mutationFn: (message: Outgoing) => request<void>(path, 'POST', message),
    onError(error, message) {
      // Only a definitive rejection lets us edit and assign a fresh ID safely.
      if (error.message !== 'unavailable') {
        sessionStorage.removeItem(key)
        setPending(null)
        setDraft(message.text)
      }
    },
    async onSuccess(_, message) {
      const current = sessionStorage.getItem(key)
      if (current === JSON.stringify(message)) sessionStorage.removeItem(key)
      setPending(null)
      setDraft('')
      await Promise.all([
        client.invalidateQueries({ queryKey: [path] }),
        client.invalidateQueries({ queryKey: ['threads', courseId] }),
      ])
    },
  })
  const messages =
    history.data?.pages
      .slice()
      .reverse()
      .flatMap((page) => page.items) ?? []
  const latest = messages.at(-1)?.id
  const list = useRef<HTMLDivElement>(null)
  useEffect(() => {
    if (list.current) list.current.scrollTop = list.current.scrollHeight
  }, [latest, active.taskImportId])

  // A reload can happen after commit but before the POST response arrives.
  const delivered = pending && messages.some((m) => m.clientMessageId === pending.clientMessageId)
  useEffect(() => {
    if (delivered) {
      sessionStorage.removeItem(key)
      setPending(null)
      setDraft('')
    }
  }, [delivered, key])

  return (
    <section className="chat">
      <div className="chatTitle">
        <h2>{t(active.kind)}</h2>
        <span>{t('mode')}</span>
        <LessonContext conversationId={active.id} />
      </div>
      <div className="history" ref={list} role="log" aria-label={t(active.kind)}>
        {history.isPending && <p>{t('loading')}</p>}
        {history.hasNextPage && (
          <button
            className="under"
            disabled={history.isFetching}
            onClick={() => history.fetchNextPage()}
          >
            {t('older')}
          </button>
        )}
        {history.isSuccess && !messages.length && !active.taskImportId && (
          <div className="emptyChat">
            <MessageCirclePlus size={32} />
            <h3>{t(active.kind + 'Hint')}</h3>
            <p>{t('empty')}</p>
          </div>
        )}
        {messages.map((m) => (
          <article className={m.role} key={m.id}>
            <strong>
              {m.role === 'demo' && <Feather size={16} />}
              {t(m.role === 'demo' ? 'demo' : 'you')}
              <button className="clip-word" title={t('clipWord')} aria-label={t('clipWord')}
                aria-haspopup="dialog" onMouseDown={event => event.preventDefault()}
                onClick={event => {
                  const paragraph = event.currentTarget.closest('article')?.querySelector('p')
                  const selection = window.getSelection()
                  const term = selection?.rangeCount && paragraph?.contains(selection.getRangeAt(0).commonAncestorContainer)
                    ? selection.toString().trim() : ''
                  addWord({ term: term.length <= 160 ? term : '', context: m.text })
                }}>
                <BookmarkPlus size={17} />
              </button>
            </strong>
            <p>{m.text}</p>
          </article>
        ))}
        {active.taskImportId && (
          <article className="imported-task">
            <strong>{t('importedTask')}</strong>
            <p>{active.lastTask}</p>
            <TaskSource key={active.taskImportId} importId={active.taskImportId} />
          </article>
        )}
        {history.error && <Failure error={history.error} retry={history.refetch} />}
      </div>
      <form
        className="composer"
        onSubmit={(event) => {
          event.preventDefault()
          if (send.isPending || (!pending && !draft.trim())) return
          const message = pending ?? { clientMessageId: crypto.randomUUID(), text: draft.trim() }
          sessionStorage.setItem(key, JSON.stringify(message))
          setPending(message)
          send.mutate(message)
        }}
      >
        {pending && !send.isPending && <p role="alert">{t('failed')}</p>}
        {!pending && send.error && <Failure error={send.error} />}
        <textarea
          aria-label={t('placeholder')}
          rows={1}
          placeholder={t('placeholder')}
          maxLength={4000}
          value={pending?.text ?? draft}
          readOnly={!!pending || send.isPending}
          onChange={(e) => {
            send.reset()
            setDraft(e.target.value)
          }}
          onKeyDown={(e) => {
            if (e.key === 'Enter' && !e.shiftKey && !e.nativeEvent.isComposing) {
              e.preventDefault()
              e.currentTarget.form?.requestSubmit()
            }
          }}
        />
        <button
          className="primary"
          disabled={send.isPending || (!pending && !draft.trim())}
          aria-label={t(send.isPending ? 'pending' : pending ? 'retry' : 'send')}
        >
          {pending && !send.isPending ? t('retry') : <Send size={20} />}
        </button>
      </form>
    </section>
  )
}
