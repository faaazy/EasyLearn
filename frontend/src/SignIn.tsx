import { useEffect, useState } from 'react'
import { ArrowRight, Eye, EyeOff, Moon, Sun } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import './today.css'
import './sign-in.css'

type Props = {
  busy: boolean
  error?: 'invalid' | 'unavailable' | 'denied' | 'config' | 'expired'
  onSubmit: (email: string, password: string, remember: boolean) => void
}

const copy = {
  ru: {
    journal: 'Учебный дневник',
    title: 'С возвращением!',
    offline: 'Нет подключения к сети. Для входа и загрузки занятий нужен интернет.',
    intro: 'Войдите, чтобы продолжить занятия.',
    email: 'Электронная почта',
    password: 'Пароль',
    show: 'Показать пароль',
    hide: 'Скрыть пароль',
    remember: 'Запомнить меня',
    sharedDevice: 'На общем устройстве снимите галочку.',
    submit: 'Войти',
    busy: 'Входим…',
    invalid: 'Неверная почта или пароль. Попробуйте ещё раз.',
    unavailable: 'Не удалось войти. Попробуйте позже.',
    denied: 'У этого аккаунта нет доступа к EasyLearn.',
    config: 'Вход пока не настроен.',
    expired: 'Сеанс завершён. Войдите снова.',
  },
  en: {
    journal: 'Study journal',
    title: 'Welcome back!',
    offline: 'You’re offline. Connect to the internet to sign in and load your lessons.',
    intro: 'Sign in to pick up where you left off.',
    email: 'Email',
    password: 'Password',
    show: 'Show password',
    hide: 'Hide password',
    remember: 'Remember me',
    sharedDevice: 'Uncheck this on a shared device.',
    submit: 'Sign in',
    busy: 'Signing in…',
    invalid: 'Incorrect email or password. Try again.',
    unavailable: 'Couldn’t sign in. Try again later.',
    denied: 'This account doesn’t have access to EasyLearn.',
    config: 'Sign-in hasn’t been set up yet.',
    expired: 'Your session has ended. Sign in again.',
  },
}

export default function SignIn({ busy, error, onSubmit }: Props) {
  const { t, i18n } = useTranslation()
  const text = copy[i18n.language === 'en' ? 'en' : 'ru']
  const [visible, setVisible] = useState(false)
  const [dark, setDark] = useState(() => document.documentElement.dataset.theme === 'dark')
  const [offline, setOffline] = useState(() => !navigator.onLine)
  useEffect(() => {
    const update = () => setOffline(!navigator.onLine)
    window.addEventListener('online', update)
    window.addEventListener('offline', update)
    return () => {
      window.removeEventListener('online', update)
      window.removeEventListener('offline', update)
    }
  }, [])
  const disabled = busy || error === 'config'
  return (
    <div className="sign-in">
      <header className="toolbar">
        <span className="brand">
          <svg width="30" height="28" viewBox="0 0 36 32" fill="currentColor" aria-hidden="true">
            <path d="M1 8 15 2l4 4L5 12zm0 9L25 6l4 4L5 21zm0 9 30-14 4 4L5 30z" />
          </svg>
          EasyLearn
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
          aria-label={t(dark ? 'light' : 'dark')}
          onClick={() => {
            const mode = dark ? 'light' : 'dark'
            document.documentElement.dataset.theme = mode
            localStorage.setItem('theme', mode)
            setDark(!dark)
          }}
        >
          {dark ? <Sun size={21} /> : <Moon size={20} />}
        </button>
      </header>
      <main className="panel">
        <div className="journal-scene lake" aria-hidden="true">
          <div className="book">
            <div className="binding">
              <strong>EasyLearn</strong>
              <img src="/lake.svg" alt="" />
              <small>{text.journal}</small>
            </div>
          </div>
        </div>
        <form
          aria-labelledby="sign-in-title"
          aria-busy={busy}
          method="post"
          onSubmit={(event) => {
            event.preventDefault()
            if (disabled) return
            const data = new FormData(event.currentTarget)
            setVisible(false)
            onSubmit(String(data.get('email')).trim(), String(data.get('password')), data.has('remember'))
          }}
        >
          <div>
            <h1 id="sign-in-title">{text.title}</h1>
            <p role="status">{offline ? text.offline : text.intro}</p>
          </div>
          <fieldset disabled={disabled}>
            <label>
              {text.email}
              <input name="email" type="email" autoComplete="username" required />
            </label>
            <div>
              <label htmlFor="password">{text.password}</label>
              <div className="password-field">
                <input
                  id="password"
                  name="password"
                  type={visible ? 'text' : 'password'}
                  autoComplete="current-password"
                  required
                />
                <button
                  type="button"
                  aria-controls="password"
                  aria-label={visible ? text.hide : text.show}
                  onClick={() => setVisible(!visible)}
                >
                  {visible ? <EyeOff size={20} /> : <Eye size={20} />}
                </button>
              </div>
            </div>
            <label className="remember-login">
              <input
                type="checkbox"
                name="remember"
                defaultChecked
                aria-labelledby="remember-label"
                aria-describedby="remember-hint"
              />
              <span>
                <span id="remember-label">{text.remember}</span>
                <small id="remember-hint">{text.sharedDevice}</small>
              </span>
            </label>
            {error && <p role="alert">{text[error]}</p>}
            <button type="submit" className="primary">
              {busy ? text.busy : text.submit}
              {!busy && <ArrowRight size={19} />}
            </button>
          </fieldset>
        </form>
      </main>
    </div>
  )
}
