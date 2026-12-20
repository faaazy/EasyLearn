import { BlobReader, ZipReader } from '@zip.js/zip.js/lib/zip-core-native.js'
import { parseExport, type Chat } from './parse'

export const maxBytes = 32 * 1024 * 1024
export const maxRecords = 50_000
const maxFiles = 100
const maxEntries = 10_000

// Share the budget across all selected files, including every matching ZIP member.
export async function readExport(files: File[]): Promise<Chat[]> {
  const records = { remaining: maxRecords }
  const chats: Chat[] = []
  let bytes = maxBytes
  let entries = maxEntries
  let parts = maxFiles
  function consume(size: number) {
    bytes -= size
    if (bytes < 0) throw new Error('limit')
  }
  function parse(text: string) {
    const value = JSON.parse(text.replace(/^\uFEFF/, ''))
    for (const chat of parseExport(value, records)) chats.push(chat)
  }
  if (files.length > maxFiles) throw new Error('limit')
  for (const file of files) {
    if (/\.json$/i.test(file.name)) {
      if (--parts < 0) throw new Error('limit')
      consume(file.size)
      parse(await file.text())
      continue
    }
    if (!/\.zip$/i.test(file.name)) throw new Error('schema')
    if (file.size > 256 * 1024 * 1024) throw new Error('limit')
    const zip = new ZipReader(new BlobReader(file), { useWebWorkers: false, checkCrc32: true })
    let found = false
    try {
      for await (const entry of zip.getEntriesGenerator()) {
        if (--entries < 0) throw new Error('limit')
        if (entry.directory || !/(^|\/)conversations(?:[-_]\d+)?\.json$/i.test(entry.filename))
          continue
        found = true
        if (--parts < 0 || entry.uncompressedSize > bytes) throw new Error('limit')
        if (entry.encrypted) throw new Error('archive')
        // Count actual output too. ZIP headers alone cannot enforce the limit.
        const decoder = new TextDecoder('utf-8', { fatal: true })
        let text = ''
        await entry.getData(
          new WritableStream<Uint8Array>({
            write(chunk) {
              consume(chunk.byteLength)
              text += decoder.decode(chunk, { stream: true })
            },
          }),
        )
        parse(text + decoder.decode())
      }
    } finally {
      await zip.close()
    }
    if (!found) throw new Error('noFiles')
  }
  if (!chats.length) throw new Error('schema')
  return chats
}
