import {useEffect, useState, type FormEvent} from 'react'
import CourseTools from './CourseTools'
import QuizForumTools from './QuizForumTools'
import ChoiceGlossaryTools from './ChoiceGlossaryTools'
import PrivateFiles from './PrivateFiles'
import ImportedNotifications from './ImportedNotifications'
import AccountManagement from './AccountManagement'
import MyProfile from './MyProfile'
import SelfEnrolment from './SelfEnrolment'

type User = {id: number; email: string; displayName: string; role: string; isActive: boolean}
type Course = {id: number; title: string; summary: string; enrolmentRole: string | null}
export type Activity = {
  id: number; type: 'page' | 'url' | 'assignment' | 'quiz' | 'forum' | 'choice' | 'glossary' | 'legacy'
  title: string; content: string; url: string | null; sourcePlugin: string | null
}
type Section = {id: number; sectionNumber: number; name: string; summary: string; activities: Activity[]}
type CourseContent = {courseId: number; title: string; sections: Section[]}
type Session = {token: string; user: User}
type ImportResult = {
  usersCreated: number; coursesCreated: number; sectionsCreated: number; activitiesCreated: number
  enrolmentsCreated: number; unsupportedModules: string[]; accountsNeedingPasswordReset: {id: number; email: string}[]
  filesImported: number; filesSkipped: number; gradesImported: number; messagesImported: number
  groupsImported: number; completionsImported: number; historyRecordsSkipped: number; notificationsImported: number
  quizAttemptsImported: number; forumDiscussionsImported: number
  differences: {entity: string; missingFromExport: number}[]
}

async function request<T>(path: string, method: string, token: string, body?: unknown): Promise<T> {
  const response = await fetch(path, {
    method,
    headers: {...(token ? {Authorization: `Bearer ${token}`} : {}),
      ...(body ? {'Content-Type': 'application/json'} : {})},
    body: body ? JSON.stringify(body) : undefined,
  })
  if (!response.ok) {
    const problem = await response.json().catch(() => ({})) as {message?: string; detail?: string}
    throw new Error(problem.message ?? problem.detail ?? `Request failed (${response.status}).`)
  }
  return response.status === 204 ? undefined as T : response.json() as Promise<T>
}

