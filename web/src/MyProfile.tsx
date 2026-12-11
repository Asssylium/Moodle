import {ActionButton, FieldInput, Panel} from './ui'
import {useState, type FormEvent} from 'react'

export default function MyProfile({token, displayName, onNameChanged, onPasswordChanged}: {
  token: string; displayName: string; onNameChanged: (name: string) => void;
  onPasswordChanged: () => void
}) {
  const [name, setName] = useState(displayName)
  const [currentPassword, setCurrentPassword] = useState('')
  const [newPassword, setNewPassword] = useState('')
  const [message, setMessage] = useState('')
  const [busy, setBusy] = useState(false)

  async function save(path: string, method: string, body: unknown): Promise<boolean> {
    setBusy(true); setMessage('')
    try {
      const response = await fetch(path, {method,
        headers: {Authorization: `Bearer ${token}`, 'Content-Type': 'application/json'},
        body: JSON.stringify(body)})
      if (!response.ok) {
        const problem = await response.json().catch(() => ({})) as {message?: string}
        throw new Error(problem.message ?? `Update failed (${response.status}).`)
      }
      return true
    } catch (error) {
      setMessage(error instanceof Error ? error.message : 'Update failed.')
      return false
    } finally {setBusy(false)}
  }

  function changeName(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void save('/api/lms/me/profile', 'PATCH', {displayName: name}).then(success => {
      if (success) {onNameChanged(name.trim()); setMessage('Profile saved.')}
    })
  }

  function changePassword(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void save('/api/lms/me/password', 'POST', {currentPassword, newPassword}).then(success => {
      if (success) {
        setCurrentPassword(''); setNewPassword(''); onPasswordChanged()
      }
    })
  }

  return <Panel className="panel my-profile">
    <h2>My account</h2>
    {message && <p className="notice" role="status">{message}</p>}
    <form className="stack-form" onSubmit={changeName}>
      <label htmlFor="profile-name">Display name</label>
      <FieldInput id="profile-name" value={name} required maxLength={200} onChange={event => setName(event.target.value)} />
      <ActionButton disabled={busy}>Save profile</ActionButton>
    </form>
    <form className="stack-form" onSubmit={changePassword}>
      <h3>Change password</h3>
      <label htmlFor="profile-current-password">Current password</label>
      <FieldInput id="profile-current-password" type="password" autoComplete="current-password" value={currentPassword}
        required onChange={event => setCurrentPassword(event.target.value)} />
      <label htmlFor="profile-new-password">New password (12+ characters)</label>
      <FieldInput id="profile-new-password" type="password" autoComplete="new-password" value={newPassword}
        required minLength={12} onChange={event => setNewPassword(event.target.value)} />
      <ActionButton disabled={busy}>Change password and sign out</ActionButton>
    </form>
  </Panel>
}
