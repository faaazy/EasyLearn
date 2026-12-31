const prefix = 'easylearn-shell-'
const version = prefix + '__VERSION__'
const shell = new Set(__URLS__)

self.addEventListener('install', event => {
  event.waitUntil(caches.open(version).then(cache =>
    cache.addAll([...shell].map(path => new Request(path, { cache: 'reload', credentials: 'omit' })))
  ))
})

// Wait until tabs using the previous version close before removing their chunks.
self.addEventListener('activate', event => {
  event.waitUntil((async () => {
    const keys = await caches.keys()
    await Promise.all(keys.filter(key => key.startsWith(prefix) && key !== version)
      .map(key => caches.delete(key)))
    await self.clients.claim()
  })())
})

self.addEventListener('fetch', event => {
  const request = event.request
  if (request.method !== 'GET' || request.headers.has('authorization')) return
  const url = new URL(request.url)
  if (url.origin !== self.location.origin || url.search || !shell.has(url.pathname)) return

  // Only install writes to the cache. Never store responses from a live session.
  event.respondWith((async () => {
    const cache = await caches.open(version)
    if (request.mode === 'navigate') {
      try {
        return await fetch(request)
      } catch (error) {
        const saved = await cache.match(url.pathname)
        if (saved) return saved
        throw error
      }
    }
    return await cache.match(url.pathname) ?? fetch(request)
  })())
})
