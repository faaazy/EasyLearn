import { useEffect, useRef, useState, type ComponentProps } from 'react'
import { AuthClient, type Session } from '@supabase/auth-js'
import { QueryClientProvider, type QueryClient } from '@tanstack/react-query'
import { LoaderCircle } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import App from './App'
import SignIn from './SignIn'
import { Failure as ConnectionFailure } from './shared'
import { requestCoursesForSession } from './api'
import { clearPrivateData, endSession, project, publishable, refreshToken, startSession } from './session'

type Failure = ComponentProps<typeof SignIn>['error']
type GateState = { client?: QueryClient; busy: boolean; error?: Failure; signingOut?: boolean }

const projectKey = 'easylearn:' + project
const rememberedKey = projectKey + ':remembered'

function initialMode() {
  // Keep existing tab-only sessions private, including sessions from older builds.
  const tab = sessionStorage.getItem(projectKey)
  return !(tab && sessionStorage.getItem(projectKey + ':' + tab))
}

function configure(remember: boolean) {
  if (!project || !/^https:\/\/[a-z0-9-]+\.supabase\.co$/.test(project) ||
      !publishable?.startsWith('sb_publishable_')) return
  // The SDK uses the storage key as its cross-tab broadcast channel.
  let storageKey = rememberedKey
  if (!remember) {
    const tab = sessionStorage.getItem(projectKey) ?? crypto.randomUUID()
    sessionStorage.setItem(projectKey, tab)
    storageKey = projectKey + ':' + tab
  }
  return new AuthClient({
    url: project + '/auth/v1',
    headers: { apikey: publishable },
    storage: remember ? localStorage : sessionStorage,
    storageKey,
    persistSession: true,
    detectSessionInUrl: false,
    autoRefreshToken: true,
    fetch: (url, init) => fetch(url, { ...init, redirect: 'error', signal: AbortSignal.timeout(15000) }),
  })
}

let active: { id: string; client: QueryClient; verified: boolean } | undefined
let leaving = false

function ConnectionStatus() {
  const { t } = useTranslation()
  const [slow, setSlow] = useState(false)
  useEffect(() => {
    const timer = window.setTimeout(() => setSlow(true), 3000)
    return () => window.clearTimeout(timer)
  }, [])

  return (
    <div role="status">
      <strong>
        <LoaderCircle aria-hidden="true" size={20} className="motion-safe:animate-spin" />
        {t('loading')}
      </strong>
      {slow && <p>{t('serverStartup')}</p>}
    </div>
  )
}

export default function AuthGate({ createClient }: { createClient: () => QueryClient }) {
  const { t } = useTranslation()
  const [connection, setConnection] = useState(() => {
    const remember = initialMode()
    return { remember, auth: configure(remember) }
  })
  const { auth } = connection
  const signingIn = useRef(false)
  const [state, setState] = useState<GateState>({ busy: true })

  function reset(error?: Failure) {
    endSession()
    active?.client.clear()
    active = undefined
    clearPrivateData()
    setState({ busy: false, error })
  }

  async function leave(error?: Failure) {
    if (leaving) return
    leaving = true
    reset(error)
    setState({ busy: true, error, signingOut: true })
    history.replaceState(null, '', location.pathname + '#/')
    try {
      await auth?.signOut({ scope: 'local' })
    } finally {
      leaving = false
      setState({ busy: false, error })
    }
  }

  function verify(client: QueryClient) {
    setState({ busy: true })
    // Supabase authenticates the account. Only the API can grant access to this workspace.
    void requestCoursesForSession().then(courses => {
      if (active?.client !== client) return
      active.verified = true
      client.setQueryData(['courses'], courses)
      setState({ busy: false, client })
    }).catch(() => {
      if (active?.client === client) setState({ busy: false, error: 'unavailable' })
    })
  }

  useEffect(() => {
    if (!auth) return
    const { data } = auth.onAuthStateChange((event, session: Session | null) => {
      if (leaving) return
      // Changing storage starts a new SDK client with its own initial notification.
      if (event === 'INITIAL_SESSION' && !session && signingIn.current) return
      if (!session) {
        reset(active ? 'expired' : undefined)
        return
      }
      if (active?.id === session.user.id) {
        refreshToken(session.access_token)
        return
      }
      if (active) reset()
      const client = createClient()
      active = { id: session.user.id, client, verified: false }
      startSession(session.access_token, () => void leave(!active?.verified && (event === 'SIGNED_IN' || signingIn.current) ? 'denied' : 'expired'))
      verify(client)
    })
    return () => data.subscription.unsubscribe()
  }, [auth, createClient])

  async function submit(email: string, password: string, remember: boolean) {
    if (!auth || state.busy || signingIn.current) return
    signingIn.current = true
    setState({ busy: true })
    try {
      let client = auth
      if (remember !== connection.remember) {
        await auth.dispose()
        client = configure(remember)!
        setConnection({ remember, auth: client })
      }
      const { error } = await client.signInWithPassword({ email, password })
      if (error) setState({ busy: false, error: error.status === 400 ? 'invalid' : 'unavailable' })
    } catch {
      setState({ busy: false, error: 'unavailable' })
    } finally {
      signingIn.current = false
    }
  }

  if (state.signingOut) return <p role="status">{t('loading')}</p>
  if (!auth) return <SignIn error="config" busy={false} onSubmit={submit} />
  if (state.client) return (
    <QueryClientProvider client={state.client}>
      <App signOut={() => void leave()} />
    </QueryClientProvider>
  )
  if (active) return (
    <main className="session-check panel">
      {state.busy ? <ConnectionStatus /> : (
        <ConnectionFailure error={new Error('unavailable')} retry={() => active && verify(active.client)} />
      )}
      <button className="under" onClick={() => void leave()}>{t('signOut')}</button>
    </main>
  )
  return <SignIn busy={state.busy} error={state.error} onSubmit={submit} />
}
