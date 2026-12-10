import {useEffect, useState, type FormEvent} from 'react'
import './App.css'
import CoreLms from './CoreLms'
import DemoWorkspace from './DemoWorkspace'

type Provider = {id: number; name: string; provider: string; enabled: boolean}
type Detail = Provider & {
  configurationFields: string[]
  actions: {name: string; enabled: boolean}[]
}
type Field = {name: string; label: string; kind: string; required: boolean; value: string | null; isSet: boolean}
type EditModel = {id: number; name: string; provider: string; version: string; writeEnabled: boolean; fields: Field[]}
type ProviderType = {provider: string; label: string; writeEnabled: boolean; fields: Field[]}

async function load<T>(path: string, key: string, signal: AbortSignal): Promise<T> {
  const response = await fetch(path, {headers: {Authorization: `Bearer ${key}`}, signal})
  if (!response.ok) {
    if (response.status === 401) throw new Error('Administrator key rejected.')
    if (response.status === 503) throw new Error('The .NET API is not configured yet.')
    throw new Error(`Unable to load Moodle data (${response.status}).`)
  }
  return response.json() as Promise<T>
}

function LiveApplication({onPreview}: {onPreview: () => void}) {
  const [section, setSection] = useState<'lms' | 'ai'>('lms')
  const [key, setKey] = useState('')
  const [activeKey, setActiveKey] = useState('')
  const [providers, setProviders] = useState<Provider[]>([])
  const [types, setTypes] = useState<ProviderType[]>([])
  const [listReload, setListReload] = useState(0)
  const [selectedId, setSelectedId] = useState<number | null>(null)
  const [detail, setDetail] = useState<Detail | null>(null)
  const [edit, setEdit] = useState<EditModel | null>(null)
  const [editName, setEditName] = useState('')
  const [values, setValues] = useState<Record<string, string>>({})
  const [saving, setSaving] = useState(false)
  const [saveMessage, setSaveMessage] = useState('')
  const [reload, setReload] = useState(0)
  const [newType, setNewType] = useState('')
  const [newName, setNewName] = useState('')
  const [newValues, setNewValues] = useState<Record<string, string>>({})
  const [creating, setCreating] = useState(false)
  const [createMessage, setCreateMessage] = useState('')
  const [error, setError] = useState('')
  const [loading, setLoading] = useState(false)

  useEffect(() => {
    if (!activeKey) return
    const controller = new AbortController()
    Promise.all([
      load<Provider[]>('/api/ai/providers', activeKey, controller.signal),
      load<ProviderType[]>('/api/ai/provider-types', activeKey, controller.signal),
    ])
      .then(([result, providerTypes]) => {
        setProviders(result)
        setTypes(providerTypes)
      })
      .catch((cause: unknown) => {
        if (!controller.signal.aborted) setError(cause instanceof Error ? cause.message : 'Unable to load providers.')
      })
      .finally(() => {if (!controller.signal.aborted) setLoading(false)})
    return () => controller.abort()
  }, [activeKey, listReload])

  useEffect(() => {
    if (!activeKey || selectedId === null) return
    const controller = new AbortController()
    Promise.all([
      load<Detail>(`/api/ai/providers/${selectedId}`, activeKey, controller.signal),
      load<EditModel>(`/api/ai/providers/${selectedId}/edit`, activeKey, controller.signal),
    ])
      .then(([provider, form]) => {
        setDetail(provider)
        setEdit(form)
        setEditName(form.name)
        setValues(Object.fromEntries(form.fields.map(field => [field.name, field.value ?? ''])))
      })
      .catch((cause: unknown) => {
        if (!controller.signal.aborted) setError(cause instanceof Error ? cause.message : 'Unable to load provider.')
      })
    return () => controller.abort()
  }, [activeKey, selectedId, reload])

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!activeKey || !edit || !edit.writeEnabled || saving) return
    setSaving(true)
    setSaveMessage('')
    try {
      const response = await fetch(`/api/ai/providers/${edit.id}`, {
        method: 'PATCH',
        headers: {Authorization: `Bearer ${activeKey}`, 'Content-Type': 'application/json'},
        body: JSON.stringify({name: editName, version: edit.version, values}),
      })
      if (!response.ok) {
        const problem = await response.json().catch(() => ({})) as {message?: string; detail?: string}
        throw new Error(problem.message ?? problem.detail ?? `Unable to save provider (${response.status}).`)
      }
      setProviders(current => current.map(provider => provider.id === edit.id ? {...provider, name: editName.trim()} : provider))
      setSaveMessage('Provider changes saved.')
      setReload(current => current + 1)
    } catch (cause) {
      setSaveMessage(cause instanceof Error ? cause.message : 'Unable to save provider.')
    } finally {
      setSaving(false)
    }
  }

  async function create(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const type = types.find(item => item.provider === newType)
    if (!activeKey || !type?.writeEnabled || creating) return
    setCreating(true)
    setCreateMessage('')
    try {
      const response = await fetch('/api/ai/providers', {
        method: 'POST',
        headers: {Authorization: `Bearer ${activeKey}`, 'Content-Type': 'application/json'},
        body: JSON.stringify({name: newName, provider: newType, values: newValues}),
      })
      if (!response.ok) {
        const problem = await response.json().catch(() => ({})) as {message?: string; detail?: string}
        throw new Error(problem.message ?? problem.detail ?? `Unable to create provider (${response.status}).`)
      }
      const result = await response.json() as {id: number}
      setCreateMessage('Provider created. It is disabled until configured for use.')
      setNewName('')
      setListReload(current => current + 1)
      setSelectedId(result.id)
    } catch (cause) {
      setCreateMessage(cause instanceof Error ? cause.message : 'Unable to create provider.')
    } finally {
      setCreating(false)
    }
  }

  const selectedType = types.find(type => type.provider === newType)

  if (section === 'lms') return <CoreLms onShowAi={() => setSection('ai')} onPreview={onPreview} />

  return <main className="shell">
    <header>
      <p className="eyebrow">Moodle migration · AI administration</p>
      <h1>Provider configuration</h1>
      <p>Inspect AI providers and edit supported fields through the .NET API.</p>
      <button type="button" className="link-button" onClick={() => setSection('lms')}>Learning management</button>
    </header>

    <form className="access" onSubmit={event => {
      event.preventDefault()
      setProviders([])
      setTypes([])
      setSelectedId(null)
      setDetail(null)
      setEdit(null)
      setError('')
      setLoading(true)
      setActiveKey(key.trim())
    }}>
      <label htmlFor="admin-key">Migration administrator key</label>
      <div className="access-row">
        <input id="admin-key" type="password" autoComplete="off" value={key}
          onChange={event => setKey(event.target.value)} required />
        <button type="submit">Load providers</button>
      </div>
      <small>The key remains in browser memory only.</small>
    </form>

    {error && <p className="alert" role="alert">{error}</p>}
    {loading && <p role="status">Loading providers…</p>}
    {activeKey && !loading && !error && <><section className="grid" aria-label="AI providers">
      <div className="panel">
        <h2>Existing providers <span className="count">{providers.length}</span></h2>
        {providers.length === 0 ? <p>No AI providers were found in this database.</p> :
          <ul className="providers">{providers.map(provider => <li key={provider.id}>
            <button type="button" className={selectedId === provider.id ? 'provider selected' : 'provider'}
              onClick={() => {
                setDetail(null)
                setEdit(null)
                setSaveMessage('')
                setError('')
                setSelectedId(provider.id)
              }} aria-pressed={selectedId === provider.id}>
              <span><strong>{provider.name}</strong><small>{provider.provider}</small></span>
              <span className={provider.enabled ? 'badge enabled' : 'badge'}>{provider.enabled ? 'Enabled' : 'Disabled'}</span>
            </button>
          </li>)}</ul>}
      </div>
      <div className="panel" aria-live="polite">
        {detail ? <>
          <p className="eyebrow">Provider #{detail.id}</p>
          <h2>{detail.name}</h2>
          <p>{detail.provider}</p>
          <h3>Configured fields</h3>
          {detail.configurationFields.length ? <ul className="chips">{detail.configurationFields.map(field =>
            <li key={field}>{field}</li>)}</ul> : <p>None</p>}
          <small>Only field names are shown. Secrets and values are never returned by this API.</small>
          <h3>Actions</h3>
          {detail.actions.length ? <ul className="actions">{detail.actions.map(action =>
            <li key={action.name}><span>{action.name.split('\\').pop()}</span>
              <span className={action.enabled ? 'badge enabled' : 'badge'}>{action.enabled ? 'Enabled' : 'Disabled'}</span>
            </li>)}</ul> : <p>No action settings stored.</p>}
          {edit && <form className="edit-form" onSubmit={save}>
            <h3>Edit provider</h3>
            {!edit.writeEnabled && <p className="notice">Writes are disabled. Enable them only when using a test database.</p>}
            <label htmlFor="provider-name">Provider name</label>
            <input id="provider-name" value={editName} maxLength={255} required disabled={!edit.writeEnabled || saving}
              onChange={event => setEditName(event.target.value)} />
            {edit.fields.map(field => <div className="form-field" key={field.name}>
              {field.kind === 'checkbox' ? <label className="check-label">
                <input type="checkbox" checked={values[field.name] === '1'} disabled={!edit.writeEnabled || saving}
                  onChange={event => setValues(current => ({...current, [field.name]: event.target.checked ? '1' : '0'}))} />
                {field.label}
              </label> : <>
                <label htmlFor={`field-${field.name}`}>{field.label}{field.required ? ' *' : ''}</label>
                <input id={`field-${field.name}`}
                  type={field.kind === 'secret' ? 'password' : field.kind === 'number' ? 'number' : field.kind === 'url' ? 'url' : 'text'}
                  min={field.kind === 'number' ? 0 : undefined}
                  value={values[field.name] ?? ''}
                  required={field.required && !(field.kind === 'secret' && field.isSet)}
                  placeholder={field.kind === 'secret' && field.isSet ? 'Leave blank to keep existing value' : undefined}
                  disabled={!edit.writeEnabled || saving}
                  onChange={event => setValues(current => ({...current, [field.name]: event.target.value}))} />
              </>}
            </div>)}
            {saveMessage && <p role="status">{saveMessage}</p>}
            <button type="submit" disabled={!edit.writeEnabled || saving}>{saving ? 'Saving…' : 'Save changes'}</button>
          </form>}
        </> : <p className="empty">Select a provider to inspect its configuration.</p>}
      </div>
    </section>
      <section className="panel create-panel" aria-label="Create AI provider">
        <h2>Create provider</h2>
        <p>Only built-in provider types are supported. Existing Moodle databases also require the matching plugin to be installed and enabled.</p>
        <form className="edit-form" onSubmit={create}>
          <label htmlFor="new-type">Provider type</label>
          <select id="new-type" value={newType} required onChange={event => {
            const type = types.find(item => item.provider === event.target.value)
            setNewType(event.target.value)
            setNewValues(Object.fromEntries((type?.fields ?? []).map(field => [field.name, field.value ?? ''])))
            setCreateMessage('')
          }}>
            <option value="">Choose provider</option>
            {types.map(type => <option key={type.provider} value={type.provider}>{type.label}</option>)}
          </select>
          {selectedType && <>
            {!selectedType.writeEnabled && <p className="notice">Writes are disabled. Enable them only when using a test database.</p>}
            <label htmlFor="new-name">Provider name</label>
            <input id="new-name" value={newName} maxLength={255} required
              disabled={!selectedType.writeEnabled || creating} onChange={event => setNewName(event.target.value)} />
            {selectedType.fields.map(field => <div className="form-field" key={field.name}>
              {field.kind === 'checkbox' ? <label className="check-label">
                <input type="checkbox" checked={newValues[field.name] === '1'} disabled={!selectedType.writeEnabled || creating}
                  onChange={event => setNewValues(current => ({...current, [field.name]: event.target.checked ? '1' : '0'}))} />
                {field.label}
              </label> : <>
                <label htmlFor={`new-${field.name}`}>{field.label}{field.required ? ' *' : ''}</label>
                <input id={`new-${field.name}`}
                  type={field.kind === 'secret' ? 'password' : field.kind === 'number' ? 'number' : field.kind === 'url' ? 'url' : 'text'}
                  min={field.kind === 'number' ? 0 : undefined}
                  value={newValues[field.name] ?? ''} required={field.required}
                  disabled={!selectedType.writeEnabled || creating}
                  onChange={event => setNewValues(current => ({...current, [field.name]: event.target.value}))} />
              </>}
            </div>)}
            {createMessage && <p role="status">{createMessage}</p>}
            <button type="submit" disabled={!selectedType.writeEnabled || creating}>
              {creating ? 'Creating…' : 'Create provider'}
            </button>
          </>}
        </form>
      </section>
    </>}
  </main>
}

export default function App() {
  const [live, setLive] = useState(false)
  return live ? <LiveApplication onPreview={() => setLive(false)} /> : <DemoWorkspace onSignIn={() => setLive(true)} />
}
