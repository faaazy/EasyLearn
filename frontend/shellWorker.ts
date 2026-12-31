import { createHash } from 'node:crypto'
import { readFileSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'
import type { Plugin } from 'vite'

// Use the final output, including the hashed lazy chunks and the public icons.
export function shellWorker(): Plugin {
  return {
    name: 'easylearn-shell',
    apply: 'build',
    writeBundle({ dir }, bundle) {
      if (!dir) throw new Error('Missing build directory')
      const files = [
        'index.html', 'manifest.webmanifest', 'mark.svg',
        'icons/icon-192.png', 'icons/icon-512.png', 'icons/icon-maskable-512.png',
        'icons/apple-touch-icon.png',
        'grammar.svg', 'lesson.svg', 'speaking.svg', 'lake.svg', 'london.webp',
        ...Object.keys(bundle).filter(file => /^assets\/.+\.(js|css|woff2)$/.test(file)).sort(),
      ]
      const urls = files.map(file => file === 'index.html' ? '/' : '/' + file)
      const template = readFileSync(new URL('./sw.js', import.meta.url), 'utf8')
      const hash = createHash('sha256').update(template).update(JSON.stringify(urls))
      for (const file of files) hash.update(readFileSync(join(dir, file)))
      writeFileSync(join(dir, 'sw.js'), template
        .replace('__VERSION__', hash.digest('hex').slice(0, 20))
        .replace('__URLS__', JSON.stringify(urls)))
    },
  }
}
