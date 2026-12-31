import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Check, Feather } from 'lucide-react'
import './practice.css'

export type CardText = { front: string; back: string; context: string }
type PracticeCard = CardText & { courseId?: string; occurrences?: number }

export default function CardPractice({ cards, leave, courses }: {
  cards: PracticeCard[]
  leave: () => void
  courses?: Map<string, string>
}) {
  const { t } = useTranslation()
  const [index, setIndex] = useState(0)
  const [attempt, setAttempt] = useState('')
  const [revealed, setRevealed] = useState(false)
  const card = cards[index]
  function next() {
    setIndex(index + 1)
    setAttempt('')
    setRevealed(false)
  }

  return <section className="card-practice">
    <div className="practice-top">
      <button className="under" onClick={leave}>{t('toCards')}</button>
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
        <button className="primary" onClick={next}>
          {t(index + 1 === cards.length ? 'finishCards' : 'nextCard')}
        </button>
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
