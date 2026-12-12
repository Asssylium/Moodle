import {afterEach, describe, expect, it, vi} from 'vitest'
import {cleanup, fireEvent, render, screen, within} from '@testing-library/react'
import '@testing-library/jest-dom/vitest'
import CoreLms from './CoreLms'
import App from './App'
import DemoWorkspace from './DemoWorkspace'
import {demoActivityCount, demoCompletion, demoCourses, demoEnrolmentCount, demoFeedback, demoFiles, demoForumDiscussion, demoMessages, demoNotifications, demoQuizAttempt, demoUsers} from './demoData'
import sampleExport from '../../db/sample-moodle-export.json'

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('sample workspace data', () => {
  it('contains the same course and activity structure as the fictional import example', () => {
    expect(demoCourses.map((course) => ({id: course.id, title: course.title})))
      .toEqual(sampleExport.courses.map((course) => ({id: course.id, title: course.title})))
    expect(demoActivityCount(demoCourses[0])).toBe(6)
    expect(demoCourses.flatMap((course) => course.sections.flatMap((section) => section.activities)).map((activity) => activity.id))
      .toEqual(sampleExport.courses.flatMap((course) => course.sections.flatMap((section) => section.activities.map((activity) => activity.id))))
    expect(demoCompletion.activityId).toBe(sampleExport.completions[0].activityId)
    expect(demoFeedback).toMatchObject({activityId: sampleExport.grades[0].activityId, grade: sampleExport.grades[0].finalGrade})
    expect(demoUsers.map((user) => user.id)).toEqual(sampleExport.users.map((user) => user.id))
    expect(demoEnrolmentCount).toBe(sampleExport.courses.reduce((count, course) => count + course.enrolments.length, 0))
    expect(demoFiles.map((file) => file.id)).toEqual(sampleExport.files.map((file) => file.id))
    expect(demoMessages.map((message) => message.id)).toEqual(sampleExport.messages.map((message) => message.id))
    expect(demoNotifications.map((notification) => notification.id)).toEqual(sampleExport.notifications.map((notification) => notification.id))
    expect(demoQuizAttempt.activityId).toBe(sampleExport.quizAttempts[0].activityId)
    expect(demoForumDiscussion.activityId).toBe(sampleExport.forumDiscussions[0].activityId)
  })
})

