import { useState } from 'react'
import {
  BookOpen,
  Brain,
  ChevronRight,
  Import,
  LayoutDashboard,
  LibraryBig,
  Moon,
  PanelLeft,
  Sun,
  Monitor,
  LogOut,
} from 'lucide-react'
import { useTranslation } from 'react-i18next'
import type { Course, Kind } from './api'

type Props = {
  signOut?: () => void
  today: boolean
  practice?: boolean
  importing?: boolean
  recent?: Course
  lastKind?: Kind
}

export function Header({ signOut, today, practice, importing, recent, lastKind }: Props) {
  const { t, i18n } = useTranslation()
  const [dark, setDark] = useState(() => document.documentElement.dataset.theme === 'dark')
  const [collapsed, setCollapsed] = useState(false)
  const themeName = t(dark ? 'light' : 'dark')
  return (
    <header className={collapsed ? 'app-header compact' : 'app-header'}>
      <div className="sidebar">
        <a className="brand" href="#/">
          <svg width="30" height="28" viewBox="0 0 36 32" fill="currentColor" aria-hidden="true">
            <path d="M1 8 15 2l4 4L5 12zm0 9L25 6l4 4L5 21zm0 9 30-14 4 4L5 30z" />
          </svg>
          EasyLearn
        </a>
        <nav id="navigation">
          <span className="groupName">{t('studyGroup')}</span>
          <a aria-current={today ? 'page' : undefined} href="#/">
            <LayoutDashboard />
            {t('today')}
          </a>
          <a aria-current={!today && !practice && !importing ? 'page' : undefined} href="#/courses">
            <LibraryBig />
            {t('courses')}
          </a>
          <a aria-current={practice ? 'page' : undefined} href="#/practice">
            <Brain />
            {t('practiceCards')}
          </a>
          <span className="groupName">{t('resources')}</span>
          <a aria-current={importing ? 'page' : undefined} href="#/import">
            <Import />
            {t('import')}
          </a>
        </nav>
        {recent && (
          <div className="recent-course">
            <div className="groupName">{t('current')}</div>
            <a href={'#/courses/' + recent.id + '/' + lastKind}>
              <BookOpen size={19} />
              <span>{recent.title}</span>
            </a>
          </div>
        )}
        {!signOut && <span className="local">
          <Monitor size={17} />
          {t('local')}
        </span>}
      </div>
      <div className="toolbar">
        <button
          className="collapse-menu"
          aria-label={t('navigation')}
          aria-expanded={!collapsed}
          aria-controls="navigation"
          onClick={() => setCollapsed(!collapsed)}
        >
          <PanelLeft size={20} />
        </button>
        <span className="crumb">
          {t('workspace')} <ChevronRight size={16} />{' '}
          <b>{t(importing ? 'resources' : 'studyGroup')}</b>
        </span>
        <div role="group" aria-label={t('language')} className="languages">
          {['ru', 'en'].map((lang) => (
            <button
              key={lang}
              aria-pressed={i18n.language === lang}
              onClick={() => i18n.changeLanguage(lang)}
            >
              {lang.toUpperCase()}
            </button>
          ))}
        </div>
        <button
          className="theme"
          title={themeName}
          aria-label={themeName}
          onClick={() => {
            const mode = dark ? 'light' : 'dark'
            document.documentElement.dataset.theme = mode
            localStorage.setItem('theme', mode)
            setDark(!dark)
          }}
        >
          {dark ? <Sun size={21} /> : <Moon size={20} />}
        </button>
        {signOut && (
          <button className="theme" onClick={signOut} title={t('signOut')} aria-label={t('signOut')}>
            <LogOut size={20} />
          </button>
        )}
      </div>
    </header>
  )
}
