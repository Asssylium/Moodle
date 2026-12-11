import {ActionButton, FieldInput, FieldTextarea, FieldSelect} from './ui'
import {useCallback, useEffect, useState, type FormEvent} from 'react'

type Assignment = {id: number; sectionId: number; title: string; instructions: string;
  dueAt: string | null; isPublished: boolean; mySubmission: string | null;
  myGrade: number | null; myFeedback: string | null}
type AssignmentList = {canAuthor: boolean; items: Assignment[]}
type Submission = {userId: number; studentName: string; body: string; submittedAt: string;
  grade: number | null; feedback: string | null}

function localDateTimeInput(utc: string): string {
  const date = new Date(utc)
  const local = new Date(date.getTime() - date.getTimezoneOffset() * 60_000)
  return local.toISOString().slice(0, 16)
}

export default function Assignments({courseId, token, sections}: {
  courseId: number; token: string; sections: {id: number; title: string}[]
}) {
  const [list, setList] = useState<AssignmentList | null>(null)
  const [revision, setRevision] = useState(0)
  const [selected, setSelected] = useState<number | null>(null)
  const [submissions, setSubmissions] = useState<Submission[]>([])
  const [editId, setEditId] = useState<number | null>(null)
  const [sectionId, setSectionId] = useState('')
  const [title, setTitle] = useState('')
  const [instructions, setInstructions] = useState('')
  const [dueAt, setDueAt] = useState('')
  const [published, setPublished] = useState(false)
  const [submissionBody, setSubmissionBody] = useState('')
  const [grades, setGrades] = useState<Record<number, string>>({})
  const [feedback, setFeedback] = useState<Record<number, string>>({})
  const [message, setMessage] = useState('')
  const [busy, setBusy] = useState(false)
  const [now, setNow] = useState(() => Date.now())

  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 60_000)
    return () => clearInterval(timer)
  }, [])

  const request = useCallback(async function request<T>(path: string, method = 'GET', body?: unknown): Promise<T> {
    const response = await fetch(path, {method,
      headers: {Authorization: `Bearer ${token}`, ...(body ? {'Content-Type': 'application/json'} : {})},
      body: body ? JSON.stringify(body) : undefined})
    if (!response.ok) {
      const problem = await response.json().catch(() => ({})) as {message?: string}
      throw new Error(problem.message ?? `Request failed (${response.status}).`)
    }
    return response.status === 204 ? undefined as T : response.json() as Promise<T>
  }, [token])

  useEffect(() => {
    let active = true
    request<AssignmentList>(`/api/lms/courses/${courseId}/assignments`).then(result => {
      if (active) setList(result)
    }).catch((error: unknown) => {if (active) setMessage(error instanceof Error ? error.message : 'Unable to load assignments.')})
    return () => {active = false}
  }, [courseId, revision, request])

  useEffect(() => {
    if (!list?.canAuthor || selected === null) return
    let active = true
    request<Submission[]>(`/api/lms/assignments/${selected}/submissions`).then(result => {
      if (active) {
        setSubmissions(result)
        setGrades(Object.fromEntries(result.map(item => [item.userId, item.grade?.toString() ?? ''])))
        setFeedback(Object.fromEntries(result.map(item => [item.userId, item.feedback ?? ''])))
      }
    }).catch((error: unknown) => {if (active) setMessage(error instanceof Error ? error.message : 'Unable to load submissions.')})
    return () => {active = false}
  }, [selected, list, revision, request])

  async function perform(action: () => Promise<void>) {
    setBusy(true); setMessage('')
    try { await action() }
    catch (error) { setMessage(error instanceof Error ? error.message : 'Request failed.') }
    finally { setBusy(false) }
  }

  function saveAssignment(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void perform(async () => {
      const payload = {sectionId: Number(sectionId), title, instructions,
        dueAt: dueAt ? new Date(dueAt).toISOString() : null, isPublished: published}
      await request(editId === null ? `/api/lms/sections/${sectionId}/assignments` :
        `/api/lms/assignments/${editId}`, editId === null ? 'POST' : 'PATCH', payload)
      setEditId(null); setSectionId(''); setTitle(''); setInstructions(''); setDueAt(''); setPublished(false)
      setRevision(value => value + 1); setMessage('Assignment saved.')
    })
  }

  const chosen = list?.items.find(item => item.id === selected)
  return <section className="assignments">
    <h3>Assignments</h3>
    {message && <p className="notice" role="status">{message}</p>}
    {!list ? <p>Loading assignments…</p> : <>
      {list.items.length === 0 && <p>No assignments yet.</p>}
      {list.items.map(item => <article className="course-page" key={item.id}>
        <h4>{item.title} {list.canAuthor && !item.isPublished && <span className="badge">Draft</span>}</h4>
        <p className="page-body">{item.instructions}</p>
        {item.dueAt && <small>Due: {new Date(item.dueAt).toLocaleString()}</small>}
        {!list.canAuthor && <p>{item.myGrade === null ?
          item.mySubmission === null ? 'Not submitted' : 'Submitted · awaiting grade' :
          `Grade: ${item.myGrade}/100${item.myFeedback ? ` · ${item.myFeedback}` : ''}`}</p>}
        <div><ActionButton type="button" className="link-button" onClick={() => {
          setSelected(item.id); setSubmissionBody(item.mySubmission ?? '')
        }}>{list.canAuthor ? 'View submissions' : 'Write submission'}</ActionButton>
          {list.canAuthor && <ActionButton type="button" className="link-button" onClick={() => {
            setEditId(item.id); setSectionId(String(item.sectionId)); setTitle(item.title)
            setInstructions(item.instructions)
            setDueAt(item.dueAt ? localDateTimeInput(item.dueAt) : '')
            setPublished(item.isPublished)
          }}>Edit assignment</ActionButton>}
        </div>
      </article>)}
      {chosen && !list.canAuthor && <form className="stack-form" onSubmit={event => {
        event.preventDefault(); void perform(async () => {
          await request(`/api/lms/assignments/${chosen.id}/submission`, 'PUT', {body: submissionBody})
          setRevision(value => value + 1); setMessage('Submission saved.')
        })
      }}>
        <h4>Your submission: {chosen.title}</h4>
        <label htmlFor="submission-body">Plain-text answer</label>
        <FieldTextarea id="submission-body" value={submissionBody} maxLength={100000} required
          disabled={chosen.myGrade !== null || (chosen.dueAt !== null && Date.parse(chosen.dueAt) < now)}
          onChange={event => setSubmissionBody(event.target.value)} />
        <ActionButton disabled={busy || chosen.myGrade !== null || (chosen.dueAt !== null && Date.parse(chosen.dueAt) < now)}>Submit answer</ActionButton>
      </form>}
      {list.canAuthor && chosen && <div className="submissions"><h4>Submissions: {chosen.title}</h4>
        {submissions.length === 0 && <p>No submissions yet.</p>}
        {submissions.map(item => <form className="course-page stack-form" key={item.userId} onSubmit={event => {
          event.preventDefault(); void perform(async () => {
            await request(`/api/lms/assignments/${chosen.id}/submissions/${item.userId}/grade`, 'PATCH',
              {grade: Number(grades[item.userId]), feedback: feedback[item.userId]})
            setRevision(value => value + 1); setMessage('Grade saved.')
          })
        }}>
          <strong>{item.studentName}</strong><small>Submitted {new Date(item.submittedAt).toLocaleString()}</small>
          <p className="page-body">{item.body}</p>
          <label htmlFor={`grade-${item.userId}`}>Grade (0–100)</label>
          <FieldInput id={`grade-${item.userId}`} type="number" min="0" max="100" step="0.01" required
            value={grades[item.userId] ?? ''} onChange={event => setGrades(current => ({...current, [item.userId]: event.target.value}))} />
          <label htmlFor={`feedback-${item.userId}`}>Feedback</label>
          <FieldTextarea id={`feedback-${item.userId}`} maxLength={4000} value={feedback[item.userId] ?? ''}
            onChange={event => setFeedback(current => ({...current, [item.userId]: event.target.value}))} />
          <ActionButton disabled={busy}>Save grade</ActionButton>
        </form>)}
      </div>}
      {list.canAuthor && <form className="stack-form assignment-editor" onSubmit={saveAssignment}>
        <h4>{editId === null ? 'Create assignment' : 'Edit assignment'}</h4>
        <label htmlFor="assignment-section">Section</label>
        <FieldSelect id="assignment-section" value={sectionId} required disabled={editId !== null}
          onChange={event => setSectionId(event.target.value)}>
          <option value="">Choose section</option>{sections.map(section => <option key={section.id} value={section.id}>{section.title}</option>)}
        </FieldSelect>
        <label htmlFor="assignment-title">Title</label>
        <FieldInput id="assignment-title" value={title} required maxLength={255} onChange={event => setTitle(event.target.value)} />
        <label htmlFor="assignment-instructions">Instructions</label>
        <FieldTextarea id="assignment-instructions" value={instructions} maxLength={100000}
          onChange={event => setInstructions(event.target.value)} />
        <label htmlFor="assignment-due">Due date (optional)</label>
        <FieldInput id="assignment-due" type="datetime-local" value={dueAt} onChange={event => setDueAt(event.target.value)} />
        <label className="check-label"><FieldInput type="checkbox" checked={published}
          onChange={event => setPublished(event.target.checked)} /> Publish to students</label>
        <ActionButton disabled={busy}>Save assignment</ActionButton>
        {editId !== null && <ActionButton type="button" className="link-button" onClick={() => {
          setEditId(null); setSectionId(''); setTitle(''); setInstructions(''); setDueAt(''); setPublished(false)
        }}>Cancel editing</ActionButton>}
      </form>}
    </>}
  </section>
}
