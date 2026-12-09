import {useCallback, useEffect, useEffectEvent, useMemo, useState} from 'react'
import type {Activity} from './CoreLms'

type ChoiceOption = {id: number; text: string; votes: number | null}
type ChoicePoll = {options: ChoiceOption[]; selectedOptionId: number | null; resultsVisible: boolean; totalVotes: number | null}
type GlossaryEntry = {
  id: number; userId: number; author: string; concept: string; definition: string; createdAt: string
}

async function request<T>(path: string, token: string, method = 'GET', body?: unknown): Promise<T> {
  const response = await fetch(path, {
    method,
    headers: {Authorization: `Bearer ${token}`, ...(body ? {'Content-Type': 'application/json'} : {})},
    body: body ? JSON.stringify(body) : undefined,
  })
  if (!response.ok) {
    const problem = await response.json().catch(() => ({})) as {message?: string; detail?: string}
    throw new Error(problem.message ?? problem.detail ?? `Request failed (${response.status}).`)
  }
  return response.status === 204 ? undefined as T : response.json() as Promise<T>
}

export default function ChoiceGlossaryTools({activities, token, userId, canManage}: {
  activities: Activity[]; token: string; userId: number; canManage: boolean
}) {
  const choices = useMemo(() => activities.filter(activity => activity.type === 'choice'), [activities])
  const glossaries = useMemo(() => activities.filter(activity => activity.type === 'glossary'), [activities])
  const [polls, setPolls] = useState<Record<number, ChoicePoll>>({})
  const [entries, setEntries] = useState<Record<number, GlossaryEntry[]>>({})
  const [optionText, setOptionText] = useState<Record<number, string>>({})
  const [selectedOptions, setSelectedOptions] = useState<Record<number, number>>({})
  const [concepts, setConcepts] = useState<Record<number, string>>({})
  const [definitions, setDefinitions] = useState<Record<number, string>>({})
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)

  const refresh = useCallback(async () => {
    const [pollResults, entryResults] = await Promise.all([
      Promise.all(choices.map(activity => request<ChoicePoll>(
        `/api/lms/activities/${activity.id}/choice`, token))),
      Promise.all(glossaries.map(activity => request<GlossaryEntry[]>(
        `/api/lms/activities/${activity.id}/glossary/entries`, token))),
    ])
    setPolls(Object.fromEntries(choices.map((activity, index) => [activity.id, pollResults[index]])))
    setEntries(Object.fromEntries(glossaries.map((activity, index) => [activity.id, entryResults[index]])))
    setOptionText(current => Object.fromEntries(choices.map((activity, index) => [
      activity.id, current[activity.id] ?? pollResults[index].options.map(option => option.text).join('\n'),
    ])))
  }, [choices, glossaries, token])

  const reportLoadError = useEffectEvent((error: unknown) => {
    setNotice(error instanceof Error ? error.message : 'Unable to load polls and glossary entries.')
  })

  useEffect(() => {
    let active = true
    void Promise.resolve().then(refresh).catch(error => {
      if (active) reportLoadError(error)
    })
    return () => {active = false}
  }, [refresh])

  async function perform(action: () => Promise<void>) {
    setBusy(true)
    setNotice('')
    try { await action() }
    catch (error) { setNotice(error instanceof Error ? error.message : 'Request failed.') }
    finally { setBusy(false) }
  }

  return <section className="interactive-tools">
    {notice && <p className="notice" role="status">{notice}</p>}
    {choices.map(activity => {
      const poll = polls[activity.id]
      if (!poll) return null
      return <details key={activity.id} className="interactive-activity">
        <summary>Choice poll: {activity.title}</summary>
        {canManage && <form className="inline-form" onSubmit={event => {
          event.preventDefault()
          void perform(async () => {
            const options = (optionText[activity.id] ?? '').split(/\r?\n/).map(option => option.trim()).filter(Boolean)
            await request<void>(`/api/lms/activities/${activity.id}/choice/options`, token, 'PUT', {options})
            await refresh()
            setNotice('Poll options saved.')
          })
        }}>
          <label htmlFor={`choice-options-${activity.id}`}>Options (one per line)</label>
          <textarea id={`choice-options-${activity.id}`} maxLength={5200}
            value={optionText[activity.id] ?? ''} onChange={event =>
              setOptionText(current => ({...current, [activity.id]: event.target.value}))} />
          <button disabled={busy || (poll.totalVotes ?? 0) > 0}>Save poll options</button>
          {(poll.totalVotes ?? 0) > 0 && <p>Options are locked after the first vote.</p>}
        </form>}
        {poll.options.length === 0 ? <p>The teacher has not configured poll options yet.</p> :
          <form className="inline-form" onSubmit={event => {
            event.preventDefault()
            void perform(async () => {
              await request<void>(`/api/lms/activities/${activity.id}/choice/response`, token, 'PUT',
                {optionId: selectedOptions[activity.id] ?? poll.selectedOptionId})
              await refresh()
              setNotice('Your response was recorded.')
            })
          }}>
            {poll.options.map(option => <label className="quiz-option" key={option.id}>
              <input type="radio" name={`choice-${activity.id}`}
                checked={(selectedOptions[activity.id] ?? poll.selectedOptionId) === option.id}
                onChange={() => setSelectedOptions(current => ({...current, [activity.id]: option.id}))} />
              {option.text}
              {poll.resultsVisible && ` — ${option.votes ?? 0} vote${option.votes === 1 ? '' : 's'}`}
            </label>)}
            {poll.resultsVisible && <p>{poll.totalVotes} total responses</p>}
            <button disabled={busy || selectedOptions[activity.id] === undefined && poll.selectedOptionId === null}>
              {poll.selectedOptionId === null ? 'Vote' : 'Update response'}
            </button>
          </form>}
      </details>
    })}
    {glossaries.map(activity => <details key={activity.id} className="interactive-activity">
      <summary>Glossary: {activity.title} ({(entries[activity.id] ?? []).length} entries)</summary>
      {(entries[activity.id] ?? []).map(entry => <article className="interactive-item" key={entry.id}>
        <h4>{entry.concept}</h4>
        <p>{entry.definition}</p>
        <p className="muted">Added by {entry.author} · {new Date(entry.createdAt).toLocaleString()}</p>
        {(entry.userId === userId || canManage) && <button type="button" disabled={busy}
          onClick={() => void perform(async () => {
            await request<void>(`/api/lms/activities/${activity.id}/glossary/entries/${entry.id}`, token, 'DELETE')
            await refresh()
          })}>Delete entry</button>}
      </article>)}
      <form className="inline-form" onSubmit={event => {
        event.preventDefault()
        void perform(async () => {
          await request(`/api/lms/activities/${activity.id}/glossary/entries`, token, 'POST', {
            concept: concepts[activity.id] ?? '', definition: definitions[activity.id] ?? '',
          })
          setConcepts(current => ({...current, [activity.id]: ''}))
          setDefinitions(current => ({...current, [activity.id]: ''}))
          await refresh()
          setNotice('Glossary entry added.')
        })
      }}>
        <h4>Add an entry</h4>
        <label htmlFor={`glossary-concept-${activity.id}`}>Term</label>
        <input id={`glossary-concept-${activity.id}`} maxLength={255} required
          value={concepts[activity.id] ?? ''} onChange={event =>
            setConcepts(current => ({...current, [activity.id]: event.target.value}))} />
        <label htmlFor={`glossary-definition-${activity.id}`}>Definition</label>
        <textarea id={`glossary-definition-${activity.id}`} maxLength={10000} required
          value={definitions[activity.id] ?? ''} onChange={event =>
            setDefinitions(current => ({...current, [activity.id]: event.target.value}))} />
        <button disabled={busy}>Add entry</button>
      </form>
    </details>)}
  </section>
}
