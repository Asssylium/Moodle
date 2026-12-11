import {ActionButton, FieldInput, FieldTextarea, FieldSelect, Panel} from './ui'
import {useEffect, useState, type FormEvent} from 'react'
import Assignments from './Assignments'
import Gradebook from './Gradebook'
import CourseFiles from './CourseFiles'
import Quizzes from './Quizzes'

type Page = {id: number; sectionId: number; title: string; body: string; isPublished: boolean}
type Section = {id: number; title: string; pages: Page[]}
type Content = {courseId: number; canAuthor: boolean; sections: Section[]}

export default function CourseContent({courseId, token, onBack}: {
  courseId: number; token: string; onBack: () => void
}) {
  const [content, setContent] = useState<Content | null>(null)
  const [revision, setRevision] = useState(0)
  const [sectionTitle, setSectionTitle] = useState('')
  const [sectionId, setSectionId] = useState('')
  const [pageId, setPageId] = useState<number | null>(null)
  const [title, setTitle] = useState('')
  const [body, setBody] = useState('')
  const [published, setPublished] = useState(false)
  const [message, setMessage] = useState('')
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    const controller = new AbortController()
    fetch(`/api/lms/courses/${courseId}/content`, {
      headers: {Authorization: `Bearer ${token}`}, signal: controller.signal,
    }).then(async response => {
      if (!response.ok) throw new Error(`Unable to load course content (${response.status}).`)
      return response.json() as Promise<Content>
    }).then(result => setContent(result))
      .catch((error: unknown) => {if (!controller.signal.aborted) setMessage(error instanceof Error ? error.message : 'Unable to load content.')})
    return () => controller.abort()
  }, [courseId, token, revision])

  async function write(path: string, method: string, payload: unknown) {
    const response = await fetch(path, {
      method,
      headers: {Authorization: `Bearer ${token}`, 'Content-Type': 'application/json'},
      body: JSON.stringify(payload),
    })
    if (!response.ok) {
      const problem = await response.json().catch(() => ({})) as {message?: string}
      throw new Error(problem.message ?? `Save failed (${response.status}).`)
    }
    setRevision(value => value + 1)
  }

  async function perform(action: () => Promise<void>) {
    setBusy(true); setMessage('')
    try { await action() }
    catch (error) { setMessage(error instanceof Error ? error.message : 'Save failed.') }
    finally { setBusy(false) }
  }

  function createSection(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void perform(async () => {
      await write(`/api/lms/courses/${courseId}/sections`, 'POST', {title: sectionTitle})
      setSectionTitle(''); setMessage('Section created.')
    })
  }

  function savePage(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void perform(async () => {
      await write(pageId === null ? `/api/lms/sections/${sectionId}/pages` : `/api/lms/pages/${pageId}`,
        pageId === null ? 'POST' : 'PATCH', {title, body, isPublished: published})
      setPageId(null); setTitle(''); setBody(''); setPublished(false)
      setMessage('Page saved.')
    })
  }

  return <Panel className="panel course-content">
    <ActionButton type="button" className="link-button" onClick={onBack}>← Back to courses</ActionButton>
    <h2>Course content</h2>
    {message && <p className="notice" role="status">{message}</p>}
    {!content ? <p>Loading content…</p> : <>
      {content.sections.length === 0 && <p>No sections yet.</p>}
      {content.sections.map(section => <div className="course-section" key={section.id}>
        <h3>{section.title}</h3>
        {section.pages.length === 0 && <p>No {content.canAuthor ? '' : 'published '}pages yet.</p>}
        {section.pages.map(page => <article className="course-page" key={page.id}>
          <h4>{page.title} {content.canAuthor && !page.isPublished && <span className="badge">Draft</span>}</h4>
          <p className="page-body">{page.body}</p>
          {content.canAuthor && <ActionButton className="link-button" type="button" onClick={() => {
            setPageId(page.id); setSectionId(String(section.id)); setTitle(page.title)
            setBody(page.body); setPublished(page.isPublished)
          }}>Edit page</ActionButton>}
        </article>)}
      </div>)}
      {content.canAuthor && <div className="core-grid">
        <div><h3>New section</h3><form className="stack-form" onSubmit={createSection}>
          <label htmlFor="section-title">Section title</label>
          <FieldInput id="section-title" value={sectionTitle} required maxLength={255}
            onChange={event => setSectionTitle(event.target.value)} />
          <ActionButton disabled={busy}>Create section</ActionButton>
        </form></div>
        <div><h3>{pageId === null ? 'New page' : 'Edit page'}</h3>
          <form className="stack-form" onSubmit={savePage}>
            <label htmlFor="page-section">Section</label>
            <FieldSelect id="page-section" value={sectionId} required disabled={pageId !== null}
              onChange={event => setSectionId(event.target.value)}>
              <option value="">Choose section</option>
              {content.sections.map(section => <option key={section.id} value={section.id}>{section.title}</option>)}
            </FieldSelect>
            <label htmlFor="page-title">Page title</label>
            <FieldInput id="page-title" value={title} required maxLength={255} onChange={event => setTitle(event.target.value)} />
            <label htmlFor="page-body">Plain-text content</label>
            <FieldTextarea id="page-body" value={body} maxLength={100000} onChange={event => setBody(event.target.value)} />
            <label className="check-label"><FieldInput type="checkbox" checked={published}
              onChange={event => setPublished(event.target.checked)} /> Publish to students</label>
            <ActionButton disabled={busy}>{pageId === null ? 'Create page' : 'Save page'}</ActionButton>
            {pageId !== null && <ActionButton type="button" className="link-button" onClick={() => {
              setPageId(null); setTitle(''); setBody(''); setPublished(false)
            }}>Cancel editing</ActionButton>}
          </form>
        </div>
      </div>}
      <Assignments courseId={courseId} token={token} sections={content.sections} />
      <CourseFiles courseId={courseId} token={token} canAuthor={content.canAuthor} />
      <Quizzes courseId={courseId} token={token} canAuthor={content.canAuthor} sections={content.sections} />
      <Gradebook courseId={courseId} token={token} />
    </>}
  </Panel>
}
