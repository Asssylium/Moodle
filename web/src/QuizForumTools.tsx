import {useCallback, useEffect, useEffectEvent, useMemo, useState, type FormEvent} from 'react'
import type {Activity} from './CoreLms'

type QuestionType = 'single_choice' | 'multiple_choice' | 'true_false' | 'short_answer'
type QuizQuestion = {
  id: number; type: QuestionType; prompt: string; options: string[]
  correctOptionIndexes: number[] | null; correctAnswer: string | null; points: number
}
type QuizSettings = {maxAttempts: number}
type QuizAttempt = {
  id: number; attemptNumber: number; userId: number; userName: string
  grade: number | null; startedAt: string; submittedAt: string | null
}
type QuizAttemptStart = {attempt: QuizAttempt; questions: QuizQuestion[]}
type QuizSubmitResult = {attemptId: number; attemptNumber: number; grade: number; submittedAt: string}
type ForumPost = {
  id: number; parentPostId: number | null; userId: number; author: string; body: string; createdAt: string
}
type Discussion = {
  id: number; userId: number; author: string; title: string; createdAt: string; posts: ForumPost[]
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

export default function QuizForumTools({activities, token, canManage}: {
  activities: Activity[]; token: string; canManage: boolean
}) {
  const quizzes = useMemo(() => activities.filter(activity => activity.type === 'quiz'), [activities])
  const forums = useMemo(() => activities.filter(activity => activity.type === 'forum'), [activities])
  const [questions, setQuestions] = useState<Record<number, QuizQuestion[]>>({})
  const [settings, setSettings] = useState<Record<number, QuizSettings>>({})
  const [attempts, setAttempts] = useState<Record<number, QuizAttempt[]>>({})
  const [activeAttempts, setActiveAttempts] = useState<Record<number, QuizAttemptStart>>({})
  const [selectedOptions, setSelectedOptions] = useState<Record<number, number[]>>({})
  const [shortAnswers, setShortAnswers] = useState<Record<number, string>>({})
  const [discussions, setDiscussions] = useState<Record<number, Discussion[]>>({})
  const [questionTypes, setQuestionTypes] = useState<Record<number, QuestionType>>({})
  const [prompts, setPrompts] = useState<Record<number, string>>({})
  const [optionsText, setOptionsText] = useState<Record<number, string>>({})
  const [correctIndexesText, setCorrectIndexesText] = useState<Record<number, string>>({})
  const [correctAnswers, setCorrectAnswers] = useState<Record<number, string>>({})
  const [points, setPoints] = useState<Record<number, string>>({})
  const [maxAttempts, setMaxAttempts] = useState<Record<number, string>>({})
  const [discussionTitles, setDiscussionTitles] = useState<Record<number, string>>({})
  const [discussionBodies, setDiscussionBodies] = useState<Record<number, string>>({})
  const [replies, setReplies] = useState<Record<number, string>>({})
  const [replyTargets, setReplyTargets] = useState<Record<number, {discussionId: number; postId: number | null}>>({})
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)

  const refresh = useCallback(async () => {
    const [questionResults, settingsResults, attemptResults, forumResults] = await Promise.all([
      Promise.all(quizzes.map(activity =>
        request<QuizQuestion[]>(`/api/lms/activities/${activity.id}/quiz/questions`, token))),
      Promise.all(quizzes.map(activity =>
        request<QuizSettings>(`/api/lms/activities/${activity.id}/quiz/settings`, token))),
      Promise.all(quizzes.map(activity =>
        request<QuizAttempt[]>(`/api/lms/activities/${activity.id}/quiz/attempts`, token))),
      Promise.all(forums.map(activity =>
        request<Discussion[]>(`/api/lms/activities/${activity.id}/forum/discussions`, token))),
    ])
    setQuestions(Object.fromEntries(quizzes.map((activity, index) => [activity.id, questionResults[index]])))
    setSettings(Object.fromEntries(quizzes.map((activity, index) => [activity.id, settingsResults[index]])))
    setAttempts(Object.fromEntries(quizzes.map((activity, index) => [activity.id, attemptResults[index]])))
    setDiscussions(Object.fromEntries(forums.map((activity, index) => [activity.id, forumResults[index]])))
    setMaxAttempts(current => Object.fromEntries(quizzes.map((activity, index) =>
      [activity.id, current[activity.id] ?? String(settingsResults[index].maxAttempts)])))
  }, [forums, quizzes, token])

  const reportLoadError = useEffectEvent((error: unknown) => {
    setNotice(error instanceof Error ? error.message : 'Unable to load quiz and forum content.')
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

  function parseIndexes(value: string): number[] {
    return value.split(',').map(part => part.trim()).filter(Boolean).map(Number)
  }

  function createQuestion(event: FormEvent<HTMLFormElement>, activityId: number) {
    event.preventDefault()
    void perform(async () => {
      const type = questionTypes[activityId] ?? 'single_choice'
      const options = type === 'single_choice' || type === 'multiple_choice'
        ? (optionsText[activityId] ?? '').split(/\r?\n/).map(option => option.trim()).filter(Boolean)
        : []
      await request(`/api/lms/activities/${activityId}/quiz/questions`, token, 'POST', {
        type,
        prompt: prompts[activityId] ?? '',
        options,
        correctOptionIndexes: type === 'short_answer' ? [] : parseIndexes(correctIndexesText[activityId] ?? ''),
        correctAnswer: type === 'short_answer' ? correctAnswers[activityId] ?? '' : null,
        points: Number(points[activityId] ?? 1),
      })
      setPrompts(current => ({...current, [activityId]: ''}))
      setOptionsText(current => ({...current, [activityId]: ''}))
      setCorrectAnswers(current => ({...current, [activityId]: ''}))
      await refresh()
      setNotice('Quiz question added.')
    })
  }

  function startAttempt(activityId: number) {
    void perform(async () => {
      const result = await request<QuizAttemptStart>(
        `/api/lms/activities/${activityId}/quiz/attempts`, token, 'POST')
      setActiveAttempts(current => ({...current, [activityId]: result}))
      const questionIds = new Set(result.questions.map(question => String(question.id)))
      setSelectedOptions(current => Object.fromEntries(
        Object.entries(current).filter(([questionId]) => !questionIds.has(questionId))))
      setShortAnswers(current => Object.fromEntries(
        Object.entries(current).filter(([questionId]) => !questionIds.has(questionId))))
      setNotice('Quiz attempt ready.')
    })
  }

  function submitAttempt(event: FormEvent<HTMLFormElement>, activityId: number, attempt: QuizAttemptStart) {
    event.preventDefault()
    void perform(async () => {
      const result = await request<QuizSubmitResult>(
        `/api/lms/activities/${activityId}/quiz/attempts/${attempt.attempt.id}/submit`, token, 'POST', {
          answers: attempt.questions.map(question => ({
            questionId: question.id,
            selectedOptions: selectedOptions[question.id] ?? [],
            text: shortAnswers[question.id] ?? null,
          })),
        })
      setActiveAttempts(current => {
        const next = {...current}
        delete next[activityId]
        return next
      })
      await refresh()
      setNotice(`Attempt ${result.attemptNumber} submitted. Score: ${result.grade}%.`)
    })
  }

  function toggleOption(questionId: number, optionIndex: number, multiple: boolean) {
    setSelectedOptions(current => {
      const selected = current[questionId] ?? []
      const next = selected.includes(optionIndex)
        ? selected.filter(index => index !== optionIndex)
        : multiple ? [...selected, optionIndex] : [optionIndex]
      return {...current, [questionId]: next}
    })
  }

  return <section className="interactive-tools">
    {notice && <p className="notice" role="status">{notice}</p>}
    {quizzes.map(activity => {
      const quizQuestions = questions[activity.id] ?? []
      const quizAttempts = attempts[activity.id] ?? []
      const activeAttempt = activeAttempts[activity.id]
      const currentSettings = settings[activity.id]
      const latestAttempt = quizAttempts[quizAttempts.length - 1]
      const canStart = !latestAttempt || latestAttempt.submittedAt === null ||
        latestAttempt.attemptNumber < (currentSettings?.maxAttempts ?? 3)
      return <details key={activity.id} className="interactive-activity">
        <summary>Quiz: {activity.title} ({quizQuestions.length} questions)</summary>
        {canManage && <div className="inline-form">
          <h4>Quiz settings</h4>
          <label htmlFor={`quiz-attempt-limit-${activity.id}`}>Maximum attempts (1-10)</label>
          <input id={`quiz-attempt-limit-${activity.id}`} type="number" min={1} max={10}
            value={maxAttempts[activity.id] ?? '3'} onChange={event =>
              setMaxAttempts(current => ({...current, [activity.id]: event.target.value}))} />
          <button type="button" disabled={busy} onClick={() => void perform(async () => {
            await request<void>(`/api/lms/activities/${activity.id}/quiz/settings`, token, 'PUT',
              {maxAttempts: Number(maxAttempts[activity.id])})
            await refresh()
            setNotice('Quiz settings saved.')
          })}>Save settings</button>
        </div>}
        {canManage && <form className="inline-form" onSubmit={event => createQuestion(event, activity.id)}>
          <h4>Add question</h4>
          <label htmlFor={`quiz-question-type-${activity.id}`}>Question type</label>
          <select id={`quiz-question-type-${activity.id}`} value={questionTypes[activity.id] ?? 'single_choice'}
            onChange={event => setQuestionTypes(current =>
              ({...current, [activity.id]: event.target.value as QuestionType}))}>
            <option value="single_choice">Single choice</option><option value="multiple_choice">Multiple choice</option>
            <option value="true_false">True or false</option><option value="short_answer">Short answer</option>
          </select>
          <label htmlFor={`quiz-prompt-${activity.id}`}>Question</label>
          <textarea id={`quiz-prompt-${activity.id}`} maxLength={2000} required
            value={prompts[activity.id] ?? ''} onChange={event =>
              setPrompts(current => ({...current, [activity.id]: event.target.value}))} />
          {(questionTypes[activity.id] ?? 'single_choice') === 'single_choice' ||
            (questionTypes[activity.id] ?? 'single_choice') === 'multiple_choice' ? <>
            <label htmlFor={`quiz-options-${activity.id}`}>Options (one per line)</label>
            <textarea id={`quiz-options-${activity.id}`} maxLength={2000} required
              value={optionsText[activity.id] ?? ''} onChange={event =>
                setOptionsText(current => ({...current, [activity.id]: event.target.value}))} />
            <label htmlFor={`quiz-correct-${activity.id}`}>Correct option indexes (0-based; comma-separated)</label>
            <input id={`quiz-correct-${activity.id}`} value={correctIndexesText[activity.id] ?? '0'} required
              onChange={event => setCorrectIndexesText(current =>
                ({...current, [activity.id]: event.target.value}))} />
          </> : (questionTypes[activity.id] ?? 'single_choice') === 'true_false' ? <>
            <p>Options are True (0) and False (1).</p>
            <label htmlFor={`quiz-correct-${activity.id}`}>Correct option index</label>
            <select id={`quiz-correct-${activity.id}`} value={correctIndexesText[activity.id] ?? '0'}
              onChange={event => setCorrectIndexesText(current =>
                ({...current, [activity.id]: event.target.value}))}>
              <option value="0">True</option><option value="1">False</option>
            </select>
          </> : <>
            <label htmlFor={`quiz-answer-${activity.id}`}>Correct answer</label>
            <input id={`quiz-answer-${activity.id}`} maxLength={1000} required
              value={correctAnswers[activity.id] ?? ''} onChange={event =>
                setCorrectAnswers(current => ({...current, [activity.id]: event.target.value}))} />
          </>}
          <label htmlFor={`quiz-points-${activity.id}`}>Points</label>
          <input id={`quiz-points-${activity.id}`} type="number" min={0.01} max={100} step="0.01"
            value={points[activity.id] ?? '1'} onChange={event =>
              setPoints(current => ({...current, [activity.id]: event.target.value}))} />
          <button disabled={busy}>Add question</button>
        </form>}
        {quizQuestions.map((question, index) => <article className="interactive-item" key={question.id}>
          <strong>{index + 1}. {question.prompt}</strong> <span>({question.points} points)</span>
          {canManage && <p className="muted">
            {question.type === 'short_answer' ? `Answer: ${question.correctAnswer}` :
              `Correct option(s): ${(question.correctOptionIndexes ?? []).map(option => option + 1).join(', ')}`}
          </p>}
          {canManage && quizAttempts.length === 0 && <button type="button" disabled={busy}
            onClick={() => void perform(async () => {
              await request<void>(`/api/lms/activities/${activity.id}/quiz/questions/${question.id}`, token, 'DELETE')
              await refresh()
            })}>Delete question</button>}
        </article>)}
        {!canManage && <div className="inline-form">
          <h4>Your attempts</h4>
          {quizAttempts.map(attempt => <p key={attempt.id}>
            Attempt {attempt.attemptNumber}: {attempt.submittedAt ? `${attempt.grade}%` : 'In progress'}
          </p>)}
          {activeAttempt ? <form onSubmit={event => submitAttempt(event, activity.id, activeAttempt)}>
            <h4>Attempt {activeAttempt.attempt.attemptNumber}</h4>
            {activeAttempt.questions.map((question, index) => <fieldset className="quiz-question" key={question.id}>
              <legend>{index + 1}. {question.prompt} ({question.points} points)</legend>
              {question.type === 'short_answer' ? <input aria-label={`Answer ${index + 1}`} maxLength={1000}
                value={shortAnswers[question.id] ?? ''} onChange={event =>
                  setShortAnswers(current => ({...current, [question.id]: event.target.value}))} /> :
                question.options.map((option, optionIndex) => <label className="quiz-option" key={optionIndex}>
                  <input type={question.type === 'multiple_choice' ? 'checkbox' : 'radio'}
                    name={`quiz-question-${question.id}`}
                    checked={(selectedOptions[question.id] ?? []).includes(optionIndex)}
                    onChange={() => toggleOption(question.id, optionIndex, question.type === 'multiple_choice')} />
                  {option}
                </label>)}
            </fieldset>)}
            <button disabled={busy}>Submit attempt</button>
          </form> : canStart && quizQuestions.length > 0 ?
            <button type="button" disabled={busy} onClick={() => startAttempt(activity.id)}>
              {latestAttempt ? 'Resume or start next attempt' : 'Start quiz'}
            </button> : <p>No attempts remain.</p>}
        </div>}
        {canManage && quizAttempts.length > 0 && <div className="inline-form">
          <h4>Attempt results</h4>
          {quizAttempts.map(attempt => <p key={attempt.id}>
            {attempt.userName} · attempt {attempt.attemptNumber}: {attempt.submittedAt ? `${attempt.grade}%` : 'In progress'}
          </p>)}
        </div>}
      </details>
    })}
    {forums.map(activity => <details key={activity.id} className="interactive-activity">
      <summary>Forum: {activity.title} ({(discussions[activity.id] ?? []).length} discussions)</summary>
      {(discussions[activity.id] ?? []).map(discussion => <article className="interactive-item" key={discussion.id}>
        <h4>{discussion.title}</h4>
        <p className="muted">Started by {discussion.author} · {new Date(discussion.createdAt).toLocaleString()}</p>
        {discussion.posts.map(post => <div className="forum-post" key={post.id}>
          <strong>{post.author}</strong> <span className="muted">{new Date(post.createdAt).toLocaleString()}</span>
          <p>{post.body}</p>
          <button type="button" onClick={() => setReplyTargets(current =>
            ({...current, [activity.id]: {discussionId: discussion.id, postId: post.id}}))}>Reply</button>
        </div>)}
        {replyTargets[activity.id]?.discussionId === discussion.id && <form className="inline-form"
          onSubmit={event => {event.preventDefault(); void perform(async () => {
            const target = replyTargets[activity.id]
            await request(`/api/lms/activities/${activity.id}/forum/discussions/${discussion.id}/posts`,
              token, 'POST', {body: replies[activity.id] ?? '', parentPostId: target.postId})
            setReplies(current => ({...current, [activity.id]: ''}))
            setReplyTargets(current => {
              const next = {...current}
              delete next[activity.id]
              return next
            })
            await refresh()
          })}}>
          <label htmlFor={`forum-reply-${activity.id}-${discussion.id}`}>Reply</label>
          <textarea id={`forum-reply-${activity.id}-${discussion.id}`} maxLength={10000} required
            value={replies[activity.id] ?? ''} onChange={event =>
              setReplies(current => ({...current, [activity.id]: event.target.value}))} />
          <button disabled={busy}>Post reply</button>
        </form>}
      </article>)}
      <form className="inline-form" onSubmit={event => {event.preventDefault(); void perform(async () => {
        await request(`/api/lms/activities/${activity.id}/forum/discussions`, token, 'POST', {
          title: discussionTitles[activity.id] ?? '', body: discussionBodies[activity.id] ?? '',
        })
        setDiscussionTitles(current => ({...current, [activity.id]: ''}))
        setDiscussionBodies(current => ({...current, [activity.id]: ''}))
        await refresh()
        setNotice('Discussion posted.')
      })}}>
        <h4>Start a discussion</h4>
        <label htmlFor={`forum-title-${activity.id}`}>Title</label>
        <input id={`forum-title-${activity.id}`} maxLength={255} required
          value={discussionTitles[activity.id] ?? ''} onChange={event =>
            setDiscussionTitles(current => ({...current, [activity.id]: event.target.value}))} />
        <label htmlFor={`forum-body-${activity.id}`}>Post</label>
        <textarea id={`forum-body-${activity.id}`} maxLength={10000} required
          value={discussionBodies[activity.id] ?? ''} onChange={event =>
            setDiscussionBodies(current => ({...current, [activity.id]: event.target.value}))} />
        <button disabled={busy}>Post discussion</button>
      </form>
    </details>)}
  </section>
}
