import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Layers, X } from 'lucide-react'
import { request, type Course } from './api'
import { Failure } from './shared'
import CardPractice, { type CardText } from './CardPractice'

type StudyCard = CardText & { id: string; courseId: string; occurrences: number }

export default function AllCards({ courses }: { courses: Course[] }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  return <>
    <button className="all-cards" aria-haspopup="dialog" onClick={() => setOpen(true)}>
      <Layers size={18} />{t('allCards')}
    </button>
    {open && <Deck courses={courses} close={() => setOpen(false)} />}
  </>
}

function Deck({ courses, close }: { courses: Course[]; close: () => void }) {
  const { t } = useTranslation()
  const dialog = useRef<HTMLDialogElement>(null)
  const [session, setSession] = useState<StudyCard[] | null>(null)
  const query = useQuery({
    queryKey: ['cards'],
    queryFn: ({ signal }) => request<StudyCard[]>('cards', 'GET', undefined, signal),
    gcTime: 0,
  })
  useEffect(() => {
    const node = dialog.current!
    node.showModal()
    return () => node.close()
  }, [])
  const names = new Map(courses.map(c => [c.id, c.title]))
  const cards = query.data ?? []
  return <dialog className="vocabulary" ref={dialog} onCancel={close} aria-labelledby="deck-title">
    <header>
      <Layers size={22} />
      <h2 id="deck-title">{t('allCoursesCards')}</h2>
      <button onClick={close} aria-label={t('close')}><X size={20} /></button>
    </header>
    {session ? <CardPractice cards={session} courses={names} leave={() => setSession(null)} />
      : query.isPending ? <p>{t('loading')}</p>
      : query.isError ? <Failure error={query.error} retry={query.refetch} />
      : !cards.length ? <p>{t('automaticHint')}</p>
      : <>
        <p>{t('frequentFirst')}</p>
        <button className="primary practice-start" onClick={() => setSession(cards)}>
          {t('practiceCards')} · {cards.length}
        </button>
        <ul>{cards.map(card => <li key={card.courseId + '/' + card.id}>
          <div>
            <p className="deck-course">{names.get(card.courseId)}</p>
            <h3>{card.front}</h3>
            {card.occurrences >= 2 && <span className="frequent-label">{t('frequentMistake')}</span>}
          </div>
        </li>)}</ul>
      </>}
  </dialog>
}
