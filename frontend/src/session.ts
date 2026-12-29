// The demo build has neither variable. Partial configuration must never open the demo.
export const project = import.meta.env.VITE_SUPABASE_URL as string | undefined
export const publishable = import.meta.env.VITE_SUPABASE_PUBLISHABLE_KEY as string | undefined
export const secured = project !== undefined || publishable !== undefined

export const activityStorage = secured ? sessionStorage : localStorage

type Access = { token: string; abort: AbortController; denied: () => void }
let access: Access | undefined

export function startSession(token: string, denied: () => void) {
  endSession()
  access = { token, abort: new AbortController(), denied }
}

export function refreshToken(token: string) {
  if (access) access.token = token
}

export function endSession() {
  access?.abort.abort()
  access = undefined
}

export function authorization() {
  if (!access && secured) throw new Error('unavailable')
  const current = access
  const token = current?.token
  return {
    token,
    signal: current?.abort.signal,
    reject: () => {
      if (current && current === access && current.token === token) current.denied()
    },
  }
}

export function clearPrivateData() {
  for (const key of Object.keys(sessionStorage))
    if (key.startsWith('pending/')) sessionStorage.removeItem(key)
  for (const key of Object.keys(activityStorage))
    if (key === 'recent' || key.startsWith('cover/') || key.startsWith('done/')) activityStorage.removeItem(key)
}
