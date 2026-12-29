import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { request } from './api'
import { Failure } from './shared'

type Attempt = {
  createdAt: string
  model: string
  operation: string
  status: string
  durationMs: number
  inputTokens: number | null
  outputTokens: number | null
  costUsd: number | null
}

export default function Usage({ conversationId }: { conversationId: string }) {
  const { t, i18n } = useTranslation()
  const { data, error, refetch } = useQuery({
    queryKey: ['usage', conversationId],
    queryFn: ({ signal }) => request<Attempt[]>('conversations/' + conversationId + '/usage', 'GET', undefined, signal),
    gcTime: 0,
    retry: false,
  })

  if (error) return <Failure error={error} retry={() => void refetch()} />
  if (!data) return <p role="status">{t('loading')}</p>
  if (!data.length) return <p role="status">{t('usageEmpty')}</p>

  const date = new Intl.DateTimeFormat(i18n.language, { dateStyle: 'medium', timeStyle: 'medium' })
  const number = new Intl.NumberFormat(i18n.language, { maximumSignificantDigits: 17 })
  const unknown = t('usageUnknown')
  return (
    <div className="usage">
      <p>{t('usageRecent')}</p>
      <ol>
        {data.map((row, index) => (
          <li key={index}>
            <div className="usage-title">
              <strong>{row.operation === 'ContinueLesson' ? t('usageContinue') : row.operation}</strong>
              <span className={row.status === 'Completed' ? 'completed' : ''}>
                {t('usageStatus.' + row.status, { defaultValue: row.status })}
              </span>
            </div>
            <p>
              {row.model === 'local-demo' && t('mode') + ' · '}{row.model} ·{' '}
              <time dateTime={row.createdAt}>{date.format(new Date(row.createdAt))}</time>
            </p>
            <dl>
              <div><dt>{t('usageInput')}</dt><dd>{row.inputTokens == null ? unknown : number.format(row.inputTokens)}</dd></div>
              <div><dt>{t('usageOutput')}</dt><dd>{row.outputTokens == null ? unknown : number.format(row.outputTokens)}</dd></div>
              <div><dt>{t('usageDuration')}</dt><dd>{t('usageMs', { duration: number.format(row.durationMs) })}</dd></div>
              <div><dt>{t('usageCost')}</dt><dd>{row.costUsd == null ? unknown : number.format(row.costUsd) + ' USD'}</dd></div>
            </dl>
          </li>
        ))}
      </ol>
    </div>
  )
}
