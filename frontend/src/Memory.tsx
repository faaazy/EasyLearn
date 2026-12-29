import { Fragment, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Check, Save } from 'lucide-react'
import { request, type Profile } from './api'
import { Failure } from './shared'
import MethodSources from './MethodSources'

export default function Memory({ courseId }: { courseId: string }) {
  const { t } = useTranslation()
  const client = useQueryClient()
  const path = 'courses/' + courseId + '/profile'
  const [draft, setDraft] = useState<{ method?: string; note?: string; expectedMethod?: string }>({})
  const profile = useQuery({
    queryKey: [path],
    queryFn: ({ signal }) => request<Profile>(path, 'GET', undefined, signal),
  })
  const save = useMutation({
    mutationFn: () => request<Profile>(path, 'PATCH', draft),
    onSuccess(data) {
      client.setQueryData([path], data)
      setDraft({})
    },
  })
  const conflict = save.error?.message === 'conflict' && draft.method !== undefined
  if (profile.isPending) return <p>{t('loading')}</p>
  if (profile.isError) return <Failure error={profile.error} retry={profile.refetch} />
  return (
    <form
      className="memoryFields"
      onSubmit={(event) => {
        event.preventDefault()
        if (!conflict && !save.isPending) save.mutate()
      }}
    >
      {(['method', 'note'] as const).map((field) => (
        <Fragment key={field}>
          <label>
            {t(field)}
            <textarea
              rows={4}
              maxLength={field === 'note' ? 4000 : 2000}
              value={draft[field] ?? profile.data[field]}
              disabled={save.isPending}
              onChange={(event) => {
                if (!conflict) save.reset()
                // Compare against the method shown when editing began, even after a refetch.
                const expectedMethod = field === 'method'
                  ? draft.expectedMethod ?? profile.data.method
                  : draft.expectedMethod
                setDraft({ ...draft, expectedMethod, [field]: event.target.value })
              }}
            />
          </label>
          {field === 'method' && profile.data.sources?.length > 0 && (
            <MethodSources sources={profile.data.sources} />
          )}
        </Fragment>
      ))}
      {save.isSuccess ? (
        <span role="status">
          <Check size={18} /> {t('saved')}
        </span>
      ) : (
        <button className="primary" disabled={!Object.keys(draft).length || save.isPending || conflict}>
          <Save size={17} />
          {t('save')}
        </button>
      )}
      {conflict ? (
        <div role="alert">
          <p>{t('methodConflict')}</p>
          <button type="button" className="under" disabled={profile.isFetching}
            onClick={async () => {
              const latest = await profile.refetch()
              if (!latest.isSuccess) return
              setDraft((current) => current.note === undefined ? {} : { note: current.note })
              save.reset()
            }}>
            {t('discardMethod')}
          </button>
        </div>
      ) : save.error && <Failure error={save.error} />}
    </form>
  )
}
