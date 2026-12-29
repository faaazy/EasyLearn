import { BookOpen, MessagesSquare, SpellCheck } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import type { Kind } from './api'

export function Badge({ kind }: { kind: Kind }) {
  const Icon = { lesson: BookOpen, grammar: SpellCheck, speaking: MessagesSquare }[kind]
  return (
    <span className={'badge ' + kind}>
      <Icon size={25} />
    </span>
  )
}

export function Failure({ error, retry }: { error: Error; retry?: () => void }) {
  const { t } = useTranslation()
  return (
    <div role="alert">
      {t(error.message)}{' '}
      {retry && (
        <button type="button" className="under" onClick={retry}>
          {t('retry')}
        </button>
      )}
    </div>
  )
}