export default function CoreLms({onShowAi, onPreview}: {onShowAi: () => void; onPreview: () => void}) {
  const [session, setSession] = useState<Session | null>(null)
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [name, setName] = useState('')
  const [bootstrapKey, setBootstrapKey] = useState('')
  const [showBootstrap, setShowBootstrap] = useState(false)
  const [courses, setCourses] = useState<Course[]>([])
  const [contents, setContents] = useState<Record<number, Section[]>>({})
  const [users, setUsers] = useState<User[]>([])
  const [revision, setRevision] = useState(0)
  const [title, setTitle] = useState('')
  const [summary, setSummary] = useState('')
  const [newEmail, setNewEmail] = useState('')
  const [newName, setNewName] = useState('')
  const [newPassword, setNewPassword] = useState('')
  const [importFile, setImportFile] = useState<File | null>(null)
  const [importResult, setImportResult] = useState<ImportResult | null>(null)
  const [importPasswords, setImportPasswords] = useState<Record<number, string>>({})
  const [newRole, setNewRole] = useState('student')
  const [courseId, setCourseId] = useState('')
  const [userId, setUserId] = useState('')
  const [enrolRole, setEnrolRole] = useState('student')
  const [contentCourseId, setContentCourseId] = useState('')
  const [sectionNumber, setSectionNumber] = useState('1')
  const [sectionName, setSectionName] = useState('')
  const [sectionSummary, setSectionSummary] = useState('')
  const [activitySectionId, setActivitySectionId] = useState('')
  const [activityType, setActivityType] = useState<Activity['type']>('page')
  const [activityTitle, setActivityTitle] = useState('')
  const [activityContent, setActivityContent] = useState('')
  const [activityUrl, setActivityUrl] = useState('')
  const [editingSectionId, setEditingSectionId] = useState<number | null>(null)
  const [editingSectionNumber, setEditingSectionNumber] = useState('')
  const [editingSectionName, setEditingSectionName] = useState('')
  const [editingSectionSummary, setEditingSectionSummary] = useState('')
  const [editingActivityId, setEditingActivityId] = useState<number | null>(null)
  const [editingActivityType, setEditingActivityType] = useState<Activity['type']>('page')
  const [editingActivityTitle, setEditingActivityTitle] = useState('')
  const [editingActivityContent, setEditingActivityContent] = useState('')
  const [editingActivityUrl, setEditingActivityUrl] = useState('')
  const [message, setMessage] = useState('')
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    if (!session) return
    let active = true
    Promise.all([
      request<Course[]>('/api/lms/courses', 'GET', session.token),
      session.user.role === 'admin' ? request<User[]>('/api/lms/users', 'GET', session.token) : Promise.resolve([]),
    ]).then(async ([nextCourses, nextUsers]) => {
      const nextContents = await Promise.all(nextCourses.map(async course =>
        [course.id, (await request<CourseContent>(`/api/lms/courses/${course.id}/content`, 'GET', session.token)).sections] as const))
      if (active) {
        setCourses(nextCourses)
        setContents(Object.fromEntries(nextContents))
        setUsers(nextUsers)
      }
    }).catch((error: unknown) => {if (active) setMessage(error instanceof Error ? error.message : 'Unable to load data.')})
    return () => {active = false}
  }, [session, revision])

  async function perform(action: () => Promise<void>) {
    setBusy(true)
    setMessage('')
    try { await action() }
    catch (error) { setMessage(error instanceof Error ? error.message : 'Request failed.') }
    finally { setBusy(false) }
  }

  const manageableCourses = courses.filter(course =>
    session?.user.role === 'admin' || course.enrolmentRole === 'teacher')
  const manageableSections = manageableCourses.flatMap(course =>
    (contents[course.id] ?? []).map(section => ({...section, courseTitle: course.title})))

  function signIn(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void perform(async () => {
      const result = await request<Session>('/api/auth/login', 'POST', '', {email, password})
      setSession(result)
      setPassword('')
      setMessage(`Signed in as ${result.user.displayName}.`)
    })
  }

  function bootstrap(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void perform(async () => {
      await request<User>('/api/auth/bootstrap', 'POST', bootstrapKey,
        {email, displayName: name, password, role: 'admin'})
      const result = await request<Session>('/api/auth/login', 'POST', '', {email, password})
      setSession(result)
      setPassword('')
      setBootstrapKey('')
      setMessage('Administrator account created.')
    })
  }

  return <main className="shell core-lms">
    <header>
      <p className="eyebrow">Forma · Live workspace</p>
      <h1>Learning management</h1>
      <p>Sign in to access your institution’s courses and records.</p>
      <button type="button" className="link-button" onClick={onShowAi}>AI provider settings</button>
    </header>
    {message && <p className="notice" role="status">{message}</p>}
    {!session ? <section className="panel auth-panel">
      <h2>{showBootstrap ? 'Create first administrator' : 'Sign in'}</h2>
      <p>{showBootstrap ? 'This works once on a new database. Use the migration administrator key.' : 'Your session stays in this browser tab only.'}</p>
      <form className="stack-form" onSubmit={showBootstrap ? bootstrap : signIn}>
        {showBootstrap && <><label htmlFor="bootstrap-key">Migration administrator key</label>
          <input id="bootstrap-key" type="password" value={bootstrapKey} required onChange={event => setBootstrapKey(event.target.value)} />
          <label htmlFor="admin-name">Display name</label>
          <input id="admin-name" value={name} required maxLength={200} onChange={event => setName(event.target.value)} /></>}
        <label htmlFor="login-email">Email</label>
        <input id="login-email" type="email" value={email} required onChange={event => setEmail(event.target.value)} />
        <label htmlFor="login-password">Password</label>
        <input id="login-password" type="password" value={password} required minLength={showBootstrap ? 12 : undefined}
          autoComplete={showBootstrap ? 'new-password' : 'current-password'} onChange={event => setPassword(event.target.value)} />
        <button type="submit" disabled={busy}>{showBootstrap ? 'Create administrator' : 'Sign in'}</button>
      </form>
      <button className="link-button" type="button" onClick={() => {setShowBootstrap(!showBootstrap); setMessage('')}}>
        {showBootstrap ? 'Back to sign in' : 'New database? Create first administrator'}
      </button>
      <div><button className="link-button" type="button" onClick={onPreview}>Return to demo workspace</button></div>
    </section> : <>
      <div className="session-bar"><span>{session.user.displayName} · {session.user.role}</span>
        <button type="button" onClick={() => void perform(async () => {
          await request<void>('/api/lms/logout', 'POST', session.token)
          setSession(null); setCourses([]); setContents({}); setUsers([]); setMessage('Signed out.')
        })}>Sign out</button></div>
      <PrivateFiles token={session.token} />
      <ImportedNotifications token={session.token} />
      <section className="panel">
        <h2>{session.user.role === 'admin' ? 'All courses' : 'My courses'} <span className="count">{courses.length}</span></h2>
        {courses.length ? <ul className="course-list">{courses.map(course => <li key={course.id}>
          <strong>{course.title}</strong>{course.enrolmentRole && <span className="badge enabled">{course.enrolmentRole}</span>}
          {course.summary && <p>{course.summary}</p>}
          {(contents[course.id] ?? []).map(section => <section className="course-section" key={section.id}>
            <h3>{section.sectionNumber === 0 ? 'General' : `${section.sectionNumber}. ${section.name}`}</h3>
            {section.sectionNumber === 0 && <strong>{section.name}</strong>}
            {section.summary && <p>{section.summary}</p>}
            {(session.user.role === 'admin' || course.enrolmentRole === 'teacher') && <div className="content-actions">
              <button type="button" onClick={() => {
                setEditingSectionId(section.id)
                setEditingSectionNumber(String(section.sectionNumber))
                setEditingSectionName(section.name)
                setEditingSectionSummary(section.summary)
              }}>Edit section</button>
              <button type="button" onClick={() => {
                if (!window.confirm(`Delete section "${section.name}" and all its activities?`)) return
                void perform(async () => {
                  await request<void>(`/api/lms/sections/${section.id}`, 'DELETE', session.token)
                  setRevision(value => value + 1)
                  setMessage('Section deleted.')
                })
              }}>Delete section</button>
            </div>}
            {editingSectionId === section.id && <form className="stack-form content-edit-form" onSubmit={event => {
              event.preventDefault()
              void perform(async () => {
                await request<void>(`/api/lms/sections/${section.id}`, 'PUT', session.token, {
                  sectionNumber: Number(editingSectionNumber), name: editingSectionName, summary: editingSectionSummary,
                })
                setEditingSectionId(null)
                setRevision(value => value + 1)
                setMessage('Section updated.')
              })
            }}>
              <label htmlFor={`edit-section-number-${section.id}`}>Section number</label>
              <input id={`edit-section-number-${section.id}`} type="number" min={0} max={999}
                value={editingSectionNumber} required onChange={event => setEditingSectionNumber(event.target.value)} />
              <label htmlFor={`edit-section-name-${section.id}`}>Section name</label>
              <input id={`edit-section-name-${section.id}`} value={editingSectionName} maxLength={255} required
                onChange={event => setEditingSectionName(event.target.value)} />
              <label htmlFor={`edit-section-summary-${section.id}`}>Summary</label>
              <textarea id={`edit-section-summary-${section.id}`} value={editingSectionSummary} maxLength={2000}
                onChange={event => setEditingSectionSummary(event.target.value)} />
              <button disabled={busy}>Save section</button>
            </form>}
            {section.activities.map(activity => <article className="course-activity" key={activity.id}>
              <strong>{activity.title}</strong>
              {activity.type === 'url' ?
                <p><a href={activity.url ?? undefined} target="_blank" rel="noreferrer">{activity.url}</a></p> :
                <p><span className="badge">{activity.type === 'legacy' ? activity.sourcePlugin : activity.type}</span> {activity.content}</p>}
              {(session.user.role === 'admin' || course.enrolmentRole === 'teacher') && <div className="content-actions">
                {activity.type !== 'legacy' && <button type="button" onClick={() => {
                    setEditingActivityId(activity.id)
                    setEditingActivityType(activity.type)
                    setEditingActivityTitle(activity.title)
                    setEditingActivityContent(activity.content)
                    setEditingActivityUrl(activity.url ?? '')
                  }}>Edit activity</button>}
                <button type="button" onClick={() => {
                  if (!window.confirm(`Delete activity "${activity.title}"?`)) return
                  void perform(async () => {
                    await request<void>(`/api/lms/activities/${activity.id}`, 'DELETE', session.token)
                    setRevision(value => value + 1)
                    setMessage('Activity deleted.')
                  })
                }}>Delete activity</button>
              </div>}
              {editingActivityId === activity.id && <form className="stack-form content-edit-form" onSubmit={event => {
                event.preventDefault()
                void perform(async () => {
                  await request<void>(`/api/lms/activities/${activity.id}`, 'PUT', session.token, {
                    type: editingActivityType,
                    title: editingActivityTitle,
                    content: editingActivityContent,
                    url: editingActivityType === 'url' ? editingActivityUrl : null,
                  })
                  setEditingActivityId(null)
                  setRevision(value => value + 1)
                  setMessage('Activity updated.')
                })
              }}>
                <label htmlFor={`edit-activity-type-${activity.id}`}>Activity type</label>
                <select id={`edit-activity-type-${activity.id}`} value={editingActivityType}
                  onChange={event => setEditingActivityType(event.target.value as Activity['type'])}>
                  <option value="page">Text page</option><option value="url">External URL</option>
                  <option value="assignment">Assignment</option><option value="quiz">Quiz</option><option value="forum">Forum</option>
                  <option value="choice">Choice poll</option><option value="glossary">Glossary</option>
                </select>
                <label htmlFor={`edit-activity-title-${activity.id}`}>Title</label>
                <input id={`edit-activity-title-${activity.id}`} value={editingActivityTitle} maxLength={255} required
                  onChange={event => setEditingActivityTitle(event.target.value)} />
                {editingActivityType !== 'url' ? <>
                  <label htmlFor={`edit-activity-content-${activity.id}`}>Description</label>
                  <textarea id={`edit-activity-content-${activity.id}`} value={editingActivityContent} maxLength={100000}
                    onChange={event => setEditingActivityContent(event.target.value)} />
                </> : <>
                  <label htmlFor={`edit-activity-url-${activity.id}`}>HTTP or HTTPS URL</label>
                  <input id={`edit-activity-url-${activity.id}`} type="url" value={editingActivityUrl} maxLength={2048}
                    required onChange={event => setEditingActivityUrl(event.target.value)} />
                </>}
                <button disabled={busy}>Save activity</button>
              </form>}
            </article>)}
          </section>)}
          <CourseTools courseId={course.id} token={session.token} userId={session.user.id}
            canManage={session.user.role === 'admin' || course.enrolmentRole === 'teacher'}
            activities={(contents[course.id] ?? []).flatMap(section => section.activities)} />
          <QuizForumTools token={session.token}
            canManage={session.user.role === 'admin' || course.enrolmentRole === 'teacher'}
            activities={(contents[course.id] ?? []).flatMap(section => section.activities)} />
          <ChoiceGlossaryTools token={session.token} userId={session.user.id}
            canManage={session.user.role === 'admin' || course.enrolmentRole === 'teacher'}
            activities={(contents[course.id] ?? []).flatMap(section => section.activities)} />
        </li>)}</ul> : <p>No courses yet.</p>}
      </section>
      {manageableCourses.length > 0 && <div className="core-grid">
        <section className="panel"><h2>Course content</h2>
          <form className="stack-form" onSubmit={event => {event.preventDefault(); void perform(async () => {
            const result = await request<{id: number}>(`/api/lms/courses/${contentCourseId}/sections`, 'POST', session.token,
              {sectionNumber: Number(sectionNumber), name: sectionName, summary: sectionSummary})
            setActivitySectionId(String(result.id))
            setSectionName(''); setSectionSummary(''); setRevision(value => value + 1); setMessage('Section created.')
          })}}>
            <label htmlFor="content-course">Course</label>
            <select id="content-course" value={contentCourseId} required onChange={event => setContentCourseId(event.target.value)}>
              <option value="">Choose course</option>{manageableCourses.map(course => <option key={course.id} value={course.id}>{course.title}</option>)}
            </select>
            <label htmlFor="section-number">Section number (0 is General)</label>
            <input id="section-number" type="number" min={0} max={999} value={sectionNumber} required
              onChange={event => setSectionNumber(event.target.value)} />
            <label htmlFor="section-name">Section name</label>
            <input id="section-name" value={sectionName} maxLength={255} required onChange={event => setSectionName(event.target.value)} />
            <label htmlFor="section-summary">Section summary</label>
            <textarea id="section-summary" value={sectionSummary} maxLength={2000}
              onChange={event => setSectionSummary(event.target.value)} />
            <button disabled={busy || manageableCourses.length === 0}>Create section</button>
          </form>
          <form className="stack-form edit-form" onSubmit={event => {event.preventDefault(); void perform(async () => {
            await request<{id: number}>(`/api/lms/sections/${activitySectionId}/activities`, 'POST', session.token,
              {type: activityType, title: activityTitle, content: activityContent, url: activityType === 'url' ? activityUrl : null})
            setActivityTitle(''); setActivityContent(''); setActivityUrl('')
            setRevision(value => value + 1); setMessage('Activity created.')
          })}}>
            <h3>Add activity</h3>
            <label htmlFor="activity-section">Section</label>
            <select id="activity-section" value={activitySectionId} required onChange={event => setActivitySectionId(event.target.value)}>
              <option value="">Choose section</option>{manageableSections.map(section => <option key={section.id} value={section.id}>
                {section.courseTitle} · {section.sectionNumber === 0 ? 'General' : `${section.sectionNumber}. ${section.name}`}
              </option>)}
            </select>
            <label htmlFor="activity-type">Activity type</label>
            <select id="activity-type" value={activityType} onChange={event => setActivityType(event.target.value as Activity['type'])}>
              <option value="page">Text page</option><option value="url">External URL</option>
              <option value="assignment">Assignment</option><option value="quiz">Quiz</option><option value="forum">Forum</option>
              <option value="choice">Choice poll</option><option value="glossary">Glossary</option>
            </select>
            <label htmlFor="activity-title">Title</label>
            <input id="activity-title" value={activityTitle} maxLength={255} required
              onChange={event => setActivityTitle(event.target.value)} />
            {activityType !== 'url' ? <>
              <label htmlFor="activity-content">Description</label>
              <textarea id="activity-content" value={activityContent} maxLength={100000}
                onChange={event => setActivityContent(event.target.value)} />
            </> : <>
              <label htmlFor="activity-url">HTTP or HTTPS URL</label>
              <input id="activity-url" type="url" value={activityUrl} maxLength={2048} required
                onChange={event => setActivityUrl(event.target.value)} />
            </>}
            <button disabled={busy || !activitySectionId}>Create activity</button>
          </form>
        </section>
      </div>}
      {session.user.role === 'admin' && <div className="core-grid">
        <section className="panel"><h2>Import Moodle export</h2>
          <p>Import course content and Moodle files, grades, messages, groups, and completion history from the CLI export package.</p>
          <p>Export packages are limited to 75 MB.</p>
          <form className="stack-form" onSubmit={event => {event.preventDefault(); if (!importFile) return; void perform(async () => {
            if (importFile.size > 75 * 1024 * 1024) throw new Error('The Moodle export exceeds the 75 MB import limit.')
            let packageData: unknown
            try { packageData = JSON.parse(await importFile.text()) as unknown }
            catch { throw new Error('The selected file is not valid JSON.') }
            const response = await fetch('/api/lms/import', {
              method: 'POST', headers: {Authorization: `Bearer ${session.token}`, 'Content-Type': 'application/json'},
              body: JSON.stringify(packageData),
            })
            if (!response.ok) {
              const problem = await response.json().catch(() => ({})) as {message?: string; detail?: string}
              throw new Error(problem.message ?? problem.detail ?? `Import failed (${response.status}).`)
            }
            setImportResult(await response.json() as ImportResult)
            setImportFile(null)
            setRevision(value => value + 1)
            setMessage('Moodle export imported.')
          })}}>
            <label htmlFor="moodle-export">Moodle JSON export</label>
            <input id="moodle-export" type="file" accept=".json,application/json" required
              onChange={event => setImportFile(event.target.files?.[0] ?? null)} />
            <button disabled={busy || !importFile}>Import package</button>
          </form>
          {importResult && <div className="import-report" role="status">
            <p>Added {importResult.usersCreated} users, {importResult.coursesCreated} courses,
              {` ${importResult.sectionsCreated} sections, ${importResult.activitiesCreated} activities, and `}
              {importResult.enrolmentsCreated} enrolments.</p>
            <p>Imported/refreshed {importResult.filesImported} files, {importResult.gradesImported} historical grades,
              {` ${importResult.messagesImported} messages, ${importResult.groupsImported} groups, and `}
              {importResult.completionsImported} completion records.
              {` Also imported/refreshed ${importResult.notificationsImported} notifications, `}
              {importResult.quizAttemptsImported} quiz attempts, and {importResult.forumDiscussionsImported} forum discussions.
              {(importResult.filesSkipped > 0 || importResult.historyRecordsSkipped > 0) &&
                ` Skipped ${importResult.filesSkipped} files over size limits or unavailable in Moodle storage and ${importResult.historyRecordsSkipped} history records whose users could not be migrated.`}</p>
            {importResult.differences.length > 0 && <div>
              <p>Records missing from this export were preserved. Review these differences:</p>
              <ul>{importResult.differences.map(difference => <li key={difference.entity}>
                {difference.entity}: {difference.missingFromExport} previously imported record(s) not present in this export
              </li>)}</ul>
            </div>}
            {importResult.unsupportedModules.length > 0 && <p>Skipped Moodle modules: {importResult.unsupportedModules.join(', ')}</p>}
            {importResult.accountsNeedingPasswordReset.length > 0 && <>
              <p>Imported accounts cannot sign in until an administrator sets a temporary password:</p>
              {importResult.accountsNeedingPasswordReset.map(account => <form className="inline-form" key={account.id}
                onSubmit={event => {event.preventDefault(); void perform(async () => {
                  await request<void>(`/api/lms/users/${account.id}/password`, 'PUT', session.token,
                    {password: importPasswords[account.id]})
                  setImportPasswords(current => ({...current, [account.id]: ''}))
                  setImportResult(current => current ? {...current,
                    accountsNeedingPasswordReset: current.accountsNeedingPasswordReset.filter(item => item.id !== account.id)} : null)
                  setMessage(`Password set for ${account.email}.`)
                })}}>
                <strong>{account.email}</strong>
                <label htmlFor={`import-password-${account.id}`}>Temporary password (12+ characters)</label>
                <input id={`import-password-${account.id}`} type="password" minLength={12} required
                  value={importPasswords[account.id] ?? ''}
                  onChange={event => setImportPasswords(current => ({...current, [account.id]: event.target.value}))} />
                <button disabled={busy}>Set password</button>
              </form>)}
            </>}
          </div>}
        </section>
        <section className="panel"><h2>Create course</h2>
          <form className="stack-form" onSubmit={event => {event.preventDefault(); void perform(async () => {
            await request('/api/lms/courses', 'POST', session.token, {title, summary})
            setTitle(''); setSummary(''); setRevision(value => value + 1); setMessage('Course created.')
          })}}>
            <label htmlFor="course-title">Title</label><input id="course-title" value={title} required maxLength={255} onChange={event => setTitle(event.target.value)} />
            <label htmlFor="course-summary">Summary</label><textarea id="course-summary" value={summary} maxLength={2000} onChange={event => setSummary(event.target.value)} />
            <button disabled={busy}>Create course</button>
          </form>
        </section>
        <section className="panel"><h2>Add user</h2>
          <form className="stack-form" onSubmit={event => {event.preventDefault(); void perform(async () => {
            await request('/api/lms/users', 'POST', session.token,
              {email: newEmail, displayName: newName, password: newPassword, role: newRole})
            setNewEmail(''); setNewName(''); setNewPassword(''); setRevision(value => value + 1); setMessage('User created.')
          })}}>
            <label htmlFor="new-email">Email</label><input id="new-email" type="email" value={newEmail} required onChange={event => setNewEmail(event.target.value)} />
            <label htmlFor="new-name">Display name</label><input id="new-name" value={newName} required maxLength={200} onChange={event => setNewName(event.target.value)} />
            <label htmlFor="new-password">Temporary password (12+ characters)</label><input id="new-password" type="password" value={newPassword} required minLength={12} autoComplete="new-password" onChange={event => setNewPassword(event.target.value)} />
            <label htmlFor="new-role">Role</label><select id="new-role" value={newRole} onChange={event => setNewRole(event.target.value)}>
              <option value="student">Student</option><option value="teacher">Teacher</option><option value="admin">Administrator</option>
            </select><button disabled={busy}>Add user</button>
          </form>
        </section>
        <section className="panel"><h2>Enrol user</h2>
          <form className="stack-form" onSubmit={event => {event.preventDefault(); void perform(async () => {
            await request(`/api/lms/courses/${courseId}/enrolments`, 'POST', session.token,
              {userId: Number(userId), role: enrolRole})
            setRevision(value => value + 1); setMessage('Enrolment saved.')
          })}}>
            <label htmlFor="enrol-course">Course</label><select id="enrol-course" value={courseId} required onChange={event => setCourseId(event.target.value)}>
              <option value="">Choose course</option>{courses.map(course => <option key={course.id} value={course.id}>{course.title}</option>)}
            </select>
            <label htmlFor="enrol-user">User</label><select id="enrol-user" value={userId} required onChange={event => setUserId(event.target.value)}>
              <option value="">Choose user</option>{users.map(user => <option key={user.id} value={user.id}>{user.displayName} ({user.email})</option>)}
            </select>
            <label htmlFor="enrol-role">Course role</label><select id="enrol-role" value={enrolRole} onChange={event => setEnrolRole(event.target.value)}>
              <option value="student">Student</option><option value="teacher">Teacher</option>
            </select><button disabled={busy}>Save enrolment</button>
          </form>
        </section>
      </div>}
      {session.user.role === 'admin' && <AccountManagement users={users} token={session.token}
        actorId={session.user.id} onChanged={() => setRevision(value => value + 1)} />}
      {(session.user.role === 'admin' || session.user.role === 'student') &&
        <SelfEnrolment token={session.token} isAdmin={session.user.role === 'admin'} courses={courses}
          onEnrolled={() => setRevision(value => value + 1)} />}
      <MyProfile token={session.token} displayName={session.user.displayName}
        onNameChanged={displayName => setSession(current => current ?
          {...current, user: {...current.user, displayName}} : current)}
        onPasswordChanged={() => {
          setSession(null); setCourses([]); setContents({}); setUsers([])
          setMessage('Password changed. Sign in again.')
        }} />
    </>}
  </main>
}
