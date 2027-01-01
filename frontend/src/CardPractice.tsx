import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { request } from './api'
import { reviewTime, type ReviewCard } from './reviews'
import { useTranslation } from 'react-i18next'
import { Check, Feather } from 'lucide-react'
import './practice.css'

export type CardText = { front: string; back: string; context: string }
export type PracticeCard = CardText & ReviewCard & { occurrences?: number }

type Grade = { eventId: string; rating: number; cardVersion: number; reviewVersion: number }
type Receipt = { dueAt: string; reviewVersion: number; algorithm: string }
const labels = ['gradeAgain', 'gradeHard', 'gradeGood', 'gradeEasy'] as const

export default function CardPractice({ cards, leave, courses }: {
  cards: PracticeCard[]
  leave: () => void
  courses?: Map<string, string>
}) {
  const { t, i18n } = useTranslation()
  const client = useQueryClient()
  const [session, setSession] = useState(cards)
  const [index, setIndex] = useState(0)
  const [attempt, setAttempt] = useState('')
  const [revealed, setRevealed] = useState(false)
  const card = session[index]
  const grade = useMutation({
    mutationFn: (event: Grade) =>
      request<Receipt>(`courses/${card.courseId}/cards/${card.id}/reviews`, 'POST', event),
    onSuccess({ dueAt, reviewVersion }) {
      setSession(current => current.map((item, i) => i === index ? { ...item, dueAt, reviewVersion } : item))
      for (const path of ['cards', 'courses/' + card.courseId + '/cards']) {
        client.setQueryData<PracticeCard[]>([path], old => old?.map(item =>
          item.id === card.id && item.courseId === card.courseId ? { ...item, dueAt, reviewVersion } : item))
      }
    },
    onSettled() {
      void client.invalidateQueries({ queryKey: ['cards'] })
      void client.invalidateQueries({ queryKey: ['courses/' + card.courseId + '/cards'] })
    },
  })
  function next() {
    grade.reset()
    setIndex(index + 1)
    setAttempt('')
    setRevealed(false)
  }

  return <section className="card-practice">
    <div className="practice-top">
      <button className="under" disabled={grade.isPending} onClick={leave}>{t('toCards')}</button>
      {card?.courseId && <span className="practice-course">{courses?.get(card.courseId)}</span>}
      <span>{Math.min(index + 1, cards.length)} / {cards.length}</span>
    </div>
    <progress max={cards.length} value={index + Number(revealed)} aria-label={t('practiceProgress')} />
    {card ? <>
      <div className="study-stack" data-revealed={revealed} key={index}>
        <article className="question-card">
          <div className="face-label"><Feather size={17} />{t(card.occurrences ? 'fixPhrase' : 'promptLabel')}</div>
          <h3 aria-live="polite">{card.front}</h3>
        </article>
        {revealed && <div className="answer-slot">
          <article className="answer-card" role="status">
            <div className="face-label"><Check size={18} />{t('answerLabel')}</div>
            <strong>{card.back}</strong>
            {card.context && <blockquote>{card.context}</blockquote>}
          </article>
        </div>}
      </div>
      {revealed ? <>
        {attempt.trim() && <p className="practice-attempt">{t('yourAnswer')}<br />{attempt}</p>}
        {grade.isSuccess ? <p role="status" className="grade-receipt">
          <Check size={18} />{t('nextReview')} · <time dateTime={grade.data.dueAt}>
            {reviewTime(grade.data.dueAt, i18n.language)}
          </time>
        </p> : grade.isError ? <div role="alert">
          {grade.error.message === 'unavailable' ? <>
            <p>{t('reviewRetry')}</p>
            <button className="under" onClick={() => grade.mutate(grade.variables)}>{t('retry')}</button>
          </> : <p>{t('reviewChanged')}</p>}
        </div> : <fieldset className="grade-options" disabled={grade.isPending}>
          <legend>{t(grade.isPending ? 'reviewSaving' : 'gradePrompt')}</legend>
          <div>{labels.map((label, i) =>
            <button key={label} onClick={() => grade.mutate({
              eventId: crypto.randomUUID(), rating: i + 1,
              cardVersion: card.version, reviewVersion: card.reviewVersion,
            })}>{t(label)}</button>
          )}</div>
        </fieldset>}
        {!grade.isError && <button className={grade.isSuccess ? 'primary' : 'skip-grade'}
          disabled={grade.isPending} onClick={next}>
          <span>{t(index + 1 === cards.length ? 'finishCards' : 'nextCard')}</span>
          {!grade.isSuccess && <small> · {t('noRating')}</small>}
        </button>}
      </> : <>
        <label>{t('yourAnswer')}
          <textarea value={attempt} maxLength={1000} rows={2}
            onChange={event => setAttempt(event.target.value)} />
        </label>
        <footer>
          <button onClick={() => { setAttempt(''); setRevealed(true) }}>{t('dontRecall')}</button>
          <button className="primary" disabled={!attempt.trim()} onClick={() => setRevealed(true)}>
            {t('checkCard')}
          </button>
        </footer>
      </>}
    </> : <>
      <h3 role="status">{t('practiceDone')}</h3>
      <button className="primary" onClick={() => setIndex(0)}>{t('practiceAgain')}</button>
    </>}
  </section>
}