describe('sample workspace', () => {
  function clickSidebar(label: string) {
    fireEvent.click(within(screen.getByRole('navigation', {name: 'Sample navigation'})).getByRole('button', {name: label}))
  }

  it('shows courses and opens course content and sample feedback', () => {
    render(<DemoWorkspace onSignIn={vi.fn()} />)

    expect(screen.getByRole('heading', {name: 'My courses'})).toBeInTheDocument()
    expect(screen.getByRole('complementary', {name: 'Learning snapshot'})).toHaveTextContent('10')
    expect(screen.getByRole('heading', {name: 'Recent updates'})).toBeInTheDocument()
    const courseCard = screen.getByText('Interaction Design').closest('button')
    expect(courseCard).not.toBeNull()
    fireEvent.click(courseCard!)

    expect(screen.getByRole('heading', {level: 1, name: 'Interaction Design'})).toBeInTheDocument()
    expect(screen.getByRole('heading', {name: 'Interface hierarchy'})).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', {name: /Interface critique/}))

    expect(screen.getByRole('heading', {level: 1, name: 'Interface critique'})).toBeInTheDocument()
    expect(screen.getByText('92 / 100')).toBeInTheDocument()
    expect(screen.getByText(/keyboard focus/)).toBeInTheDocument()
  })

  it('keeps the preview read-only and provides a way back to sign-in', () => {
    const onSignIn = vi.fn()
    const fetchMock = vi.fn()
    vi.stubGlobal('fetch', fetchMock)
    render(<DemoWorkspace onSignIn={onSignIn} />)

    expect(screen.getByText(/Read-only preview with fictional data/)).toBeInTheDocument()
    expect(fetchMock).not.toHaveBeenCalled()
    fireEvent.click(screen.getByRole('button', {name: /Sign in to your account/}))
    expect(onSignIn).toHaveBeenCalledOnce()
    expect(fetchMock).not.toHaveBeenCalled()
  })

  it('collapses and expands the grouped sidebar without losing navigation', () => {
    render(<DemoWorkspace onSignIn={vi.fn()} />)
    expect(screen.getByText('Personal')).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', {name: 'Collapse sidebar'}))
    expect(screen.getByRole('main', {name: 'Sample learning workspace'})).toHaveClass('is-collapsed')
    expect(screen.getByRole('button', {name: 'Expand sidebar'})).toHaveAttribute('aria-expanded', 'false')
    clickSidebar('Grades')
    expect(screen.getByRole('heading', {level: 1, name: 'Grades'})).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', {name: 'Expand sidebar'}))
    expect(screen.getByRole('main', {name: 'Sample learning workspace'})).not.toHaveClass('is-collapsed')
  })

  it('opens and closes the mobile navigation drawer', () => {
    render(<DemoWorkspace onSignIn={vi.fn()} />)
    fireEvent.click(screen.getByRole('button', {name: 'Open navigation'}))
    expect(screen.getByRole('main', {name: 'Sample learning workspace'})).toHaveClass('is-mobile-open')
    expect(screen.getByRole('button', {name: 'Open navigation'})).toHaveAttribute('aria-expanded', 'true')
    fireEvent.click(screen.getAllByRole('button', {name: 'Close navigation'})[0])
    expect(screen.getByRole('main', {name: 'Sample learning workspace'})).not.toHaveClass('is-mobile-open')
  })

  it('starts with a populated preview and can return to the real sign-in form', () => {
    const fetchMock = vi.fn()
    vi.stubGlobal('fetch', fetchMock)
    render(<CoreLms />)

    expect(screen.getByRole('main', {name: 'Sample learning workspace'})).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', {name: /Sign in to your account/}))
    expect(screen.getByRole('heading', {name: 'Sign in to Forma'})).toBeInTheDocument()
    expect(fetchMock).not.toHaveBeenCalled()
    fireEvent.click(screen.getByRole('button', {name: 'Explore the sample workspace'}))
    expect(screen.getByRole('heading', {name: 'My courses'})).toBeInTheDocument()
  })

  it('populates every student preview page without calling the API', () => {
    const fetchMock = vi.fn()
    vi.stubGlobal('fetch', fetchMock)
    render(<DemoWorkspace onSignIn={vi.fn()} />)

    const pages = [
      {nav: 'My courses', record: 'Interaction Design'},
      {nav: 'Activities', record: 'Research glossary'},
      {nav: 'Grades', record: '92 / 100'},
      {nav: 'Messages', record: 'Your feedback is ready. Bring one example to the next studio.'},
      {nav: 'Notifications', record: 'Week 2 materials are available'},
      {nav: 'Files', record: 'studio-notes.txt'},
      {nav: 'My profile', record: 'alex.morgan@forma.example.invalid'},
    ]

    for (const page of pages) {
      clickSidebar(page.nav)
      expect(screen.getByRole('heading', {level: 1, name: page.nav})).toBeInTheDocument()
      expect(screen.getAllByText(page.record).length).toBeGreaterThan(0)
    }
    expect(fetchMock).not.toHaveBeenCalled()
  })

  it('populates teacher and administrator previews after changing role', () => {
    render(<DemoWorkspace onSignIn={vi.fn()} />)

    fireEvent.change(screen.getByRole('combobox', {name: 'Preview as'}), {target: {value: 'teacher'}})
    expect(screen.getByRole('heading', {level: 1, name: 'Teaching tools'})).toBeInTheDocument()
    expect(screen.getByText('Course authoring')).toBeInTheDocument()
    clickSidebar('Files')
    expect(screen.getAllByText('studio-checklist.txt').length).toBeGreaterThan(0)
    expect(screen.queryByText('studio-notes.txt')).not.toBeInTheDocument()

    fireEvent.change(screen.getByRole('combobox', {name: 'Preview as'}), {target: {value: 'admin'}})
    expect(screen.getByRole('heading', {level: 1, name: 'Administration'})).toBeInTheDocument()
    expect(screen.getByText('Jordan Lee')).toBeInTheDocument()
    clickSidebar('AI provider preview')
    expect(screen.getByRole('heading', {level: 1, name: 'AI provider preview'})).toBeInTheDocument()
    expect(screen.getByText('Azure OpenAI')).toBeInTheDocument()
    expect(screen.getByText('No secrets in preview')).toBeInTheDocument()
  })

  it('shows representative quiz, forum, choice, and glossary content', () => {
    render(<DemoWorkspace onSignIn={vi.fn()} />)
    const checks = [
      {name: 'Hierarchy knowledge check', text: 'What should guide the visual hierarchy?'},
      {name: 'Studio discussion', text: 'Which visual cue helped you decide what to do first?'},
      {name: 'Choose a studio focus', text: 'Accessibility review'},
      {name: 'Research glossary', text: 'Visual hierarchy:'},
    ]
    for (const check of checks) {
      clickSidebar('Activities')
      fireEvent.click(screen.getByRole('button', {name: new RegExp(check.name)}))
      expect(screen.getByText(check.text)).toBeInTheDocument()
    }
  })

  it('filters the activity catalog and previews a private sample file', () => {
    render(<DemoWorkspace onSignIn={vi.fn()} />)
    clickSidebar('Activities')
    fireEvent.change(screen.getByRole('combobox', {name: 'Filter activities by course'}), {target: {value: '102'}})
    expect(screen.getByText('2 of 10 activities')).toBeInTheDocument()
    expect(screen.getByText('Chart annotation')).toBeInTheDocument()
    expect(screen.queryByText('Interface critique')).not.toBeInTheDocument()
    fireEvent.change(screen.getByRole('combobox', {name: 'Filter activities by type'}), {target: {value: 'assignment'}})
    expect(screen.getByText('1 of 10 activities')).toBeInTheDocument()

    clickSidebar('Files')
    fireEvent.click(screen.getByRole('button', {name: /studio-notes\.txt/}))
    expect(screen.getByText('Review the course guide before studio.')).toBeInTheDocument()
  })

  it('shows sample AI providers in the separate provider section without an administrator key', () => {
    const fetchMock = vi.fn()
    vi.stubGlobal('fetch', fetchMock)
    render(<App />)

    fireEvent.click(screen.getByRole('button', {name: 'AI providers'}))
    const preview = screen.getByRole('region', {name: 'Sample AI providers'})
    expect(within(preview).getByText('OpenAI')).toBeInTheDocument()
    expect(within(preview).getByText('Azure OpenAI')).toBeInTheDocument()
    expect(within(preview).getByText(/No credentials or live configuration/)).toBeInTheDocument()
    expect(fetchMock).not.toHaveBeenCalled()
  })
})
