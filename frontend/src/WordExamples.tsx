import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { ExternalLink, Volume2 } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { request } from './api'
import { Failure } from './shared'

export function WordExamples({ path, term }: { path: string; term: string }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const [unavailable, setUnavailable] = useState(false)
  const examples = useQuery({
    queryKey: [path, term],
    queryFn: ({ signal }) => request<string[]>(path, 'GET', undefined, signal),
    enabled: open,
  })
  useEffect(() => {
    const synth = window.speechSynthesis
    synth?.getVoices()
    return () => synth?.cancel()
  }, [])

  function listen(text: string) {
    const synth = window.speechSynthesis
    const voice = synth?.getVoices().find(v => v.localService && /^en(-|$)/i.test(v.lang))
    if (!voice || !window.SpeechSynthesisUtterance) return setUnavailable(true)
    const utterance = new SpeechSynthesisUtterance(text)
    utterance.voice = voice
    utterance.lang = voice.lang
    utterance.onerror = event => {
      if (!['canceled', 'interrupted'].includes(event.error)) setUnavailable(true)
    }
    setUnavailable(false)
    synth.cancel()
    synth.speak(utterance)
  }

  return <section className="word-examples">
    <div className="example-actions">
      <button type="button" aria-label={t('hearWord') + ' · ' + term} onClick={() => listen(term)}>
        <Volume2 size={17} />{t('hearWord')}
      </button>
      <button type="button" aria-expanded={open} onClick={() => setOpen(!open)}>{t('examples')}</button>
    </div>
    {unavailable && <p role="status">{t('noVoice')}</p>}
    {open && <>
      <strong>{t('fromCourse')}</strong>
      {examples.isPending ? <p>{t('loading')}</p>
        : examples.isError ? <Failure error={examples.error} retry={examples.refetch} />
        : examples.data.length ? examples.data.map(sentence =>
          <blockquote key={sentence}>{sentence}
            <button type="button" aria-label={t('hearWord') + ' · ' + sentence} onClick={() => listen(sentence)}>
              <Volume2 size={17} />
            </button>
          </blockquote>)
        : <p>{t('noExamples')}</p>}
    </>}
    {(open || unavailable) && <a target="_blank" rel="noreferrer noopener"
      href={'https://dictionary.cambridge.org/search/english/direct/?q=' + encodeURIComponent(term)}>
      {t('dictionary')} <ExternalLink size={14} />
    </a>}
  </section>
}
