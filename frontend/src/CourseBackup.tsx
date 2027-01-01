import { useEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Archive, CheckCircle2, Download, FileCheck2, FileJson, X } from 'lucide-react'
import { checkBackup, downloadBackup, type BackupReport, type Course } from './api'
import './backup.css'

const maxSize = 20 * 1024 * 1024
const metrics = ['conversations', 'messages', 'importedMessages', 'marks', 'words', 'mistakes', 'cards', 'reviews', 'batches'] as const

// Avoid sending an unrelated file (for example a full ChatGPT export) to the API.
// Only inspect the envelope. Send the original bytes so numbers and checksum survive.
async function isBackup(file: Blob, signal: AbortSignal) {
  if (!file.size || file.size > maxSize) return false
  signal.throwIfAborted()
  const worker = new Worker(new URL('./backup.worker.ts', import.meta.url), { type: 'module' })
  try {
    return await new Promise<boolean>((resolve, reject) => {
      signal.addEventListener('abort', () => reject(signal.reason), { once: true })
      worker.onmessage = event => resolve(event.data === true)
      worker.onerror = () => reject(new Error('unavailable'))
      worker.postMessage(file)
    })
  } finally {
    worker.terminate()
  }
}

function saveFile(blob: Blob, id: string) {
  const link = document.createElement('a')
  link.href = URL.createObjectURL(blob)
  link.download = 'easylearn-' + id + '.json'
  document.body.append(link)
  link.click()
  link.remove()
  setTimeout(() => URL.revokeObjectURL(link.href), 30_000)
}

export default function CourseBackup({ courses }: { courses: Course[] }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  return <>
    <button className="backup-open" onClick={() => setOpen(true)} aria-haspopup="dialog">
      <Archive size={18} />{t('backups')}
    </button>
    {open && <BackupDialog courses={courses} close={() => setOpen(false)} />}
  </>
}

function BackupDialog({ courses, close }: { courses: Course[]; close: () => void }) {
  const { t } = useTranslation()
  const ref = useRef<HTMLDialogElement>(null)
  const pending = useRef<AbortController | null>(null)
  const [checking, setChecking] = useState(!courses.length)
  const [id, setId] = useState(courses[0]?.id ?? '')
  const [file, setFile] = useState<File>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [saved, setSaved] = useState(false)
  const [report, setReport] = useState<BackupReport>()
  useEffect(() => {
    const dialog = ref.current!
    dialog.showModal()
    return () => {
      pending.current?.abort()
      dialog.close()
    }
  }, [])

  function clear() {
    setReport(undefined)
    setError('')
    setSaved(false)
  }

  async function run() {
    if (pending.current) return
    const controller = new AbortController()
    pending.current = controller
    const { signal } = controller
    setBusy(true)
    clear()
    try {
      if (checking) {
        if (!file || !(await isBackup(file, signal))) throw new Error('invalid')
        signal.throwIfAborted()
        setReport(await checkBackup(file, signal))
      } else {
        const blob = await downloadBackup(id, signal)
        if (!(await isBackup(blob, signal))) throw new Error('unavailable')
        signal.throwIfAborted()
        saveFile(blob, id)
        setSaved(true)
      }
    } catch (e) {
      if (!signal.aborted) setError(e instanceof Error && e.message === 'invalid' ? 'backupInvalid'
        : e instanceof Error && e.message === 'backupLarge' ? 'backupLarge' : 'backupFailed')
    } finally {
      pending.current = null
      setBusy(false)
    }
  }

  return <dialog className="backup" ref={ref} aria-labelledby="backup-title" onCancel={close}>
    <header>
      <h2 id="backup-title">{t('backups')}</h2>
      <button onClick={close} aria-label={t('close')}><X size={20} /></button>
    </header>
    <div className="backup-tabs">
      {[false, true].map(tab => <button key={String(tab)} aria-pressed={tab === checking}
        disabled={busy || (!tab && !courses.length)} onClick={() => {
          if (checking !== tab) { clear(); setFile(undefined); setChecking(tab) }
        }}>{t(tab ? 'backupCheckTab' : 'backupExportTab')}</button>)}
    </div>
    {checking ? <>
      {!report && <p>{t('backupCheckHint')}</p>}
      <label className="backup-file">
        <FileJson size={21} />
        <span>{file?.name ?? t('backupChoose')}</span>
        <input aria-label={t('backupChoose')} type="file" accept=".json,application/json" disabled={busy}
          onChange={event => {
            const next = event.target.files?.[0]
            clear()
            setFile(next)
            if (next && next.size > maxSize) setError('backupLarge')
          }} />
      </label>
    </> : <>
      <label>{t('backupCourse')}
        <select value={id} disabled={busy} onChange={e => { setId(e.target.value); clear() }}>
          {courses.map(course => <option key={course.id} value={course.id}>{course.title}</option>)}
        </select>
      </label>
      <p>{t('backupIncludes')}</p>
      <p className="backup-warning">{t('backupPrivate')}</p>
    </>}
    {!report && <button className="primary" onClick={run}
      disabled={busy || (checking ? !file || file.size > maxSize : !courses.some(c => c.id === id))}>
      {checking ? <FileCheck2 size={19} /> : <Download size={19} />}
      {t(busy ? 'backupBusy' : checking ? 'backupRun' : 'backupDownload')}
    </button>}
    {error && <p role="alert">{t(error)}</p>}
    {saved && <p role="status">{t('backupSaved')}</p>}
    {report && <section>
      <strong role="status"><CheckCircle2 size={18} />{t('backupValid')}</strong>
      <h3>{report.title}</h3>
      <dl>{metrics.map(metric => <div key={metric}>
        <dt>{t('backupMetrics.' + metric)}</dt><dd>{report[metric]}</dd>
      </div>)}</dl>
      <p>{t('backupUnchanged')}</p>
    </section>}
  </dialog>
}
