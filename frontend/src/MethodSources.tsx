import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { request, type MethodSource } from './api'
import { Failure } from './shared'

export default function MethodSources({ sources }: { sources: MethodSource[] }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  return (
    <div className="methodSources">
      <button type="button" className="under" aria-expanded={open} onClick={() => setOpen(!open)}>
        {t('methodSources')}
      </button>
      <p>{t('sourceHint')}</p>
      {open && (
        <ul>
          {sources.map(source => (
            <Citation key={source.importId + '/' + source.position + '/' + source.kind} source={source} />
          ))}
        </ul>
      )}
    </div>
  )
}

function Citation({ source }: { source: MethodSource }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  return (
    <li>
      <strong>
        {t(source.role === 'user' ? 'import:user' : 'import:sourceAssistant')}
        {' · '}{t('import:sourceNumber', { n: source.position })}
      </strong>
      <blockquote>{source.quote}</blockquote>
      <button type="button" className="under" aria-expanded={open} onClick={() => setOpen(!open)}>
        {t(open ? 'hideOriginal' : 'showOriginal')}
      </button>
      {open && <Original source={source} />}
    </li>
  )
}

function Original({ source }: { source: MethodSource }) {
  const { t } = useTranslation()
  const path = 'imports/' + source.importId + '/source/' + source.position
  const query = useQuery({
    queryKey: [path], gcTime: 0, retry: false,
    queryFn: ({ signal }) => request<{ text: string }>(path, 'GET', undefined, signal),
  })
  if (query.isPending) return <div role="status">{t('loading')}</div>
  if (query.error) return <Failure error={query.error} retry={query.refetch} />
  const { text } = query.data
  const matches = text.split(/\r\n?|\n/).some(line => line.trim() === source.quote)
  return (
    <>
      {!matches && <div role="alert">{t('quoteMissing')}</div>}
      <div className="methodOriginal">{text}</div>
    </>
  )
}
