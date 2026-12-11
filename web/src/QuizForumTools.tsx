import {ActionButton, FieldInput, FieldTextarea, FieldSelect, Disclosure} from './ui'
import {useCallback, useEffect, useEffectEvent, useMemo, useState, type FormEvent} from 'react'
import type {Activity} from './CoreLms'

type QuestionType = 'single_choice' | 'multiple_choice' | 'true_false' | 'short_answer' | 'essay'
type QuizQuestion = {
  id: number; type: QuestionType; prompt: string; options: string[]
  correctOptionIndexes: number[] | null; correctAnswer: string | null; points: number
}
type QuizSettings = {
  maxAttempts: number; timeLimitSeconds: number | null; openAt: string | null; closeAt: string | null
  shuffleQuestions: boolean; shuffleAnswers: boolean; penaltyFraction: number
}
const defaultQuizSettings: QuizSettings = {
  maxAttempts: 3, timeLimitSeconds: null, openAt: null, closeAt: null,
  shuffleQuestions: false, shuffleAnswers: false, penaltyFraction: 0,
}
type QuizAttempt = {
  id: number; attemptNumber: number; userId: number; userName: string
  grade: number | null; startedAt: string; submittedAt: string | null; isTimedOut: boolean
}
type QuizAttemptStart = {attempt: QuizAttempt; questions: QuizQuestion[]; deadlineAt: string | null}
type QuizSubmitResult = {attemptId: number; attemptNumber: number; grade: number | null; submittedAt: string; isTimedOut: boolean}
type QuizReview = {
  attemptId: number; attemptNumber: number; studentName: string; submittedAt: string | null
  isTimedOut: boolean; grade: number | null
  questions: {questionId: number; prompt: string; type: QuestionType; answer: string | null
    maxPoints: number; awardedPoints: number | null; feedback: string | null}[]
}
type ForumPost = {
  id: number; parentPostId: number | null; userId: number; author: string; body: string; createdAt: string
  isHidden: boolean; moderationReason: string | null
  attachments: {id: number; fileName: string; contentType: string; fileSize: number}[]
}
type Discussion = {
  id: number; userId: number; author: string; title: string; createdAt: string; posts: ForumPost[]; isLocked: boolean
}
type ImportedQuizAttempt = {
  attemptId: number; attemptNumber: number; userId: number; userName: string; state: string
  grade: number | null; startedAt: string; finishedAt: string | null
  responses: {questionId: number; prompt: string; answer: string; maxPoints: number; awardedPoints: number | null}[]
}
type ImportedForumDiscussion = {
  discussionId: number; userId: number; author: string; title: string; createdAt: string
  posts: {id: number; parentPostId: number | null; userId: number; author: string; body: string; createdAt: string}[]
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
  const [quizHistory, setQuizHistory] = useState<Record<number, ImportedQuizAttempt[]>>({})
  const [forumHistory, setForumHistory] = useState<Record<number, ImportedForumDiscussion[]>>({})
  const [questionTypes, setQuestionTypes] = useState<Record<number, QuestionType>>({})
  const [prompts, setPrompts] = useState<Record<number, string>>({})
  const [optionsText, setOptionsText] = useState<Record<number, string>>({})
  const [correctIndexesText, setCorrectIndexesText] = useState<Record<number, string>>({})
  const [correctAnswers, setCorrectAnswers] = useState<Record<number, string>>({})
  const [points, setPoints] = useState<Record<number, string>>({})
  const [settingsDraft, setSettingsDraft] = useState<Record<number, QuizSettings>>({})
  const [reviews, setReviews] = useState<Record<number, QuizReview>>({})
  const [reviewPoints, setReviewPoints] = useState<Record<number, Record<number, string>>>({})
  const [reviewFeedback, setReviewFeedback] = useState<Record<number, Record<number, string>>>({})
  const [clock, setClock] = useState(0)
  const [discussionTitles, setDiscussionTitles] = useState<Record<number, string>>({})
  const [discussionBodies, setDiscussionBodies] = useState<Record<number, string>>({})
  const [replies, setReplies] = useState<Record<number, string>>({})
  const [discussionFiles, setDiscussionFiles] = useState<Record<number, File[]>>({})
  const [replyFiles, setReplyFiles] = useState<Record<number, File[]>>({})
  const [moderationReasons, setModerationReasons] = useState<Record<number, string>>({})
  const [replyTargets, setReplyTargets] = useState<Record<number, {discussionId: number; postId: number | null}>>({})
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)

  const refresh = useCallback(async () => {
    const [questionResults, settingsResults, attemptResults, forumResults, quizHistoryResults, forumHistoryResults] = await Promise.all([
      Promise.all(quizzes.map(activity =>
        request<QuizQuestion[]>(`/api/lms/activities/${activity.id}/quiz/questions`, token))),
      Promise.all(quizzes.map(activity =>
        request<QuizSettings>(`/api/lms/activities/${activity.id}/quiz/settings`, token))),
      Promise.all(quizzes.map(activity =>
        request<QuizAttempt[]>(`/api/lms/activities/${activity.id}/quiz/attempts`, token))),
      Promise.all(forums.map(activity =>
        request<Discussion[]>(`/api/lms/activities/${activity.id}/forum/discussions`, token))),
      Promise.all(quizzes.map(activity =>
        request<ImportedQuizAttempt[]>(`/api/lms/activities/${activity.id}/quiz/history`, token))),
      Promise.all(forums.map(activity =>
        request<ImportedForumDiscussion[]>(`/api/lms/activities/${activity.id}/forum/history`, token))),
    ])
    setClock(Date.now())
    setQuestions(Object.fromEntries(quizzes.map((activity, index) => [activity.id, questionResults[index]])))
    setSettings(Object.fromEntries(quizzes.map((activity, index) => [activity.id, settingsResults[index]])))
    setAttempts(Object.fromEntries(quizzes.map((activity, index) => [activity.id, attemptResults[index]])))
    setDiscussions(Object.fromEntries(forums.map((activity, index) => [activity.id, forumResults[index]])))
    setQuizHistory(Object.fromEntries(quizzes.map((activity, index) => [activity.id, quizHistoryResults[index]])))
    setForumHistory(Object.fromEntries(forums.map((activity, index) => [activity.id, forumHistoryResults[index]])))
    setSettingsDraft(current => Object.fromEntries(quizzes.map((activity, index) =>
      [activity.id, current[activity.id] ?? settingsResults[index]])))
  }, [forums, quizzes, token])

  useEffect(() => {
    const timer = window.setInterval(() => setClock(Date.now()), 1000)
    return () => window.clearInterval(timer)
  }, [])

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

  async function submitForum(path: string, form: FormData) {
    const response = await fetch(path, {method: 'POST', headers: {Authorization: `Bearer ${token}`}, body: form})
    if (!response.ok) {
      const problem = await response.json().catch(() => ({})) as {message?: string; detail?: string}
      throw new Error(problem.message ?? problem.detail ?? `Request failed (${response.status}).`)
    }
    return response.json()
  }

  async function downloadAttachment(activityId: number, postId: number, attachment: ForumPost['attachments'][number]) {
    const response = await fetch(
      `/api/lms/activities/${activityId}/forum/posts/${postId}/attachments/${attachment.id}`,
      {headers: {Authorization: `Bearer ${token}`}})
    if (!response.ok) throw new Error(`Unable to download attachment (${response.status}).`)
    const url = URL.createObjectURL(await response.blob())
    const link = document.createElement('a')
    link.href = url
    link.download = attachment.fileName
    link.click()
    window.setTimeout(() => URL.revokeObjectURL(url), 1000)
  }

  function parseIndexes(value: string): number[] {
    return value.split(',').map(part => part.trim()).filter(Boolean).map(Number)
  }

  function localDateTime(value: string | null): string {
    if (!value) return ''
    const date = new Date(value)
    return new Date(date.getTime() - date.getTimezoneOffset() * 60000).toISOString().slice(0, 16)
  }

  function utcDateTime(value: string): string | null {
    return value ? new Date(value).toISOString() : null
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
      setNotice(result.isTimedOut ? 'Time expired; the attempt was submitted automatically.' :
        result.grade === null ? `Attempt ${result.attemptNumber} submitted and is waiting for essay grading.` :
          `Attempt ${result.attemptNumber} submitted. Score: ${result.grade}%.`)
    })
  }

  function loadReview(activityId: number, attemptId: number) {
    void perform(async () => {
      const review = await request<QuizReview>(
        `/api/lms/activities/${activityId}/quiz/attempts/${attemptId}/review`, token)
      setReviews(current => ({...current, [attemptId]: review}))
      setReviewPoints(current => ({...current, [attemptId]: Object.fromEntries(review.questions
        .filter(question => question.type === 'essay')
        .map(question => [question.questionId, question.awardedPoints === null ? '' : String(question.awardedPoints)]))}))
      setReviewFeedback(current => ({...current, [attemptId]: Object.fromEntries(review.questions
        .filter(question => question.type === 'essay')
        .map(question => [question.questionId, question.feedback ?? '']))}))
    })
  }

  function saveReview(event: FormEvent<HTMLFormElement>, activityId: number, review: QuizReview) {
    event.preventDefault()
    void perform(async () => {
      const grades = review.questions.filter(question => question.type === 'essay').map(question => ({
        questionId: question.questionId,
        awardedPoints: Number(reviewPoints[review.attemptId]?.[question.questionId] ?? 0),
        feedback: reviewFeedback[review.attemptId]?.[question.questionId] ?? '',
      }))
      await request<void>(`/api/lms/activities/${activityId}/quiz/attempts/${review.attemptId}/grade`,
        token, 'PUT', {grades})
      await refresh()
      loadReview(activityId, review.attemptId)
      setNotice('Essay grades saved.')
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
      const draftSettings = settingsDraft[activity.id] ?? currentSettings ?? defaultQuizSettings
      const latestAttempt = quizAttempts[quizAttempts.length - 1]
      const canStart = !latestAttempt || latestAttempt.submittedAt === null ||
        latestAttempt.attemptNumber < (currentSettings?.maxAttempts ?? 3)
      return <Disclosure key={activity.id} className="interactive-activity" label={<>Quiz: {activity.title} ({quizQuestions.length} questions)</>}>
        {canManage && <div className="inline-form">
          <h4>Quiz settings</h4>
          <label htmlFor={`quiz-attempt-limit-${activity.id}`}>Maximum attempts (1-10)</label>
          <FieldInput id={`quiz-attempt-limit-${activity.id}`} type="number" min={1} max={10}
            value={draftSettings?.maxAttempts ?? 3} onChange={event =>
              setSettingsDraft(current => ({...current, [activity.id]: {
                ...draftSettings, maxAttempts: Number(event.target.value),
              }}))} />
          <label htmlFor={`quiz-time-limit-${activity.id}`}>Time limit (seconds; blank for none)</label>
          <FieldInput id={`quiz-time-limit-${activity.id}`} type="number" min={1} max={86400}
            value={draftSettings?.timeLimitSeconds ?? ''} onChange={event =>
              setSettingsDraft(current => ({...current, [activity.id]: {
                ...draftSettings, timeLimitSeconds: event.target.value ? Number(event.target.value) : null,
              }}))} />
          <label htmlFor={`quiz-open-${activity.id}`}>Opens (your local time)</label>
          <FieldInput id={`quiz-open-${activity.id}`} type="datetime-local"
            value={localDateTime(draftSettings?.openAt ?? null)} onChange={event =>
              setSettingsDraft(current => ({...current, [activity.id]: {
                ...draftSettings, openAt: utcDateTime(event.target.value),
              }}))} />
          <label htmlFor={`quiz-close-${activity.id}`}>Closes (your local time)</label>
          <FieldInput id={`quiz-close-${activity.id}`} type="datetime-local"
            value={localDateTime(draftSettings?.closeAt ?? null)} onChange={event =>
              setSettingsDraft(current => ({...current, [activity.id]: {
                ...draftSettings, closeAt: utcDateTime(event.target.value),
              }}))} />
          <label htmlFor={`quiz-penalty-${activity.id}`}>Penalty per previous attempt (0-1)</label>
          <FieldInput id={`quiz-penalty-${activity.id}`} type="number" min={0} max={1} step="0.01"
            value={draftSettings?.penaltyFraction ?? 0} onChange={event =>
              setSettingsDraft(current => ({...current, [activity.id]: {
                ...draftSettings, penaltyFraction: Number(event.target.value),
              }}))} />
          <label className="quiz-option"><FieldInput type="checkbox" checked={draftSettings?.shuffleQuestions ?? false}
            onChange={event => setSettingsDraft(current => ({...current, [activity.id]: {
              ...draftSettings, shuffleQuestions: event.target.checked,
            }}))} /> Shuffle question order</label>
          <label className="quiz-option"><FieldInput type="checkbox" checked={draftSettings?.shuffleAnswers ?? false}
            onChange={event => setSettingsDraft(current => ({...current, [activity.id]: {
              ...draftSettings, shuffleAnswers: event.target.checked,
            }}))} /> Shuffle answer order</label>
          <ActionButton type="button" disabled={busy} onClick={() => void perform(async () => {
            await request<void>(`/api/lms/activities/${activity.id}/quiz/settings`, token, 'PUT',
              draftSettings)
            await refresh()
            setNotice('Quiz settings saved.')
          })}>Save settings</ActionButton>
        </div>}
        {canManage && <form className="inline-form" onSubmit={event => createQuestion(event, activity.id)}>
          <h4>Add question</h4>
          <label htmlFor={`quiz-question-type-${activity.id}`}>Question type</label>
          <FieldSelect id={`quiz-question-type-${activity.id}`} value={questionTypes[activity.id] ?? 'single_choice'}
            onChange={event => setQuestionTypes(current =>
              ({...current, [activity.id]: event.target.value as QuestionType}))}>
            <option value="single_choice">Single choice</option><option value="multiple_choice">Multiple choice</option>
            <option value="true_false">True or false</option><option value="short_answer">Short answer</option>
            <option value="essay">Essay (teacher graded)</option>
          </FieldSelect>
          <label htmlFor={`quiz-prompt-${activity.id}`}>Question</label>
          <FieldTextarea id={`quiz-prompt-${activity.id}`} maxLength={2000} required
            value={prompts[activity.id] ?? ''} onChange={event =>
              setPrompts(current => ({...current, [activity.id]: event.target.value}))} />
          {(questionTypes[activity.id] ?? 'single_choice') === 'single_choice' ||
            (questionTypes[activity.id] ?? 'single_choice') === 'multiple_choice' ? <>
            <label htmlFor={`quiz-options-${activity.id}`}>Options (one per line)</label>
            <FieldTextarea id={`quiz-options-${activity.id}`} maxLength={2000} required
              value={optionsText[activity.id] ?? ''} onChange={event =>
                setOptionsText(current => ({...current, [activity.id]: event.target.value}))} />
            <label htmlFor={`quiz-correct-${activity.id}`}>Correct option indexes (0-based; comma-separated)</label>
            <FieldInput id={`quiz-correct-${activity.id}`} value={correctIndexesText[activity.id] ?? '0'} required
              onChange={event => setCorrectIndexesText(current =>
                ({...current, [activity.id]: event.target.value}))} />
          </> : (questionTypes[activity.id] ?? 'single_choice') === 'true_false' ? <>
            <p>Options are True (0) and False (1).</p>
            <label htmlFor={`quiz-correct-${activity.id}`}>Correct option index</label>
            <FieldSelect id={`quiz-correct-${activity.id}`} value={correctIndexesText[activity.id] ?? '0'}
              onChange={event => setCorrectIndexesText(current =>
                ({...current, [activity.id]: event.target.value}))}>
              <option value="0">True</option><option value="1">False</option>
            </FieldSelect>
          </> : (questionTypes[activity.id] ?? 'single_choice') === 'short_answer' ? <>
            <label htmlFor={`quiz-answer-${activity.id}`}>Correct answer</label>
            <FieldInput id={`quiz-answer-${activity.id}`} maxLength={1000} required
              value={correctAnswers[activity.id] ?? ''} onChange={event =>
                setCorrectAnswers(current => ({...current, [activity.id]: event.target.value}))} />
          </> : <p>Essay responses are graded manually after submission.</p>}
          <label htmlFor={`quiz-points-${activity.id}`}>Points</label>
          <FieldInput id={`quiz-points-${activity.id}`} type="number" min={0.01} max={100} step="0.01"
            value={points[activity.id] ?? '1'} onChange={event =>
              setPoints(current => ({...current, [activity.id]: event.target.value}))} />
          <ActionButton disabled={busy}>Add question</ActionButton>
        </form>}
        {quizQuestions.map((question, index) => <article className="interactive-item" key={question.id}>
          <strong>{index + 1}. {question.prompt}</strong> <span>({question.points} points)</span>
          {canManage && <p className="muted">
            {question.type === 'short_answer' ? `Answer: ${question.correctAnswer}` :
              `Correct option(s): ${(question.correctOptionIndexes ?? []).map(option => option + 1).join(', ')}`}
          </p>}
          {canManage && quizAttempts.length === 0 && <ActionButton type="button" disabled={busy}
            onClick={() => void perform(async () => {
              await request<void>(`/api/lms/activities/${activity.id}/quiz/questions/${question.id}`, token, 'DELETE')
              await refresh()
            })}>Delete question</ActionButton>}
        </article>)}
        {!canManage && <div className="inline-form">
          <h4>Your attempts</h4>
          {quizAttempts.map(attempt => <p key={attempt.id}>
            Attempt {attempt.attemptNumber}: {attempt.submittedAt ?
              attempt.grade === null ? 'Awaiting essay grading' : `${attempt.grade}%` :
                attempt.isTimedOut ? 'Time expired' : 'In progress'}
            {attempt.isTimedOut && attempt.submittedAt && ' · timed out'}
          </p>)}
          {activeAttempt ? <form onSubmit={event => submitAttempt(event, activity.id, activeAttempt)}>
            <h4>Attempt {activeAttempt.attempt.attemptNumber}</h4>
            {activeAttempt.deadlineAt && <p>Deadline: {new Date(activeAttempt.deadlineAt).toLocaleTimeString()} · {
              Math.max(0, Math.ceil((Date.parse(activeAttempt.deadlineAt) - clock) / 1000))} seconds remaining</p>}
            {activeAttempt.questions.map((question, index) => <fieldset className="quiz-question" key={question.id}>
              <legend>{index + 1}. {question.prompt} ({question.points} points)</legend>
              {question.type === 'short_answer' || question.type === 'essay' ?
                question.type === 'essay' ?
                  <FieldTextarea aria-label={`Answer ${index + 1}`} maxLength={10000} required
                    value={shortAnswers[question.id] ?? ''} onChange={event =>
                      setShortAnswers(current => ({...current, [question.id]: event.target.value}))} /> :
                  <FieldInput aria-label={`Answer ${index + 1}`} maxLength={1000}
                value={shortAnswers[question.id] ?? ''} onChange={event =>
                  setShortAnswers(current => ({...current, [question.id]: event.target.value}))} /> :
                question.options.map((option, optionIndex) => <label className="quiz-option" key={optionIndex}>
                  <FieldInput type={question.type === 'multiple_choice' ? 'checkbox' : 'radio'}
                    name={`quiz-question-${question.id}`}
                    checked={(selectedOptions[question.id] ?? []).includes(optionIndex)}
                    onChange={() => toggleOption(question.id, optionIndex, question.type === 'multiple_choice')} />
                  {option}
                </label>)}
            </fieldset>)}
            <ActionButton disabled={busy}>Submit attempt</ActionButton>
          </form> : canStart && quizQuestions.length > 0 ?
            <ActionButton type="button" disabled={busy} onClick={() => startAttempt(activity.id)}>
              {latestAttempt ? 'Resume or start next attempt' : 'Start quiz'}
            </ActionButton> : <p>No attempts remain.</p>}
        </div>}
        {(quizHistory[activity.id] ?? []).length > 0 && <Disclosure className="interactive-item" label={<>Imported Moodle attempts ({quizHistory[activity.id].length})</>}>
          {(quizHistory[activity.id] ?? []).map(attempt => <article key={attempt.attemptId}>
            <p>{attempt.userName} · attempt {attempt.attemptNumber} · {attempt.state} · {
              attempt.grade === null ? 'score unavailable' : `${attempt.grade}%`}
              {attempt.finishedAt ? ` · submitted ${new Date(attempt.finishedAt).toLocaleString()}` : ' · unfinished'}
            </p>
            {attempt.responses.map(response => <p key={response.questionId}>
              <strong>{response.prompt}</strong><br />Response: {response.answer || '(no answer)'} · {
                response.awardedPoints === null ? 'score unavailable' :
                  `${response.awardedPoints} / ${response.maxPoints} points`}
            </p>)}
          </article>)}
        </Disclosure>}
        {canManage && quizAttempts.length > 0 && <div className="inline-form">
          <h4>Attempt results</h4>
          {quizAttempts.map(attempt => {
            const review = reviews[attempt.id]
            return <article className="interactive-item" key={attempt.id}>
              <p>{attempt.userName} · attempt {attempt.attemptNumber}: {attempt.submittedAt ?
                attempt.grade === null ? 'Awaiting essay grading' : `${attempt.grade}%` : 'In progress'}
                {attempt.isTimedOut && ' · timed out'}</p>
              {attempt.submittedAt && <ActionButton type="button" disabled={busy}
                onClick={() => review ? setReviews(current => {
                  const next = {...current}; delete next[attempt.id]; return next
                }) : loadReview(activity.id, attempt.id)}>
                {review ? 'Close review' : 'Review answers'}
              </ActionButton>}
              {review && <form className="stack-form" onSubmit={event => saveReview(event, activity.id, review)}>
                {review.questions.map(question => <fieldset key={question.questionId}>
                  <legend>{question.prompt} · {question.maxPoints} points</legend>
                  <p>Response: {question.answer || '(no answer)'}</p>
                  {question.type === 'essay' ? <>
                    <label htmlFor={`essay-grade-${question.questionId}`}>Awarded points</label>
                    <FieldInput id={`essay-grade-${question.questionId}`} type="number" min={0}
                      max={question.maxPoints} step="0.01" required
                      value={reviewPoints[attempt.id]?.[question.questionId] ?? ''}
                      onChange={event => setReviewPoints(current => ({...current, [attempt.id]: {
                        ...current[attempt.id], [question.questionId]: event.target.value,
                      }}))} />
                    <label htmlFor={`essay-feedback-${question.questionId}`}>Feedback</label>
                    <FieldTextarea id={`essay-feedback-${question.questionId}`} maxLength={4000}
                      value={reviewFeedback[attempt.id]?.[question.questionId] ?? ''}
                      onChange={event => setReviewFeedback(current => ({...current, [attempt.id]: {
                        ...current[attempt.id], [question.questionId]: event.target.value,
                      }}))} />
                  </> : <p>Automatically awarded: {question.awardedPoints} points</p>}
                  {question.feedback && <p>Feedback: {question.feedback}</p>}
                </fieldset>)}
                {review.questions.some(question => question.type === 'essay') &&
                  <ActionButton disabled={busy}>Save essay grades</ActionButton>}
              </form>}
            </article>
          })}
        </div>}
      </Disclosure>
    })}
    {forums.map(activity => <Disclosure key={activity.id} className="interactive-activity" label={<>Forum: {activity.title} ({(discussions[activity.id] ?? []).length} discussions)</>}>
      {(discussions[activity.id] ?? []).map(discussion => <article className="interactive-item" key={discussion.id}>
        <h4>{discussion.title}{discussion.isLocked && ' (locked)'}</h4>
        <p className="muted">Started by {discussion.author} · {new Date(discussion.createdAt).toLocaleString()}</p>
        {canManage && <ActionButton type="button" disabled={busy} onClick={() => void perform(async () => {
          await request<void>(`/api/lms/activities/${activity.id}/forum/discussions/${discussion.id}/lock`,
            token, 'PATCH', {isLocked: !discussion.isLocked})
          await refresh()
        })}>{discussion.isLocked ? 'Unlock discussion' : 'Lock discussion'}</ActionButton>}
        {discussion.posts.map(post => <div className="forum-post" key={post.id}>
          <strong>{post.author}</strong> <span className="muted">{new Date(post.createdAt).toLocaleString()}</span>
          {post.isHidden && <p className="muted">Hidden by moderator{post.moderationReason ? `: ${post.moderationReason}` : '.'}</p>}
          <p>{post.body}</p>
          {post.attachments.map(attachment => <ActionButton type="button" key={attachment.id} disabled={busy}
            onClick={() => void perform(() => downloadAttachment(activity.id, post.id, attachment))}>
            Download {attachment.fileName} ({Math.ceil(attachment.fileSize / 1024)} KB)
          </ActionButton>)}
          {canManage && <>
            <label htmlFor={`forum-moderation-${post.id}`}>Moderation reason</label>
            <FieldInput id={`forum-moderation-${post.id}`} maxLength={1000}
              value={moderationReasons[post.id] ?? post.moderationReason ?? ''}
              onChange={event => setModerationReasons(current =>
                ({...current, [post.id]: event.target.value}))} />
            <ActionButton type="button" disabled={busy} onClick={() => void perform(async () => {
              await request<void>(`/api/lms/activities/${activity.id}/forum/posts/${post.id}/moderation`,
                token, 'PATCH', {isHidden: !post.isHidden, reason: moderationReasons[post.id] ?? ''})
              await refresh()
            })}>{post.isHidden ? 'Restore post' : 'Hide post'}</ActionButton>
          </>}
          {(!discussion.isLocked || canManage) && <ActionButton type="button" disabled={busy}
            onClick={() => setReplyTargets(current =>
              ({...current, [activity.id]: {discussionId: discussion.id, postId: post.id}}))}>Reply</ActionButton>}
        </div>)}
        {replyTargets[activity.id]?.discussionId === discussion.id && (!discussion.isLocked || canManage) &&
          <form className="inline-form"
          onSubmit={event => {event.preventDefault(); void perform(async () => {
            const target = replyTargets[activity.id]
            const form = new FormData()
            form.append('body', replies[activity.id] ?? '')
            if (target.postId !== null) form.append('parentPostId', String(target.postId))
            for (const file of replyFiles[activity.id] ?? []) form.append('attachments', file)
            await submitForum(`/api/lms/activities/${activity.id}/forum/discussions/${discussion.id}/posts`, form)
            setReplies(current => ({...current, [activity.id]: ''}))
            setReplyFiles(current => ({...current, [activity.id]: []}))
            setReplyTargets(current => {
              const next = {...current}
              delete next[activity.id]
              return next
            })
            await refresh()
          })}}>
          <label htmlFor={`forum-reply-${activity.id}-${discussion.id}`}>Reply</label>
          <FieldTextarea id={`forum-reply-${activity.id}-${discussion.id}`} maxLength={10000} required
            value={replies[activity.id] ?? ''} onChange={event =>
              setReplies(current => ({...current, [activity.id]: event.target.value}))} />
          <label htmlFor={`forum-reply-files-${activity.id}-${discussion.id}`}>Attachments (up to 5; 10 MB each)</label>
          <FieldInput id={`forum-reply-files-${activity.id}-${discussion.id}`} type="file" multiple
            onChange={event => setReplyFiles(current => ({
              ...current, [activity.id]: Array.from(event.target.files ?? []).slice(0, 5),
            }))} />
          <ActionButton disabled={busy}>Post reply</ActionButton>
        </form>}
      </article>)}
      {(forumHistory[activity.id] ?? []).length > 0 && <Disclosure className="interactive-item" label={<>Imported Moodle discussion history ({forumHistory[activity.id].length})</>}>
        {(forumHistory[activity.id] ?? []).map(discussion => <article key={discussion.discussionId}>
          <h4>{discussion.title}</h4>
          <p className="muted">Started by {discussion.author} · {new Date(discussion.createdAt).toLocaleString()}</p>
          {discussion.posts.map(post => <div className="forum-post" key={post.id}>
            <strong>{post.author}</strong> <span className="muted">{new Date(post.createdAt).toLocaleString()}</span>
            <p>{post.body}</p>
          </div>)}
        </article>)}
      </Disclosure>}
      <form className="inline-form" onSubmit={event => {event.preventDefault(); void perform(async () => {
        const form = new FormData()
        form.append('title', discussionTitles[activity.id] ?? '')
        form.append('body', discussionBodies[activity.id] ?? '')
        for (const file of discussionFiles[activity.id] ?? []) form.append('attachments', file)
        await submitForum(`/api/lms/activities/${activity.id}/forum/discussions`, form)
        setDiscussionTitles(current => ({...current, [activity.id]: ''}))
        setDiscussionBodies(current => ({...current, [activity.id]: ''}))
        setDiscussionFiles(current => ({...current, [activity.id]: []}))
        await refresh()
        setNotice('Discussion posted.')
      })}}>
        <h4>Start a discussion</h4>
        <label htmlFor={`forum-title-${activity.id}`}>Title</label>
        <FieldInput id={`forum-title-${activity.id}`} maxLength={255} required
          value={discussionTitles[activity.id] ?? ''} onChange={event =>
            setDiscussionTitles(current => ({...current, [activity.id]: event.target.value}))} />
        <label htmlFor={`forum-body-${activity.id}`}>Post</label>
        <FieldTextarea id={`forum-body-${activity.id}`} maxLength={10000} required
          value={discussionBodies[activity.id] ?? ''} onChange={event =>
            setDiscussionBodies(current => ({...current, [activity.id]: event.target.value}))} />
        <label htmlFor={`forum-files-${activity.id}`}>Attachments (up to 5; 10 MB each)</label>
        <FieldInput id={`forum-files-${activity.id}`} type="file" multiple
          onChange={event => setDiscussionFiles(current => ({
            ...current, [activity.id]: Array.from(event.target.files ?? []).slice(0, 5),
          }))} />
        <ActionButton disabled={busy}>Post discussion</ActionButton>
      </form>
    </Disclosure>)}
  </section>
}
