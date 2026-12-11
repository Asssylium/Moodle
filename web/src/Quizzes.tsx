import {ActionButton, FieldInput, FieldTextarea, FieldSelect} from './ui'
import {useCallback, useEffect, useState, type FormEvent} from 'react'

type QuizSummary = {id: number; sectionId: number; title: string; isPublished: boolean;
  score: number | null; maxScore: number | null}
type Option = {id: number; label: string; isCorrect: boolean}
type Question = {id: number; prompt: string; points: number; options: Option[]}
type QuizDetail = {id: number; title: string; canAuthor: boolean; questions: Question[];
  score: number | null; maxScore: number | null}

export default function Quizzes({courseId, token, canAuthor, sections}: {
  courseId: number; token: string; canAuthor: boolean; sections: {id: number; title: string}[]
}) {
  const [quizzes, setQuizzes] = useState<QuizSummary[]>([])
  const [selectedId, setSelectedId] = useState<number | null>(null)
  const [detail, setDetail] = useState<QuizDetail | null>(null)
  const [revision, setRevision] = useState(0)
  const [sectionId, setSectionId] = useState('')
  const [title, setTitle] = useState('')
  const [prompt, setPrompt] = useState('')
  const [points, setPoints] = useState('1')
  const [choices, setChoices] = useState(['', '', '', ''])
  const [correctIndex, setCorrectIndex] = useState('0')
  const [answers, setAnswers] = useState<Record<number, number>>({})
  const [message, setMessage] = useState('')
  const [busy, setBusy] = useState(false)

  const request = useCallback(async function request<T>(path: string, method = 'GET', body?: unknown): Promise<T> {
    const response = await fetch(path, {method,
      headers: {Authorization: `Bearer ${token}`, ...(body ? {'Content-Type': 'application/json'} : {})},
      body: body ? JSON.stringify(body) : undefined})
    if (!response.ok) {
      const problem = await response.json().catch(() => ({})) as {message?: string}
      throw new Error(problem.message ?? `Quiz request failed (${response.status}).`)
    }
    return response.status === 204 ? undefined as T : response.json() as Promise<T>
  }, [token])

  useEffect(() => {
    let active = true
    request<QuizSummary[]>(`/api/lms/courses/${courseId}/quizzes`).then(result => {
      if (active) setQuizzes(result)
    }).catch((error: unknown) => {if (active) setMessage(error instanceof Error ? error.message : 'Unable to load quizzes.')})
    return () => {active = false}
  }, [courseId, revision, request])

  useEffect(() => {
    if (selectedId === null) return
    let active = true
    request<QuizDetail>(`/api/lms/quizzes/${selectedId}`).then(result => {
      if (active) setDetail(result)
    }).catch((error: unknown) => {if (active) setMessage(error instanceof Error ? error.message : 'Unable to load quiz.')})
    return () => {active = false}
  }, [selectedId, revision, request])

  async function perform(action: () => Promise<void>) {
    setBusy(true); setMessage('')
    try { await action() }
    catch (error) { setMessage(error instanceof Error ? error.message : 'Quiz request failed.') }
    finally { setBusy(false) }
  }

  function createQuiz(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    void perform(async () => {
      const result = await request<{id: number}>(`/api/lms/sections/${sectionId}/quizzes`, 'POST',
        {sectionId: Number(sectionId), title})
      setTitle(''); setSectionId(''); setSelectedId(result.id)
      setRevision(value => value + 1); setMessage('Quiz created as a draft. Add a question before publishing.')
    })
  }

  function addQuestion(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!detail) return
    void perform(async () => {
      await request(`/api/lms/quizzes/${detail.id}/questions`, 'POST',
        {prompt, points: Number(points), options: choices, correctIndex: Number(correctIndex)})
      setPrompt(''); setPoints('1'); setChoices(['', '', '', '']); setCorrectIndex('0')
      setRevision(value => value + 1); setMessage('Question added.')
    })
  }

  function publish(quiz: QuizSummary) {
    void perform(async () => {
      await request(`/api/lms/quizzes/${quiz.id}/publication`, 'PATCH', {isPublished: !quiz.isPublished})
      setRevision(value => value + 1)
      setMessage(quiz.isPublished ? 'Quiz hidden.' : 'Quiz published to students.')
    })
  }

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!detail || Object.keys(answers).length !== detail.questions.length) {
      setMessage('Answer every question.'); return
    }
    void perform(async () => {
      const result = await request<{score: number; maxScore: number}>(`/api/lms/quizzes/${detail.id}/attempt`,
        'POST', {answers})
      setRevision(value => value + 1)
      setMessage(`Quiz submitted. Score: ${result.score}/${result.maxScore}.`)
    })
  }

  return <section className="quizzes">
    <h3>Quizzes</h3>
    {message && <p className="notice" role="status">{message}</p>}
    {quizzes.length === 0 ? <p>No quizzes yet.</p> : <ul className="quiz-list">{quizzes.map(quiz => <li key={quiz.id}>
      <strong>{quiz.title}</strong> {canAuthor && !quiz.isPublished && <span className="badge">Draft</span>}
      {quiz.score !== null && <span> Score: {quiz.score}/{quiz.maxScore}</span>}
      <div><ActionButton type="button" className="link-button" onClick={() => {
        setDetail(null); setSelectedId(quiz.id); setAnswers({})
      }}>Open quiz</ActionButton>
        {canAuthor && <ActionButton type="button" className="link-button" disabled={busy}
          onClick={() => publish(quiz)}>{quiz.isPublished ? 'Hide' : 'Publish'}</ActionButton>}</div>
    </li>)}</ul>}
    {detail && <div className="quiz-detail">
      <h4>{detail.title}</h4>
      {detail.score !== null && <p>Your score: {detail.score}/{detail.maxScore}</p>}
      {detail.questions.length === 0 && <p>Add a question to this quiz.</p>}
      <form onSubmit={submit}>{detail.questions.map((question, index) => <fieldset key={question.id}>
        <legend>{index + 1}. {question.prompt} ({question.points} points)</legend>
        {question.options.map(option => <label className="quiz-choice" key={option.id}>
          <FieldInput type="radio" name={`question-${question.id}`} value={option.id}
            checked={answers[question.id] === option.id}
            disabled={detail.canAuthor || detail.score !== null}
            onChange={() => setAnswers(current => ({...current, [question.id]: option.id}))} />
          {option.label} {detail.canAuthor && option.isCorrect && <strong>(correct)</strong>}
        </label>)}</fieldset>)}
        {!detail.canAuthor && detail.score === null && detail.questions.length > 0 &&
          <ActionButton className="primary-button" disabled={busy}>Submit quiz</ActionButton>}
      </form>
      {detail.canAuthor && <form className="stack-form quiz-editor" onSubmit={addQuestion}>
        <h4>Add question</h4>
        <label htmlFor="quiz-prompt">Prompt</label>
        <FieldTextarea id="quiz-prompt" value={prompt} required maxLength={2000}
          onChange={event => setPrompt(event.target.value)} />
        <label htmlFor="quiz-points">Points</label>
        <FieldInput id="quiz-points" type="number" min="0.01" max="1000" step="0.01" value={points} required
          onChange={event => setPoints(event.target.value)} />
        {choices.map((choice, index) => <div key={index}>
          <label htmlFor={`quiz-choice-${index}`}>Choice {index + 1}</label>
          <FieldInput id={`quiz-choice-${index}`} value={choice} required maxLength={1000}
            onChange={event => setChoices(current => current.map((value, i) => i === index ? event.target.value : value))} />
        </div>)}
        <label htmlFor="quiz-correct">Correct choice</label>
        <FieldSelect id="quiz-correct" value={correctIndex} onChange={event => setCorrectIndex(event.target.value)}>
          {[0, 1, 2, 3].map(index => <option key={index} value={index}>Choice {index + 1}</option>)}
        </FieldSelect><ActionButton disabled={busy}>Add question</ActionButton>
        <small>Questions cannot be added after a student has attempted the quiz.</small>
      </form>}
    </div>}
    {canAuthor && <form className="stack-form quiz-editor" onSubmit={createQuiz}>
      <h4>Create quiz</h4>
      <label htmlFor="quiz-section">Section</label>
      <FieldSelect id="quiz-section" value={sectionId} required onChange={event => setSectionId(event.target.value)}>
        <option value="">Choose section</option>{sections.map(section => <option key={section.id} value={section.id}>{section.title}</option>)}
      </FieldSelect>
      <label htmlFor="quiz-title">Title</label>
      <FieldInput id="quiz-title" value={title} required maxLength={255} onChange={event => setTitle(event.target.value)} />
      <ActionButton disabled={busy}>Create quiz</ActionButton>
    </form>}
  </section>
}
