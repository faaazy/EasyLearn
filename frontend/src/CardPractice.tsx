import { useState } from 'react'
import { useTranslation } from 'react-i18next'

export type CardText = { front: string; back: string; context: string }

export default function CardPractice({ cards, leave }: { cards: CardText[]; leave: () => void }) {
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
      <span>{Math.min(index + 1, cards.length)} / {cards.length}</span>
    </div>
    <progress max={cards.length} value={index + Number(revealed)} aria-label={t('practiceProgress')} />
    {card ? <>
      <h3 aria-live="polite">{card.front}</h3>
      {revealed ? <>
        {attempt.trim() && <p>{t('yourAnswer')}<br />{attempt}</p>}
        <div className="card-answer" role="status">
          <strong>{card.back}</strong>
          {card.context && <blockquote>{card.context}</blockquote>}
        </div>
        <button className="primary" onClick={next}>
          {t(index + 1 === cards.length ? 'finishCards' : 'nextCard')}
        </button>
      </> : <>
        <label>{t('yourAnswer')}
          <textarea value={attempt} maxLength={1000} rows={3}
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
