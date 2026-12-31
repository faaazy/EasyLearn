import { useEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { ArrowLeft, BookOpenText, Layers, SpellCheck, NotebookPen, PanelRightClose, PanelRightOpen, X } from 'lucide-react'
import { kinds, type Course, type Conversation } from './api'
import Chat from './Chat'
import Vocabulary, { type Clip } from './Vocabulary'
import Memory from './Memory'
import { Badge } from './shared'
import './workspace.css'

function Postcard() {
  return (
    <svg className="postcard" aria-hidden="true" viewBox="0 0 240 184" fill="none">
      <circle cx="70" cy="106" r="34" fill="#efb17f" />
      <path
        d="M-5 60c40-8 71 33 104 3s-31-39-21-9 58 12 86-16"
        stroke="#985232"
        strokeDasharray="4 5"
        strokeLinecap="round"
      />
      <path d="m151 28 62-18-28 45-9-18z" fill="#ca603f" />
      <path d="m176 37-3 15 9-5 31-37z" fill="#963e27" />
      <path d="m173 52 3-15 37-27-33 30z" fill="#edb588" />
      <path d="M0 105h31c-5-8-16-9-21-7L0 97zm104 5h53q-7-8-13-5-14-17-26 0-7-2-14 5Z" fill="#fff9ee" />
      <path d="M0 110q44-9 95 19l46-8q65-46 99-26v89H0" fill="#c6d3bf" />
      <path d="M0 145q58-38 121-11t119-16v66H0" fill="#87aaa0" />
      <path d="M0 134q42-27 79-19l7 6 21 5 10 5 25 6L0 153" fill="#619081" />
      <path d="M0 139q25-7 58-4t63 0q68-6 119-16v65H0" fill="#c2d5cb" />
      <path d="m0 155 94-7-62 7 9 2-41 3zm88-13 87-9-50 9 9 1zm-58 36 90-18-47 13 8 2z" fill="#fff6de" />
      <path
        d="m170 133 20-46 6 44zm-19 1 16-53 2 52zm48-2 18-68 17 70zm-15 8 21-40 7 42z"
        fill="#46736a"
      />
      <path d="m0 184 68-11 60-16 32-19 80-19v65z" fill="#315e55" />
      <path d="m-4 184 65-10 49-2 63-17 74-11v40z" fill="#214b46" />
      <path d="M113 143h22l-5 5h-13z" fill="#a8492b" />
      <path d="m124 119-10 22h10zm2 6v16h8z" fill="#fffbee" />
      <path d="m0 182 14-50 10 31 16-17 6 28 41 10" fill="#224842" />
    </svg>
  )
}

export default function Workspace({ course, active }: { course: Course; active: Conversation }) {
  const { t } = useTranslation()
  const [desktop] = useState(() => window.matchMedia('(min-width: 960px)'))
  const [memory, setMemory] = useState(desktop.matches)
  useEffect(() => {
    const resetLayout = () => setMemory(desktop.matches)
    desktop.addEventListener('change', resetLayout)
    return () => desktop.removeEventListener('change', resetLayout)
  }, [desktop])
  const [vocabulary, setVocabulary] = useState<Clip | null>(null)
  const toggle = useRef<HTMLButtonElement>(null)
  const PanelIcon = memory ? PanelRightClose : PanelRightOpen
  return (
    <div className="lessonPage">
      <div className="courseBar">
        <a aria-label={t('courses')} href="#/courses">
          <ArrowLeft size={20} />
        </a>
        <h1 title={course.title}>{course.title}</h1>
        <button className="tool vocabulary-open" aria-label={t('vocabulary')} title={t('vocabulary')}
          aria-haspopup="dialog" onClick={() => setVocabulary({})}>
          <BookOpenText size={19} />
          <span>{t('vocabulary')}</span>
        </button>
        <button className="tool" aria-label={t('mistakes')} title={t('mistakes')}
          aria-haspopup="dialog" onClick={() => setVocabulary({ mistakes: true })}>
          <SpellCheck size={19} />
          <span>{t('mistakes')}</span>
        </button>
        <button className="tool" aria-label={t('cards')} title={t('cards')}
          aria-haspopup="dialog" onClick={() => setVocabulary({ cards: true })}>
          <Layers size={19} />
          <span>{t('cards')}</span>
        </button>
        <button
          className="tool"
          ref={toggle}
          aria-label={t('memory')}
          title={t('memory')}
          aria-controls="courseMemory"
          aria-expanded={memory}
          onClick={() => setMemory(!memory)}
        >
          <PanelIcon className="panelIcon" size={19} />
          <NotebookPen className="notebookIcon" size={19} />
          <span>{t('memory')}</span>
        </button>
      </div>
      <div className={'workspace ' + (memory ? 'expanded' : '')}>
        <aside className="threads" aria-label={t('threads')}>
          <h2>{t('threads')}</h2>
          {kinds.map((k) => (
            <a
              href={'#/courses/' + course.id + '/' + k}
              key={k}
              aria-current={k === active.kind ? 'page' : undefined}
            >
              <Badge kind={k} />
              {t(k)}
            </a>
          ))}
          <Postcard />
        </aside>
        <Chat addWord={setVocabulary} key={active.id} active={active} courseId={course.id} />
        <aside id="courseMemory" hidden={!memory} className="memory" aria-label={t('memory')}>
          <div className="memoryTitle">
            <NotebookPen size={21} />
            <h2>{t('memory')}</h2>
            <button
              aria-label={t('close')}
              onClick={() => {
                setMemory(false)
                toggle.current?.focus()
              }}
            >
              <X size={19} />
            </button>
          </div>
          <p>{t('shared')}</p>
          <Memory courseId={course.id} />
        </aside>
      </div>
      {vocabulary && <Vocabulary key={course.id + (vocabulary.cards ? '/cards' : '/notes')}
        courseId={course.id} clip={vocabulary} close={() => setVocabulary(null)}
        makeCard={seed => setVocabulary({ cards: true, seed })} />}
    </div>
  )
}
