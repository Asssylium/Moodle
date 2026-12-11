import {ActionButton, FieldInput, FieldTextarea, FieldSelect, Disclosure} from './ui'
import {useCallback, useEffect, useEffectEvent, useMemo, useState} from 'react'
import type {Activity} from './CoreLms'

type ChoiceOption = {id: number; text: string; votes: number | null}
type ChoicePoll = {
  options: ChoiceOption[]; selectedOptionId: number | null; selectedOptionIds: number[]
  resultsVisible: boolean; totalVotes: number | null; allowMultiple: boolean; maximumSelections: number
  opensAt: string | null; closesAt: string | null
}
type GlossaryEntry = {
  id: number; userId: number; author: string; concept: string; definition: string; createdAt: string
  isApproved: boolean; aliases: string[]; averageRating: number | null; ratingCount: number; myRating: number | null
}
type GlossarySettings = {requireApproval: boolean}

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
  const [glossarySettings, setGlossarySettings] = useState<Record<number, GlossarySettings>>({})
  const [optionText, setOptionText] = useState<Record<number, string>>({})
  const [selectedOptions, setSelectedOptions] = useState<Record<number, number[]>>({})
  const [pollSettingsDraft, setPollSettingsDraft] = useState<Record<number, {
    opensAt: string | null; closesAt: string | null; allowMultiple: boolean; maximumSelections: number
  }>>({})
  const [concepts, setConcepts] = useState<Record<number, string>>({})
  const [definitions, setDefinitions] = useState<Record<number, string>>({})
  const [aliases, setAliases] = useState<Record<number, string>>({})
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const [clock, setClock] = useState(0)

  const refresh = useCallback(async () => {
    const [pollResults, entryResults, settingsResults] = await Promise.all([
      Promise.all(choices.map(activity => request<ChoicePoll>(
        `/api/lms/activities/${activity.id}/choice`, token))),
      Promise.all(glossaries.map(activity => request<GlossaryEntry[]>(
        `/api/lms/activities/${activity.id}/glossary/entries`, token))),
      canManage ? Promise.all(glossaries.map(activity => request<GlossarySettings>(
        `/api/lms/activities/${activity.id}/glossary/settings`, token))) : Promise.resolve([] as GlossarySettings[]),
    ])
    setClock(Date.now())
    setPolls(Object.fromEntries(choices.map((activity, index) => [activity.id, pollResults[index]])))
    setEntries(Object.fromEntries(glossaries.map((activity, index) => [activity.id, entryResults[index]])))
    if (canManage)
      setGlossarySettings(Object.fromEntries(glossaries.map((activity, index) => [activity.id, settingsResults[index]])))
    setOptionText(current => Object.fromEntries(choices.map((activity, index) => [
      activity.id, current[activity.id] ?? pollResults[index].options.map(option => option.text).join('\n'),
    ])))
    setSelectedOptions(current => Object.fromEntries(choices.map((activity, index) => [
      activity.id, current[activity.id] ?? pollResults[index].selectedOptionIds ?? [],
    ])))
    setPollSettingsDraft(current => Object.fromEntries(choices.map((activity, index) => [
      activity.id, current[activity.id] ?? {
        opensAt: pollResults[index].opensAt, closesAt: pollResults[index].closesAt,
        allowMultiple: pollResults[index].allowMultiple, maximumSelections: pollResults[index].maximumSelections,
      },
    ])))
  }, [canManage, choices, glossaries, token])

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

  useEffect(() => {
    const timer = window.setInterval(() => setClock(Date.now()), 1000)
    return () => window.clearInterval(timer)
  }, [])

  async function perform(action: () => Promise<void>) {
    setBusy(true)
    setNotice('')
    try { await action() }
    catch (error) { setNotice(error instanceof Error ? error.message : 'Request failed.') }
    finally { setBusy(false) }
  }

  function localDateTime(value: string | null): string {
    if (!value) return ''
    const date = new Date(value)
    return new Date(date.getTime() - date.getTimezoneOffset() * 60000).toISOString().slice(0, 16)
  }

  function utcDateTime(value: string): string | null {
    return value ? new Date(value).toISOString() : null
  }

  return <section className="interactive-tools">
    {notice && <p className="notice" role="status">{notice}</p>}
    {choices.map(activity => {
      const poll = polls[activity.id]
      if (!poll) return null
      const settings = pollSettingsDraft[activity.id] ?? {
        opensAt: poll.opensAt, closesAt: poll.closesAt,
        allowMultiple: poll.allowMultiple, maximumSelections: poll.maximumSelections,
      }
      const now = clock
      const isNotOpen = settings.opensAt !== null && now < Date.parse(settings.opensAt)
      const isClosed = settings.closesAt !== null && now >= Date.parse(settings.closesAt)
      return <Disclosure key={activity.id} className="interactive-activity" label={<>Choice poll: {activity.title}</>}>
        {poll.opensAt && <p>Opens: {new Date(poll.opensAt).toLocaleString()}</p>}
        {poll.closesAt && <p>Closes: {new Date(poll.closesAt).toLocaleString()}</p>}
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
          <FieldTextarea id={`choice-options-${activity.id}`} maxLength={5200}
            value={optionText[activity.id] ?? ''} onChange={event =>
              setOptionText(current => ({...current, [activity.id]: event.target.value}))} />
          <ActionButton disabled={busy || (poll.totalVotes ?? 0) > 0}>Save poll options</ActionButton>
          {(poll.totalVotes ?? 0) > 0 && <p>Options are locked after the first vote.</p>}
        </form>}
        {canManage && <form className="inline-form" onSubmit={event => {
          event.preventDefault()
          void perform(async () => {
            await request<void>(`/api/lms/activities/${activity.id}/choice/settings`, token, 'PUT', settings)
            await refresh()
            setPollSettingsDraft(current => ({...current, [activity.id]: settings}))
            setNotice('Poll schedule and response settings saved.')
          })
        }}>
          <label htmlFor={`choice-open-${activity.id}`}>Opens (your local time)</label>
          <FieldInput id={`choice-open-${activity.id}`} type="datetime-local"
            value={localDateTime(settings.opensAt)} onChange={event => setPollSettingsDraft(current => ({
              ...current, [activity.id]: {...settings, opensAt: utcDateTime(event.target.value)},
            }))} />
          <label htmlFor={`choice-close-${activity.id}`}>Closes (your local time)</label>
          <FieldInput id={`choice-close-${activity.id}`} type="datetime-local"
            value={localDateTime(settings.closesAt)} onChange={event => setPollSettingsDraft(current => ({
              ...current, [activity.id]: {...settings, closesAt: utcDateTime(event.target.value)},
            }))} />
          <label className="quiz-option"><FieldInput type="checkbox" checked={settings.allowMultiple}
            onChange={event => setPollSettingsDraft(current => ({
              ...current, [activity.id]: {...settings, allowMultiple: event.target.checked,
                maximumSelections: event.target.checked ? Math.max(2, settings.maximumSelections) : 1},
            }))} /> Allow multiple selections</label>
          {settings.allowMultiple && <>
            <label htmlFor={`choice-max-${activity.id}`}>Maximum selections</label>
            <FieldInput id={`choice-max-${activity.id}`} type="number" min={1} max={20}
              value={settings.maximumSelections} onChange={event => setPollSettingsDraft(current => ({
                ...current, [activity.id]: {...settings, maximumSelections: Number(event.target.value)},
              }))} />
          </>}
          <ActionButton disabled={busy}>Save poll settings</ActionButton>
        </form>}
        {poll.options.length === 0 ? <p>The teacher has not configured poll options yet.</p> :
          <form className="inline-form" onSubmit={event => {
            event.preventDefault()
            void perform(async () => {
              await request<void>(`/api/lms/activities/${activity.id}/choice/response`, token, 'PUT',
                {optionIds: selectedOptions[activity.id] ?? poll.selectedOptionIds ?? []})
              await refresh()
              setNotice('Your response was recorded.')
            })
          }}>
            {poll.options.map(option => <label className="quiz-option" key={option.id}>
              <FieldInput type={poll.allowMultiple ? 'checkbox' : 'radio'} name={`choice-${activity.id}`}
                checked={(selectedOptions[activity.id] ?? poll.selectedOptionIds ?? []).includes(option.id)}
                onChange={event => setSelectedOptions(current => {
                  const selected = current[activity.id] ?? poll.selectedOptionIds ?? []
                  const next = event.target.checked
                    ? poll.allowMultiple
                      ? selected.length < poll.maximumSelections ? [...selected, option.id] : selected
                      : [option.id]
                    : selected.filter(id => id !== option.id)
                  return {...current, [activity.id]: next}
                })} />
              {option.text}
              {poll.resultsVisible && ` — ${option.votes ?? 0} vote${option.votes === 1 ? '' : 's'}`}
            </label>)}
            {poll.resultsVisible && <p>{poll.totalVotes} total responses</p>}
            {isNotOpen && <p>This poll is not open yet.</p>}
            {isClosed && <p>This poll is closed.</p>}
            <ActionButton disabled={busy || isNotOpen || isClosed ||
              (selectedOptions[activity.id] ?? poll.selectedOptionIds ?? []).length === 0}>
              {(selectedOptions[activity.id] ?? poll.selectedOptionIds ?? []).length > 0 ? 'Update response' : 'Vote'}
            </ActionButton>
          </form>}
      </Disclosure>
    })}
    {glossaries.map(activity => <Disclosure key={activity.id} className="interactive-activity" label={<>Glossary: {activity.title} ({(entries[activity.id] ?? []).length} entries)</>}>
      {canManage && <form className="inline-form" onSubmit={event => {
        event.preventDefault()
        void perform(async () => {
          await request<void>(`/api/lms/activities/${activity.id}/glossary/settings`, token, 'PUT',
            glossarySettings[activity.id] ?? {requireApproval: false})
          await refresh()
          setNotice('Glossary approval settings saved.')
        })
      }}>
        <label className="quiz-option">
          <FieldInput type="checkbox" checked={glossarySettings[activity.id]?.requireApproval ?? false}
            onChange={event => setGlossarySettings(current => ({
              ...current, [activity.id]: {requireApproval: event.target.checked},
            }))} />
          Require approval for new entries
        </label>
        <ActionButton disabled={busy}>Save glossary settings</ActionButton>
      </form>}
      {(entries[activity.id] ?? []).map(entry => <article className="interactive-item" key={entry.id}>
        <h4>{entry.concept}{!entry.isApproved && ' (pending approval)'}</h4>
        {entry.aliases.length > 0 && <p className="muted">Also known as: {entry.aliases.join(', ')}</p>}
        <p>{entry.definition}</p>
        <p className="muted">Added by {entry.author} · {new Date(entry.createdAt).toLocaleString()}</p>
        {entry.averageRating !== null &&
          <p className="muted">Rated {entry.averageRating.toFixed(1)} / 5 ({entry.ratingCount} ratings)</p>}
        {canManage && <ActionButton type="button" disabled={busy}
          onClick={() => void perform(async () => {
            await request<void>(`/api/lms/activities/${activity.id}/glossary/entries/${entry.id}/approval`,
              token, 'PATCH', {isApproved: !entry.isApproved})
            await refresh()
          })}>{entry.isApproved ? 'Unpublish entry' : 'Approve entry'}</ActionButton>}
        {entry.isApproved && entry.userId !== userId && <form className="inline-form" onSubmit={event => {
          event.preventDefault()
          const rating = Number(new FormData(event.currentTarget).get('rating'))
          void perform(async () => {
            await request<void>(`/api/lms/activities/${activity.id}/glossary/entries/${entry.id}/rating`,
              token, 'PUT', {rating})
            await refresh()
          })
        }}>
          <label htmlFor={`glossary-rating-${activity.id}-${entry.id}`}>Your rating</label>
          <FieldSelect id={`glossary-rating-${activity.id}-${entry.id}`} name="rating"
            defaultValue={entry.myRating ?? 5}>
            {[5, 4, 3, 2, 1].map(rating => <option key={rating} value={rating}>{rating} / 5</option>)}
          </FieldSelect>
          <ActionButton disabled={busy}>Rate entry</ActionButton>
        </form>}
        {(entry.userId === userId || canManage) && <ActionButton type="button" disabled={busy}
          onClick={() => void perform(async () => {
            await request<void>(`/api/lms/activities/${activity.id}/glossary/entries/${entry.id}`, token, 'DELETE')
            await refresh()
          })}>Delete entry</ActionButton>}
      </article>)}
      <form className="inline-form" onSubmit={event => {
        event.preventDefault()
        void perform(async () => {
          await request(`/api/lms/activities/${activity.id}/glossary/entries`, token, 'POST', {
            concept: concepts[activity.id] ?? '', definition: definitions[activity.id] ?? '',
            aliases: (aliases[activity.id] ?? '').split(/\r?\n/).map(alias => alias.trim()).filter(Boolean),
          })
          setConcepts(current => ({...current, [activity.id]: ''}))
          setDefinitions(current => ({...current, [activity.id]: ''}))
          setAliases(current => ({...current, [activity.id]: ''}))
          await refresh()
          setNotice('Glossary entry submitted.')
        })
      }}>
        <h4>Add an entry</h4>
        <label htmlFor={`glossary-concept-${activity.id}`}>Term</label>
        <FieldInput id={`glossary-concept-${activity.id}`} maxLength={255} required
          value={concepts[activity.id] ?? ''} onChange={event =>
            setConcepts(current => ({...current, [activity.id]: event.target.value}))} />
        <label htmlFor={`glossary-definition-${activity.id}`}>Definition</label>
        <FieldTextarea id={`glossary-definition-${activity.id}`} maxLength={10000} required
          value={definitions[activity.id] ?? ''} onChange={event =>
            setDefinitions(current => ({...current, [activity.id]: event.target.value}))} />
        <label htmlFor={`glossary-aliases-${activity.id}`}>Aliases (one per line)</label>
        <FieldTextarea id={`glossary-aliases-${activity.id}`} maxLength={5200}
          value={aliases[activity.id] ?? ''} onChange={event =>
            setAliases(current => ({...current, [activity.id]: event.target.value}))} />
        <ActionButton disabled={busy}>Add entry</ActionButton>
      </form>
    </Disclosure>)}
  </section>
}
