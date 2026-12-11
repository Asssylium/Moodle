import {ActionButton} from './ui'
import {useEffect, useState} from 'react'

type Assignment = {id: number; title: string}
type Cell = {assignmentId: number; submitted: boolean; grade: number | null}
type Quiz = {id: number; title: string}
type QuizCell = {quizId: number; score: number | null; maxScore: number | null}
type Student = {id: number; name: string; grades: Cell[]; gradedCount: number; gradedAverage: number | null;
  quizGrades: QuizCell[]; quizAttemptedCount: number; quizAveragePercent: number | null}
type GradebookData = {assignments: Assignment[]; quizzes: Quiz[]; students: Student[]}

export default function Gradebook({courseId, token}: {courseId: number; token: string}) {
  const [data, setData] = useState<GradebookData | null>(null)
  const [revision, setRevision] = useState(0)
  const [error, setError] = useState('')

  useEffect(() => {
    const controller = new AbortController()
    fetch(`/api/lms/courses/${courseId}/gradebook`, {
      headers: {Authorization: `Bearer ${token}`}, signal: controller.signal,
    }).then(async response => {
      if (!response.ok) throw new Error(`Unable to load gradebook (${response.status}).`)
      return response.json() as Promise<GradebookData>
    }).then(result => {setData(result); setError('')})
      .catch((cause: unknown) => {if (!controller.signal.aborted) setError(cause instanceof Error ? cause.message : 'Unable to load gradebook.')})
    return () => controller.abort()
  }, [courseId, token, revision])

  return <section className="gradebook">
    <h3>Gradebook</h3>
    <p><small>Assignment and quiz averages are separate and use graded/attempted work only. They are not a weighted course total.</small></p>
    <ActionButton className="link-button" type="button" onClick={() => setRevision(value => value + 1)}>Refresh grades</ActionButton>
    {error && <p className="alert" role="alert">{error}</p>}
    {!data ? <p>Loading grades…</p> : data.students.length === 0 ? <p>No enrolled students yet.</p> :
      <div className="gradebook-scroll"><table>
        <thead><tr><th scope="col">Student</th>{data.assignments.map(item =>
          <th scope="col" key={`assignment-${item.id}`}>Assignment: {item.title}</th>)}
          <th scope="col">Assignment average</th>{data.quizzes.map(item =>
            <th scope="col" key={`quiz-${item.id}`}>Quiz: {item.title}</th>)}
          <th scope="col">Quiz average</th></tr></thead>
        <tbody>{data.students.map(student => <tr key={student.id}>
          <th scope="row">{student.name}</th>
          {student.grades.map(cell => <td key={cell.assignmentId}>
            {cell.grade === null ? cell.submitted ? 'Awaiting grade' : 'Not submitted' : `${cell.grade}/100`}
          </td>)}
          <td>{student.gradedAverage === null ? '—' : `${student.gradedAverage}/100`}
            <small> ({student.gradedCount}/{data.assignments.length} graded)</small></td>
          {student.quizGrades.map(cell => <td key={`quiz-${cell.quizId}`}>
            {cell.score === null ? 'Not attempted' : `${cell.score}/${cell.maxScore}`}
          </td>)}
          <td>{student.quizAveragePercent === null ? '—' : `${student.quizAveragePercent}%`}
            <small> ({student.quizAttemptedCount}/{data.quizzes.length} attempted)</small></td>
        </tr>)}</tbody>
      </table></div>}
  </section>
}
