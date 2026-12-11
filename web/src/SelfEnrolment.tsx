import {ActionButton, FieldInput, FieldSelect, Panel} from './ui'
import {useEffect, useState, type FormEvent} from 'react'

type Course = {id: number; title: string; summary: string}
type Config = {enabled: boolean; hasKey: boolean}

export default function SelfEnrolment({token, isAdmin, courses, onEnrolled}: {
  token: string; isAdmin: boolean; courses: Course[]; onEnrolled: () => void
}) {
  const [options, setOptions] = useState<Course[]>([])
  const [courseId, setCourseId] = useState('')
  const [config, setConfig] = useState<Config | null>(null)
  const [enabled, setEnabled] = useState(false)
  const [key, setKey] = useState('')
  const [message, setMessage] = useState('')
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    if (isAdmin) return
    let active = true
    fetch('/api/lms/enrolment-options', {headers: {Authorization: `Bearer ${token}`}})
      .then(async response => {
        if (!response.ok) throw new Error(`Unable to load courses (${response.status}).`)
        return response.json() as Promise<Course[]>
      }).then(result => {if (active) setOptions(result)})
      .catch((error: unknown) => {if (active) setMessage(error instanceof Error ? error.message : 'Unable to load courses.')})
    return () => {active = false}
  }, [token, isAdmin])

  useEffect(() => {
    if (!isAdmin || !courseId) return
    const controller = new AbortController()
    fetch(`/api/lms/courses/${courseId}/self-enrolment`, {
      headers: {Authorization: `Bearer ${token}`}, signal: controller.signal,
    }).then(async response => {
      if (!response.ok) throw new Error(`Unable to load enrolment settings (${response.status}).`)
      return response.json() as Promise<Config>
    }).then(result => {setConfig(result); setEnabled(result.enabled)})
      .catch((error: unknown) => {if (!controller.signal.aborted) setMessage(error instanceof Error ? error.message : 'Unable to load settings.')})
    return () => controller.abort()
  }, [token, isAdmin, courseId])

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!courseId) return
    setBusy(true); setMessage('')
    const providedKey = Boolean(key)
    const path = isAdmin ? `/api/lms/courses/${courseId}/self-enrolment` :
      `/api/lms/courses/${courseId}/self-enrol`
    void fetch(path, {
      method: isAdmin ? 'PUT' : 'POST',
      headers: {Authorization: `Bearer ${token}`, 'Content-Type': 'application/json'},
      body: JSON.stringify(isAdmin ? {enabled, key: key || null} : {key}),
    }).then(async response => {
      if (!response.ok) {
        const problem = await response.json().catch(() => ({})) as {message?: string}
        throw new Error(problem.message ?? `Enrolment request failed (${response.status}).`)
      }
      setKey('')
      if (isAdmin) {
        setConfig({enabled, hasKey: Boolean(config?.hasKey || providedKey)})
        setMessage(enabled ? 'Self-enrolment enabled.' : 'Self-enrolment disabled.')
      } else {
        onEnrolled(); setMessage('Enrolled in course.')
      }
    }).catch((error: unknown) => setMessage(error instanceof Error ? error.message : 'Enrolment request failed.'))
      .finally(() => setBusy(false))
  }

  const choices = isAdmin ? courses : options
  return <Panel className="panel self-enrolment">
    <h2>{isAdmin ? 'Self-enrolment settings' : 'Join a course'}</h2>
    <p><small>{isAdmin ? 'Manual enrolment remains available. A course key lets students enrol themselves.' :
      'Ask your teacher for the course enrolment key.'}</small></p>
    {message && <p className="notice" role="status">{message}</p>}
    <form className="stack-form" onSubmit={submit}>
      <label htmlFor="self-course">Course</label>
      <FieldSelect id="self-course" value={courseId} required onChange={event => {
        setCourseId(event.target.value); setConfig(null); setEnabled(false); setKey(''); setMessage('')
      }}><option value="">Choose course</option>
        {choices.map(course => <option key={course.id} value={course.id}>{course.title}</option>)}
      </FieldSelect>
      {isAdmin && courseId && config && <label className="check-label">
        <FieldInput type="checkbox" checked={enabled} onChange={event => setEnabled(event.target.checked)} />
        Allow students to self-enrol
      </label>}
      {courseId && (!isAdmin || config) && <>
        <label htmlFor="self-key">{isAdmin ? config?.hasKey ? 'New key (leave blank to keep current)' : 'Enrolment key (12+ characters)' : 'Enrolment key'}</label>
        <FieldInput id="self-key" type="password" value={key} autoComplete="off"
          required={!isAdmin || enabled && !config?.hasKey} minLength={isAdmin ? 12 : undefined}
          onChange={event => setKey(event.target.value)} />
        <ActionButton disabled={busy}>{isAdmin ? 'Save enrolment settings' : 'Join course'}</ActionButton>
      </>}
    </form>
  </Panel>
}
