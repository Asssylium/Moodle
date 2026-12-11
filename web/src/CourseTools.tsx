import {ActionButton, FieldInput, FieldTextarea, FieldSelect, Disclosure} from './ui'
import {useCallback, useEffect, useMemo, useState, type FormEvent} from 'react'

type Activity = {id: number; type: string; title: string; content: string; url: string | null}
type Participant = {id: number; displayName: string; role: string}
type FileInfo = {id: string; fileName: string; areaPath: string; fileSize: number; createdAt: string}
type Submission = {activityId: number; userId: number; content: string; submittedAt: string}
type Grade = {activityId: number; userId: number; studentName: string; grade: number; feedback: string; gradedAt: string}
type Message = {
  id: number; senderId: number; senderName: string; recipientId: number; recipientName: string; body: string; sentAt: string
}
type MoodleGroupHistory = {groupId: number; name: string; description: string; members: string[]}
type MoodleCompletionHistory = {
  userId: number; userName: string; activityId: number | null; activityTitle: string | null
  state: number; modifiedAt: string; completedAt: string | null
}
type MoodleGradeHistory = {
  gradeId: number; userId: number; userName: string; activityId: number | null; itemType: string
  itemModule: string | null; itemName: string | null; rawGrade: number | null; rawGradeMin: number
  rawGradeMax: number; finalGrade: number | null; feedback: string; modifiedAt: string
}
type MoodleCourseHistory = {
  groups: MoodleGroupHistory[]; completions: MoodleCompletionHistory[]; grades: MoodleGradeHistory[]
}
type MoodleMessageHistory = {
  sourceKey: string; messageId: number; conversationId: number; senderId: number; senderName: string
  subject: string; body: string; sentAt: string; readAt: string | null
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

export default function CourseTools({courseId, token, userId, canManage, activities}: {
  courseId: number; token: string; userId: number; canManage: boolean; activities: Activity[]
}) {
  const [files, setFiles] = useState<FileInfo[]>([])
  const [participants, setParticipants] = useState<Participant[]>([])
  const [messages, setMessages] = useState<Message[]>([])
  const [moodleMessages, setMoodleMessages] = useState<MoodleMessageHistory[]>([])
  const [moodleHistory, setMoodleHistory] = useState<MoodleCourseHistory>({
    groups: [], completions: [], grades: [],
  })
  const [grades, setGrades] = useState<Grade[]>([])
  const [submissions, setSubmissions] = useState<Record<number, Submission[]>>({})
  const [recipientId, setRecipientId] = useState('')
  const [messageBody, setMessageBody] = useState('')
  const [submissionText, setSubmissionText] = useState<Record<number, string>>({})
  const [gradeValues, setGradeValues] = useState<Record<string, string>>({})
  const [feedbackValues, setFeedbackValues] = useState<Record<string, string>>({})
  const [selectedFile, setSelectedFile] = useState<File | null>(null)
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const assignments = useMemo(() => activities.filter(activity => activity.type === 'assignment'), [activities])
  const unreadMoodleMessages = moodleMessages.filter(message =>
    message.senderId !== userId && !message.readAt).length

  const refresh = useCallback(async () => {
    const [nextFiles, nextParticipants, nextMessages, nextGrades, nextMoodleHistory, nextMoodleMessages] = await Promise.all([
      request<FileInfo[]>(`/api/lms/courses/${courseId}/files`, token),
      request<Participant[]>(`/api/lms/courses/${courseId}/participants`, token),
      request<Message[]>(`/api/lms/courses/${courseId}/messages`, token),
      request<Grade[]>(`/api/lms/courses/${courseId}/grades`, token),
      request<MoodleCourseHistory>(`/api/lms/courses/${courseId}/moodle-history`, token),
      request<MoodleMessageHistory[]>('/api/lms/moodle-history/messages', token),
    ])
    const assignmentSubmissions = await Promise.all(assignments.map(activity =>
      request<Submission[]>(`/api/lms/activities/${activity.id}/submissions`, token)))
    setFiles(nextFiles)
    setParticipants(nextParticipants)
    setMessages(nextMessages)
    setMoodleHistory(nextMoodleHistory)
    setMoodleMessages(nextMoodleMessages)
    setGrades(nextGrades)
    setSubmissions(Object.fromEntries(assignments.map((activity, index) => [activity.id, assignmentSubmissions[index]])))
    setSubmissionText(Object.fromEntries(assignments.map((activity, index) => [
      activity.id, assignmentSubmissions[index]?.find(submission => submission.userId === userId)?.content ?? '',
    ])))
  }, [assignments, courseId, token, userId])

  useEffect(() => {
    let active = true
    const load = async () => {
      try { await refresh() }
      catch (error) {
        if (active) setNotice(error instanceof Error ? error.message : 'Unable to load course tools.')
      }
    }
    void load()
    return () => {active = false}
  }, [refresh])

  async function perform(action: () => Promise<void>) {
    setBusy(true)
    setNotice('')
    try { await action() }
    catch (error) { setNotice(error instanceof Error ? error.message : 'Request failed.') }
    finally { setBusy(false) }
  }

  async function download(file: FileInfo) {
    await perform(async () => {
      const response = await fetch(`/api/lms/files/${file.id}`, {headers: {Authorization: `Bearer ${token}`}})
      if (!response.ok) throw new Error(`Download failed (${response.status}).`)
      const objectUrl = URL.createObjectURL(await response.blob())
      const anchor = document.createElement('a')
      anchor.href = objectUrl
      anchor.download = file.fileName
      anchor.click()
      URL.revokeObjectURL(objectUrl)
    })
  }

  function upload(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!selectedFile) return
    void perform(async () => {
      const data = new FormData()
      data.append('file', selectedFile)
      const response = await fetch(`/api/lms/courses/${courseId}/files`, {
        method: 'POST', headers: {Authorization: `Bearer ${token}`}, body: data,
      })
      if (!response.ok) throw new Error(`Upload failed (${response.status}).`)
      setSelectedFile(null)
      await refresh()
      setNotice('File uploaded.')
    })
  }

  return <section className="course-tools">
    {notice && <p className="notice" role="status">{notice}</p>}
    <Disclosure label={<>Course files ({files.length})</>}>
      <ul>{files.map(file => <li key={file.id}>
        <ActionButton type="button" className="link-button" onClick={() => void download(file)}>
          {`${file.areaPath}${file.fileName}`} ({Math.ceil(file.fileSize / 1024)} KB)
        </ActionButton>
      </li>)}</ul>
      {canManage && <form className="inline-form" onSubmit={upload}>
        <label htmlFor={`course-file-${courseId}`}>Upload a file (10 MB maximum)</label>
        <FieldInput id={`course-file-${courseId}`} type="file" required onChange={event => setSelectedFile(event.target.files?.[0] ?? null)} />
        <ActionButton disabled={busy || !selectedFile}>Upload</ActionButton>
      </form>}
    </Disclosure>
    <Disclosure label={<>Direct messages ({messages.length})</>}>
      <ul className="message-list">{messages.map(message => <li key={message.id}>
        <strong>{message.senderName} to {message.recipientName}</strong> {message.body}
      </li>)}</ul>
      <form className="inline-form" onSubmit={event => {event.preventDefault(); void perform(async () => {
        await request<void>(`/api/lms/courses/${courseId}/messages`, token, 'POST',
          {recipientId: Number(recipientId), body: messageBody})
        setMessageBody(''); await refresh(); setNotice('Message sent.')
      })}}>
        <label htmlFor={`message-recipient-${courseId}`}>Send to</label>
        <FieldSelect id={`message-recipient-${courseId}`} value={recipientId} required onChange={event => setRecipientId(event.target.value)}>
          <option value="">Choose participant</option>{participants.filter(person => person.id !== userId).map(person =>
            <option key={person.id} value={person.id}>{person.displayName}</option>)}
        </FieldSelect>
        <label htmlFor={`message-body-${courseId}`}>Message</label>
        <FieldTextarea id={`message-body-${courseId}`} value={messageBody} maxLength={4000} required
          onChange={event => setMessageBody(event.target.value)} />
        <ActionButton disabled={busy || !recipientId}>Send</ActionButton>
      </form>
    </Disclosure>
    <Disclosure label={<>Imported Moodle message history ({moodleMessages.length}; {unreadMoodleMessages} unread)</>}>
      <ul className="message-list">{moodleMessages.map(message => <li key={`${message.conversationId}:${message.messageId}`}>
        <strong>{message.senderName}{message.subject ? ` · ${message.subject}` : ''}</strong>
        {' '}{message.body}
        <small>{message.senderId !== userId ? (message.readAt ? 'Read' : 'Unread') : 'Sent'}
          {' · '}{new Date(message.sentAt).toLocaleString()}</small>
        {message.senderId !== userId && !message.readAt && <ActionButton type="button" disabled={busy}
          onClick={() => void perform(async () => {
            await request<void>(`/api/lms/moodle-history/messages/${message.sourceKey}/${message.messageId}/read`,
              token, 'PUT')
            await refresh()
            setNotice('Message marked as read.')
          })}>Mark as read</ActionButton>}
      </li>)}</ul>
    </Disclosure>
    <Disclosure label={<>Imported Moodle groups ({moodleHistory.groups.length})</>}>
      <ul>{moodleHistory.groups.map(group => <li key={group.groupId}>
        <strong>{group.name}</strong>{group.description && ` — ${group.description}`}
        {group.members.length > 0 && <span> · Members: {group.members.join(', ')}</span>}
      </li>)}</ul>
    </Disclosure>
    <Disclosure label={<>Imported Moodle completion history ({moodleHistory.completions.length})</>}>
      <ul>{moodleHistory.completions.map((completion, index) => <li key={`${completion.userId}:${completion.activityId ?? 'course'}:${index}`}>
        {completion.userName}: {completion.activityTitle ?? 'Course completion'} — {
          ['Incomplete', 'Completed', 'Passed', 'Failed'][completion.state] ?? 'Unknown'}
        {completion.completedAt && ` (${new Date(completion.completedAt).toLocaleDateString()})`}
      </li>)}</ul>
    </Disclosure>
    <Disclosure label={<>Imported Moodle grade history ({moodleHistory.grades.length})</>}>
      <ul>{moodleHistory.grades.map(grade => <li key={grade.gradeId}>
        <strong>{grade.userName}: {grade.itemName || grade.itemModule || grade.itemType}</strong>
        {' '}Final {grade.finalGrade ?? 'not graded'} (raw {grade.rawGrade ?? 'not graded'} / {grade.rawGradeMax})
        {grade.feedback && ` — ${grade.feedback}`}
      </li>)}</ul>
    </Disclosure>
    {assignments.map(activity => <Disclosure key={activity.id} label={<>{canManage ? 'Review' : 'Submit'}: {activity.title}</>}>
      {canManage ? (submissions[activity.id] ?? []).map(submission => {
        const key = `${activity.id}:${submission.userId}`
        const grade = grades.find(item => item.activityId === activity.id && item.userId === submission.userId)
        return <form className="inline-form" key={submission.userId} onSubmit={event => {event.preventDefault(); void perform(async () => {
          await request<void>(`/api/lms/activities/${activity.id}/grades`, token, 'PUT', {
            userId: submission.userId, grade: Number(gradeValues[key]), feedback: feedbackValues[key] ?? '',
          })
          await refresh(); setNotice('Grade saved.')
        })}}>
          <strong>{participants.find(person => person.id === submission.userId)?.displayName ?? `User ${submission.userId}`}</strong>
          <p>{submission.content}</p>
          <label htmlFor={`grade-${key}`}>Grade (0-100)</label>
          <FieldInput id={`grade-${key}`} type="number" min={0} max={100} step="0.01"
            value={gradeValues[key] ?? String(grade?.grade ?? '')}
            onChange={event => setGradeValues(current => ({...current, [key]: event.target.value}))} required />
          <label htmlFor={`feedback-${key}`}>Feedback</label>
          <FieldTextarea id={`feedback-${key}`} maxLength={2000}
            value={feedbackValues[key] ?? grade?.feedback ?? ''}
            onChange={event => setFeedbackValues(current => ({...current, [key]: event.target.value}))} />
          <ActionButton disabled={busy}>Save grade</ActionButton>
        </form>
      }) : <>
        <form className="inline-form" onSubmit={event => {event.preventDefault(); void perform(async () => {
          await request(`/api/lms/activities/${activity.id}/submissions`, token, 'POST',
            {content: submissionText[activity.id] ?? ''})
          await refresh(); setNotice('Submission saved.')
        })}}>
          <label htmlFor={`submission-${activity.id}`}>Your submission</label>
          <FieldTextarea id={`submission-${activity.id}`} value={submissionText[activity.id] ?? ''}
            maxLength={100000} required onChange={event => setSubmissionText(current =>
              ({...current, [activity.id]: event.target.value}))} />
          <ActionButton disabled={busy}>Submit assignment</ActionButton>
        </form>
        {grades.filter(grade => grade.activityId === activity.id && grade.userId === userId).map(grade =>
          <p key={grade.activityId} className="grade-result">Grade: {grade.grade}/100. {grade.feedback}</p>)}
      </>}
    </Disclosure>)}
  </section>
}

