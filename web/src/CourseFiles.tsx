import {ActionButton, FieldInput} from './ui'
import {useCallback, useEffect, useState, type FormEvent} from 'react'

type CourseFile = {id: number; fileName: string; sizeBytes: number; isPublished: boolean; uploadedAt: string}

export default function CourseFiles({courseId, token, canAuthor}: {
  courseId: number; token: string; canAuthor: boolean
}) {
  const [files, setFiles] = useState<CourseFile[]>([])
  const [selected, setSelected] = useState<File | null>(null)
  const [published, setPublished] = useState(false)
  const [revision, setRevision] = useState(0)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState('')

  const load = useCallback(async () => {
    const response = await fetch(`/api/lms/courses/${courseId}/files`,
      {headers: {Authorization: `Bearer ${token}`}})
    if (!response.ok) throw new Error(`Unable to load files (${response.status}).`)
    return response.json() as Promise<CourseFile[]>
  }, [courseId, token])

  useEffect(() => {
    let active = true
    load().then(result => {if (active) setFiles(result)})
      .catch((error: unknown) => {if (active) setMessage(error instanceof Error ? error.message : 'Unable to load files.')})
    return () => {active = false}
  }, [load, revision])

  async function perform(action: () => Promise<void>) {
    setBusy(true); setMessage('')
    try { await action() }
    catch (error) { setMessage(error instanceof Error ? error.message : 'File request failed.') }
    finally { setBusy(false) }
  }

  function upload(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!selected) return
    const formElement = event.currentTarget
    void perform(async () => {
      if (selected.size > 10 * 1024 * 1024) throw new Error('Maximum file size is 10 MB.')
      const form = new FormData()
      form.append('file', selected)
      form.append('isPublished', String(published))
      const response = await fetch(`/api/lms/courses/${courseId}/files`, {
        method: 'POST', headers: {Authorization: `Bearer ${token}`}, body: form,
      })
      if (!response.ok) {
        const problem = await response.json().catch(() => ({})) as {message?: string}
        throw new Error(problem.message ?? `Upload failed (${response.status}).`)
      }
      setSelected(null); setPublished(false); setRevision(value => value + 1)
      setMessage('File uploaded.')
      formElement.reset()
    })
  }

  function download(file: CourseFile) {
    void perform(async () => {
      const response = await fetch(`/api/lms/files/${file.id}/download`,
        {headers: {Authorization: `Bearer ${token}`}})
      if (!response.ok) throw new Error(`Download failed (${response.status}).`)
      const url = URL.createObjectURL(await response.blob())
      const anchor = document.createElement('a')
      anchor.href = url; anchor.download = file.fileName
      document.body.append(anchor); anchor.click(); anchor.remove()
      setTimeout(() => URL.revokeObjectURL(url), 60_000)
    })
  }

  function changePublication(file: CourseFile) {
    void perform(async () => {
      const response = await fetch(`/api/lms/files/${file.id}/publication`, {
        method: 'PATCH', headers: {Authorization: `Bearer ${token}`, 'Content-Type': 'application/json'},
        body: JSON.stringify({isPublished: !file.isPublished}),
      })
      if (!response.ok) throw new Error(`Unable to change publication (${response.status}).`)
      setRevision(value => value + 1)
      setMessage(file.isPublished ? 'File hidden from students.' : 'File published to students.')
    })
  }

  return <section className="course-files">
    <h3>Course files</h3>
    {message && <p className="notice" role="status">{message}</p>}
    {files.length === 0 ? <p>No files yet.</p> : <ul className="file-list">{files.map(file => <li key={file.id}>
      <span><strong>{file.fileName}</strong> <small>({Math.ceil(file.sizeBytes / 1024)} KB)</small>
        {canAuthor && !file.isPublished && <span className="badge">Draft</span>}</span>
      <div><ActionButton type="button" className="link-button" disabled={busy} onClick={() => download(file)}>Download</ActionButton>
        {canAuthor && <ActionButton type="button" className="link-button" disabled={busy}
          onClick={() => changePublication(file)}>{file.isPublished ? 'Hide' : 'Publish'}</ActionButton>}</div>
    </li>)}</ul>}
    {canAuthor && <form className="stack-form" onSubmit={upload}>
      <h4>Upload file</h4>
      <label htmlFor="course-file">File (maximum 10 MB)</label>
      <FieldInput id="course-file" type="file" required onChange={event => setSelected(event.target.files?.[0] ?? null)} />
      <label className="check-label"><FieldInput type="checkbox" checked={published}
        onChange={event => setPublished(event.target.checked)} /> Publish to students</label>
      <ActionButton disabled={busy || !selected}>Upload</ActionButton>
    </form>}
  </section>
}
