import {ActionButton, FieldInput, FieldSelect, Panel} from './ui'
import {useState, type FormEvent} from 'react'

type User = {id: number; email: string; displayName: string; role: string; isActive: boolean}

export default function AccountManagement({users, token, actorId, onChanged}: {
  users: User[]; token: string; actorId: number; onChanged: () => void
}) {
  const [selectedId, setSelectedId] = useState<number | null>(null)
  const [name, setName] = useState('')
  const [role, setRole] = useState('student')
  const [active, setActive] = useState(true)
  const [password, setPassword] = useState('')
  const [message, setMessage] = useState('')
  const [busy, setBusy] = useState(false)
  const selected = users.find(user => user.id === selectedId)

  async function update(path: string, method: string, body: unknown): Promise<boolean> {
    setBusy(true); setMessage('')
    try {
      const response = await fetch(path, {method,
        headers: {Authorization: `Bearer ${token}`, 'Content-Type': 'application/json'},
        body: JSON.stringify(body)})
      if (!response.ok) {
        const problem = await response.json().catch(() => ({})) as {message?: string}
        throw new Error(problem.message ?? `Account update failed (${response.status}).`)
      }
      onChanged(); setMessage('Account updated.'); return true
    } catch (error) {setMessage(error instanceof Error ? error.message : 'Account update failed.'); return false}
    finally {setBusy(false)}
  }

  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (selectedId !== null) void update(`/api/lms/users/${selectedId}`, 'PATCH',
      {displayName: name, role, isActive: active})
  }

  function reset(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (selectedId !== null) void update(`/api/lms/users/${selectedId}/reset-password`, 'POST',
      {newPassword: password}).then(success => {if (success) setPassword('')})
  }

  return <Panel className="panel account-management">
    <h2>Manage accounts</h2>
    <p><small>Role or status changes revoke that user’s existing sessions.</small></p>
    <label htmlFor="managed-user">User</label>
    <FieldSelect id="managed-user" value={selectedId ?? ''} onChange={event => {
      const user = users.find(item => item.id === Number(event.target.value))
      setSelectedId(user?.id ?? null); setName(user?.displayName ?? '')
      setRole(user?.role ?? 'student'); setActive(user?.isActive ?? true)
      setPassword(''); setMessage('')
    }}><option value="">Choose user</option>
      {users.map(user => <option key={user.id} value={user.id}>{user.displayName} ({user.email}){user.isActive ? '' : ' · disabled'}</option>)}
    </FieldSelect>
    {message && <p className="notice" role="status">{message}</p>}
    {selected && <><form className="stack-form" onSubmit={save}>
      <label htmlFor="managed-name">Display name</label>
      <FieldInput id="managed-name" value={name} required maxLength={200} onChange={event => setName(event.target.value)} />
      <label htmlFor="managed-role">Site role</label>
      <FieldSelect id="managed-role" value={role} disabled={selectedId === actorId}
        onChange={event => setRole(event.target.value)}>
        <option value="student">Student</option><option value="teacher">Teacher</option><option value="admin">Administrator</option>
      </FieldSelect>
      <label className="check-label"><FieldInput type="checkbox" checked={active} disabled={selectedId === actorId}
        onChange={event => setActive(event.target.checked)} /> Active account</label>
      <ActionButton disabled={busy}>Save account</ActionButton>
    </form>
      {selectedId !== actorId ? <form className="stack-form" onSubmit={reset}>
        <label htmlFor="reset-password">New password (12+ characters)</label>
        <FieldInput id="reset-password" type="password" value={password} minLength={12} required autoComplete="new-password"
          onChange={event => setPassword(event.target.value)} />
        <ActionButton disabled={busy}>Reset password and revoke sessions</ActionButton>
      </form> : <p><small>Change your own password under My account.</small></p>}</>}
  </Panel>
}
