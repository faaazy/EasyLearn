import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { ArrowLeft, PanelRight, X } from 'lucide-react'
import { kinds, type Course, type Conversation } from './api'
import Chat from './Chat'
import Memory from './Memory'
import { Badge } from './shared'

export default function Workspace({ course, active }: { course: Course; active: Conversation }) {
  const { t } = useTranslation()
  const [memory, setMemory] = useState(() => window.innerWidth >= 960)
  return (
    <>
      <div className="courseBar">
        <a aria-label={t('courses')} href="#/courses">
          <ArrowLeft />
        </a>
        <h1>{course.title}</h1>
        <button className="tool" aria-expanded={memory} onClick={() => setMemory(!memory)}>
          <PanelRight />
          {t('memory')}
        </button>
      </div>
      <div className={'workspace ' + (memory ? 'expanded' : '')}>
        <aside className="threads">
          <h3>{t('threads')}</h3>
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
        </aside>
        <Chat key={active.id} active={active} courseId={course.id} />
        <aside hidden={!memory} className="memory">
          <div className="flex items-center justify-between">
            <h3>{t('memory')}</h3>
            <button aria-label={t('close')} onClick={() => setMemory(false)}>
              <X size={19} />
            </button>
          </div>
          <p>{t('shared')}</p>
          <Memory courseId={course.id} />
        </aside>
      </div>
    </>
  )
}
