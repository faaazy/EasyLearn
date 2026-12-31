import { createRoot } from 'react-dom/client'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import '@fontsource-variable/onest'
import '@fontsource-variable/source-serif-4'
import '@fontsource-variable/source-serif-4/wght-italic.css'
import './i18n'
import './style.css'
import App from './App'
import { secured } from './session'

document.documentElement.dataset.theme = localStorage.getItem('theme') === 'dark' ? 'dark' : 'light'
const root = createRoot(document.getElementById('root')!)
function client() {
  return new QueryClient({ defaultOptions: { queries: { retry: 1, refetchOnWindowFocus: false } } })
}

if (secured) {
  void import('./AuthGate').then(({ default: AuthGate }) => root.render(<AuthGate createClient={client} />))
} else {
  root.render(<QueryClientProvider client={client()}><App /></QueryClientProvider>)
}

if (import.meta.env.PROD && 'serviceWorker' in navigator) {
  // A browser that disallows storage can still run the site online.
  void navigator.serviceWorker.register('/sw.js', { updateViaCache: 'none' }).catch(() => {})
}
