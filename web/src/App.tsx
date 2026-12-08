import {useEffect, useState} from 'react'
import './App.css'

type Provider = {id: number; name: string; provider: string; enabled: boolean}
type Detail = Provider & {
  configurationFields: string[]
  actions: {name: string; enabled: boolean}[]
}

async function load<T>(path: string, key: string, signal: AbortSignal): Promise<T> {
  const response = await fetch(path, {headers: {Authorization: `Bearer ${key}`}, signal})
  if (!response.ok) {
    if (response.status === 401) throw new Error('Administrator key rejected.')
    if (response.status === 503) throw new Error('The .NET API is not configured yet.')
    throw new Error(`Unable to load Moodle data (${response.status}).`)
  }
  return response.json() as Promise<T>
}

function App() {
  const [key, setKey] = useState('')
  const [activeKey, setActiveKey] = useState('')
  const [providers, setProviders] = useState<Provider[]>([])
  const [selectedId, setSelectedId] = useState<number | null>(null)
  const [detail, setDetail] = useState<Detail | null>(null)
  const [error, setError] = useState('')
  const [loading, setLoading] = useState(false)

  useEffect(() => {
    if (!activeKey) return
    const controller = new AbortController()
    load<Provider[]>('/api/ai/providers', activeKey, controller.signal)
      .then(setProviders)
      .catch((cause: unknown) => {
        if (!controller.signal.aborted) setError(cause instanceof Error ? cause.message : 'Unable to load providers.')
      })
      .finally(() => {if (!controller.signal.aborted) setLoading(false)})
    return () => controller.abort()
  }, [activeKey])

  useEffect(() => {
    if (!activeKey || selectedId === null) return
    const controller = new AbortController()
    load<Detail>(`/api/ai/providers/${selectedId}`, activeKey, controller.signal)
      .then(setDetail)
      .catch((cause: unknown) => {
        if (!controller.signal.aborted) setError(cause instanceof Error ? cause.message : 'Unable to load provider.')
      })
    return () => controller.abort()
  }, [activeKey, selectedId])

  return <main className="shell">
    <header>
      <p className="eyebrow">Moodle migration · AI administration</p>
      <h1>Provider configuration</h1>
      <p>Inspect existing Moodle AI providers through the new .NET API.</p>
    </header>

    <form className="access" onSubmit={event => {
      event.preventDefault()
      setProviders([])
      setSelectedId(null)
      setDetail(null)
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
    {activeKey && !loading && !error && <section className="grid" aria-label="AI providers">
      <div className="panel">
        <h2>Existing providers <span className="count">{providers.length}</span></h2>
        {providers.length === 0 ? <p>No AI providers were found in this database.</p> :
          <ul className="providers">{providers.map(provider => <li key={provider.id}>
            <button type="button" className={selectedId === provider.id ? 'provider selected' : 'provider'}
              onClick={() => {
                setDetail(null)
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
        </> : <p className="empty">Select a provider to inspect its configuration.</p>}
      </div>
    </section>}
  </main>
}

export default App
