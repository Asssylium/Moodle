import {useEffect, useState, type FormEvent} from 'react'
import CourseContent from './CourseContent'
import AccountManagement from './AccountManagement'
import MyProfile from './MyProfile'
import SelfEnrolment from './SelfEnrolment'

type User = {id: number; email: string; displayName: string; role: string; isActive: boolean}
type Course = {id: number; title: string; summary: string; enrolmentRole: string | null}
type Session = {token: string; user: User}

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

export default function CoreLms({onShowAi}: {onShowAi: () => void}) {
  const [session, setSession] = useState<Session | null>(null)
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [name, setName] = useState('')
  const [bootstrapKey, setBootstrapKey] = useState('')
  const [showBootstrap, setShowBootstrap] = useState(false)
  const [courses, setCourses] = useState<Course[]>([])
  const [selectedCourseId, setSelectedCourseId] = useState<number | null>(null)
  const [users, setUsers] = useState<User[]>([])
  const [revision, setRevision] = useState(0)
  const [title, setTitle] = useState('')
  const [summary, setSummary] = useState('')
  const [newEmail, setNewEmail] = useState('')
  const [newName, setNewName] = useState('')
  const [newPassword, setNewPassword] = useState('')
  const [newRole, setNewRole] = useState('student')
  const [courseId, setCourseId] = useState('')
  const [userId, setUserId] = useState('')
  const [enrolRole, setEnrolRole] = useState('student')
  const [message, setMessage] = useState('')
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    if (!session) return
    let active = true
    Promise.all([
      request<Course[]>('/api/lms/courses', 'GET', session.token),
      session.user.role === 'admin' ? request<User[]>('/api/lms/users', 'GET', session.token) : Promise.resolve([]),
    ]).then(([nextCourses, nextUsers]) => {
      if (active) { setCourses(nextCourses); setUsers(nextUsers) }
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
      <p className="eyebrow">React + .NET + SQL Server</p>
      <h1>Learning management</h1>
      <p>Users, courses, and enrolments in the new application.</p>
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
    </section> : <>
      <div className="session-bar"><span>{session.user.displayName} · {session.user.role}</span>
        <button type="button" onClick={() => void perform(async () => {
          await request<void>('/api/lms/logout', 'POST', session.token)
          setSession(null); setCourses([]); setUsers([]); setSelectedCourseId(null); setMessage('Signed out.')
        })}>Sign out</button></div>
      {selectedCourseId !== null ?
        <CourseContent key={selectedCourseId} courseId={selectedCourseId} token={session.token}
          onBack={() => setSelectedCourseId(null)} /> : <section className="panel">
        <h2>{session.user.role === 'admin' ? 'All courses' : 'My courses'} <span className="count">{courses.length}</span></h2>
        {courses.length ? <ul className="course-list">{courses.map(course => <li key={course.id}>
          <strong>{course.title}</strong>{course.enrolmentRole && <span className="badge enabled">{course.enrolmentRole}</span>}
          {course.summary && <p>{course.summary}</p>}
          <button className="link-button" type="button" onClick={() => setSelectedCourseId(course.id)}>Open content</button>
        </li>)}</ul> : <p>No courses yet.</p>}
      </section>}
      {session.user.role === 'admin' && <div className="core-grid">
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
            setMessage('Enrolment saved.')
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
          setSession(null); setCourses([]); setUsers([]); setSelectedCourseId(null)
          setMessage('Password changed. Sign in again.')
        }} />
    </>}
  </main>
}
