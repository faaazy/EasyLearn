import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { request, type Profile } from './api'
import { Failure } from './shared'

export default function Memory({ courseId }: { courseId: string }) {
  const { t } = useTranslation()
  const client = useQueryClient()
  const path = 'courses/' + courseId + '/profile'
  const [draft, setDraft] = useState<Partial<Profile>>({})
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
  if (profile.isPending) return <p>{t('loading')}</p>
  if (profile.isError) return <Failure error={profile.error} retry={profile.refetch} />
  return (
    <form
      className="grid gap-4"
      onSubmit={(event) => {
        event.preventDefault()
        save.mutate()
      }}
    >
      {(['method', 'note'] as const).map((field) => (
        <label key={field}>
          {t(field)}
          <textarea
            rows={5}
            maxLength={field === 'note' ? 4000 : 2000}
            value={draft[field] ?? profile.data[field]}
            disabled={save.isPending}
            onChange={(event) => {
              save.reset()
              setDraft({ ...draft, [field]: event.target.value })
            }}
          />
        </label>
      ))}
      <button className="primary" disabled={!Object.keys(draft).length || save.isPending}>
        {t('save')}
      </button>
      {save.isSuccess && <span role="status">{t('saved')}</span>}
      {save.error && <Failure error={save.error} />}
    </form>
  )
}
