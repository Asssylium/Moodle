import {useState} from 'react'
import {
  demoActivityCount,
  demoCompletion,
  demoCourses,
  demoEnrolmentCount,
  demoFeedback,
  demoFiles,
  demoMessages,
  demoNotifications,
  demoProviders,
  demoQuizAttempt,
  demoUsers,
} from './demoData'
import {demoNav, type DemoFeature, type DemoRole} from './demoNavigation'

const descriptions: Record<DemoFeature, string> = {
  courses: 'Browse the courses available to this sample learner.',
  activities: 'A view across the different activity types in the sample courses.',
  grades: 'Historical feedback and scores imported for the sample learner.',
  messages: 'Course conversations stay connected to the people and work they refer to.',
  notifications: 'Updates from courses and activities in one place.',
  files: 'Course resources and private documents from the sample export.',
  profile: 'A preview of account details, separate from live account settings.',
  teaching: 'A course-focused view for authoring and reviewing learning.',
  administration: 'People and course management, kept apart from daily learning.',
  providers: 'An illustrative provider list with no credentials or live configuration.',
}

export default function DemoFeaturePages({feature, role, onOpenCourse, onOpenActivity}: {
  feature: DemoFeature
  role: DemoRole
  onOpenCourse: (id: number) => void
  onOpenActivity: (courseId: number, activityId: number) => void
}) {
  const title = demoNav.find((item) => item.feature === feature)?.label ?? feature
  const person = role === 'student' ? demoUsers[1] : role === 'teacher' ? demoUsers[0] : null
  const visibleFiles = role === 'student' ? demoFiles : demoFiles.filter((file) => file.location !== 'My private files')
  const [activityCourse, setActivityCourse] = useState('all')
  const [activityType, setActivityType] = useState('all')
  const [selectedFileId, setSelectedFileId] = useState<number>(901)
  const selectedFile = visibleFiles.find((file) => file.id === selectedFileId) ?? visibleFiles[0]
  const activities = demoCourses.flatMap((course) => course.sections.flatMap((section) => section.activities.map((activity) => ({course, section, activity}))))
  const filteredActivities = activities.filter(({course, activity}) =>
    (activityCourse === 'all' || String(course.id) === activityCourse) &&
    (activityType === 'all' || activity.type === activityType),
  )
  const activityTypes = [...new Set(activities.map(({activity}) => activity.type))]

  return (
    <div className="demo-content demo-feature-page">
      <span className="demo-eyebrow">{role.toUpperCase()} PREVIEW</span>
      <h1>{title}</h1>
      <p className="demo-lead">{descriptions[feature]}</p>

      {feature === 'courses' && (
        <>
          <div className="demo-metric-grid"><div><span>Courses</span><strong>{demoCourses.length}</strong><small>In the sample catalog</small></div><div><span>Sections</span><strong>{demoCourses.reduce((count, course) => count + course.sections.length, 0)}</strong><small>Organized learning units</small></div><div><span>Activities</span><strong>{activities.length}</strong><small>Across all courses</small></div></div>
          <div className="demo-course-grid demo-feature-courses">{demoCourses.map((course) => <button key={course.id} className={`demo-course-card demo-accent-${course.accent}`} onClick={() => onOpenCourse(course.id)}><span className="demo-pill">{course.subject}</span><strong>{course.title}</strong><span className="demo-course-summary">{course.summary}</span><span className="demo-course-meta">{course.sections.length} {course.sections.length === 1 ? 'section' : 'sections'} · {demoActivityCount(course)} activities <span aria-hidden="true">→</span></span></button>)}</div>
          <section className="demo-feature-panel demo-secondary-section"><div className="demo-panel-heading"><h2>Course pathways</h2><span>Section overview</span></div><div className="demo-profile-course-grid">{demoCourses.map((course) => <div className="demo-pathway" key={course.id}><strong>{course.title}</strong>{course.sections.map((section) => <button key={section.id} onClick={() => onOpenCourse(course.id)}><span>{section.number === 0 ? 'General' : `Week ${section.number}`}</span>{section.title}<span aria-hidden="true">→</span></button>)}</div>)}</div></section>
        </>
      )}

      {feature === 'activities' && (
        <div className="demo-feature-detail-layout">
          <section className="demo-feature-panel" aria-label="Activity catalog">
            <div className="demo-panel-heading"><h2>Activity catalog</h2><span>{filteredActivities.length} of {activities.length} activities</span></div>
            <div className="demo-feature-toolbar">
              <label>Course <select aria-label="Filter activities by course" value={activityCourse} onChange={(event) => setActivityCourse(event.target.value)}><option value="all">All courses</option>{demoCourses.map((course) => <option key={course.id} value={course.id}>{course.title}</option>)}</select></label>
              <label>Type <select aria-label="Filter activities by type" value={activityType} onChange={(event) => setActivityType(event.target.value)}><option value="all">All types</option>{activityTypes.map((type) => <option key={type} value={type}>{type[0].toUpperCase() + type.slice(1)}</option>)}</select></label>
            </div>
            <div className="demo-record-list demo-embedded-list">
              {filteredActivities.map(({course, section, activity}) => <button key={activity.id} className="demo-record-row" onClick={() => onOpenActivity(course.id, activity.id)}><span className={`demo-type-tag demo-type-${activity.type}`}>{activity.type}</span><span><strong>{activity.title}</strong><small>{course.title} · {section.title}</small></span><span className="demo-record-arrow" aria-hidden="true">→</span></button>)}
              {filteredActivities.length === 0 && <p className="demo-filter-empty">No sample activities match these filters.</p>}
            </div>
          </section>
          <aside className="demo-feature-aside">
            <section className="demo-feature-panel"><h2>Activity mix</h2><p>Learning is organized by purpose, not one long list.</p><div className="demo-type-counts">{activityTypes.map((type) => <div key={type}><span>{type[0].toUpperCase() + type.slice(1)}</span><strong>{activities.filter(({activity}) => activity.type === type).length}</strong></div>)}</div></section>
            <section className="demo-feature-panel"><h2>Recently explored</h2><p>{demoCompletion.learnerName} completed the course guide and finished the hierarchy knowledge check.</p><button className="demo-text-link" onClick={() => onOpenActivity(101, demoQuizAttempt.activityId)}>View quiz attempt →</button></section>
          </aside>
        </div>
      )}

      {feature === 'grades' && (
        <>
          <div className="demo-metric-grid demo-grade-metrics"><div><span>Recorded results</span><strong>2</strong><small>Assignment and quiz</small></div><div><span>Average score</span><strong>{(demoFeedback.grade + demoQuizAttempt.score) / 2}%</strong><small>Across these two results</small></div><div><span>Latest feedback</span><strong>{demoFeedback.grade}/100</strong><small>Interface critique</small></div></div>
          <div className="demo-panel-grid">
            <section className="demo-feature-panel demo-panel-wide" aria-label="Grade history">
              <div className="demo-panel-heading"><h2>Grade history</h2><span>Interaction Design · 2 results</span></div>
              <button className="demo-record-row" onClick={() => onOpenActivity(101, 302)}><span className="demo-type-tag demo-type-assignment">Assignment</span><span><strong>Interface critique</strong><small>Feedback from Maya Chen · Click to review</small></span><b>92 / 100</b></button>
              <button className="demo-record-row" onClick={() => onOpenActivity(101, 303)}><span className="demo-type-tag demo-type-quiz">Quiz</span><span><strong>{demoQuizAttempt.title}</strong><small>Finished attempt 1 · Click to review</small></span><b>{demoQuizAttempt.score} / 100</b></button>
            </section>
            <aside className="demo-feature-panel"><h2>Teacher feedback</h2><p>“{demoFeedback.comment}”</p><button className="demo-text-link" onClick={() => onOpenActivity(101, 302)}>Open assignment →</button></aside>
          </div>
          <section className="demo-feature-panel demo-grade-chart" aria-label="Score comparison"><div className="demo-panel-heading"><h2>Score comparison</h2><span>Sample grade history · out of 100</span></div><div className="demo-score-row"><span>Interface critique</span><div><i style={{width: `${demoFeedback.grade}%`}} /></div><strong>{demoFeedback.grade}%</strong></div><div className="demo-score-row"><span>Knowledge check</span><div><i style={{width: `${demoQuizAttempt.score}%`}} /></div><strong>{demoQuizAttempt.score}%</strong></div></section>
        </>
      )}

      {feature === 'messages' && (
        <>
          <div className="demo-metric-grid"><div><span>Conversations</span><strong>{demoMessages.length}</strong><small>Imported history</small></div><div><span>Participants</span><strong>2</strong><small>Maya and Alex</small></div><div><span>Related course</span><strong>1</strong><small>Interaction Design</small></div></div>
          <div className="demo-panel-grid">
            <section className="demo-feature-panel demo-panel-wide" aria-label="Message history">
              <div className="demo-panel-heading"><h2>Interface critique feedback</h2><span>Conversation with Maya Chen</span></div>
              {demoMessages.map((message) => <article className="demo-message" key={message.id}><span className="demo-avatar">MC</span><div><strong>{message.sender}</strong><small>{message.course} · {message.subject}</small><p>{message.body}</p></div></article>)}
              <div className="demo-readonly-reply">Reply is available after signing in to your account.</div>
            </section>
            <aside className="demo-feature-panel"><h2>Conversation context</h2><dl className="demo-facts"><div><dt>Course</dt><dd>Interaction Design</dd></div><div><dt>Topic</dt><dd>Interface critique feedback</dd></div><div><dt>Access</dt><dd>Private conversation</dd></div></dl><button className="demo-text-link" onClick={() => onOpenActivity(101, 302)}>Review related assignment →</button></aside>
          </div>
          <section className="demo-feature-panel demo-secondary-section"><div className="demo-panel-heading"><h2>Related learning</h2><span>Connected to this conversation</span></div><div className="demo-profile-course-grid"><button onClick={() => onOpenActivity(101, 302)}><span className="demo-pill">Assignment</span><strong>Interface critique</strong><small>Read Maya Chen’s grade feedback · 92 / 100</small></button><button onClick={() => onOpenCourse(101)}><span className="demo-pill">Course</span><strong>Interaction Design</strong><small>Return to the section and its activities</small></button></div></section>
        </>
      )}

      {feature === 'notifications' && (
        <>
          <div className="demo-metric-grid"><div><span>Notifications</span><strong>{demoNotifications.length}</strong><small>From the sample export</small></div><div><span>Unread</span><strong>{demoNotifications.filter((item) => item.unread).length}</strong><small>Feedback is ready</small></div><div><span>Courses with updates</span><strong>1</strong><small>Interaction Design</small></div></div>
          <div className="demo-panel-grid"><section className="demo-feature-panel demo-panel-wide" aria-label="Notification history"><div className="demo-panel-heading"><h2>Recent notifications</h2><span>Newest first</span></div>{demoNotifications.map((notification) => <article className="demo-notification" key={notification.id}><span className={notification.unread ? 'demo-notification-dot unread' : 'demo-notification-dot'} /><div><strong>{notification.title}</strong><small>{notification.course} · {notification.unread ? 'Unread' : 'Read'}</small><p>{notification.body}</p></div></article>)}</section><aside className="demo-feature-panel"><h2>Next steps</h2><p>Feedback and course updates are grouped here so nothing important is buried in a course page.</p><button className="demo-text-link" onClick={() => onOpenActivity(101, 302)}>Read critique feedback →</button><button className="demo-text-link" onClick={() => onOpenCourse(101)}>Open Interaction Design →</button></aside></div>
          <section className="demo-feature-panel demo-secondary-section"><div className="demo-panel-heading"><h2>Follow the update</h2><span>Two paths into the course</span></div><div className="demo-profile-course-grid"><button onClick={() => onOpenActivity(101, 302)}><span className="demo-pill">Feedback</span><strong>Interface critique</strong><small>Review the imported grade and teacher comment</small></button><button onClick={() => onOpenCourse(101)}><span className="demo-pill">Course update</span><strong>Research synthesis</strong><small>Explore Week 2 materials in Interaction Design</small></button></div></section>
        </>
      )}

      {feature === 'files' && (
        <>
          <div className="demo-metric-grid"><div><span>Available files</span><strong>{visibleFiles.length}</strong><small>In this role preview</small></div><div><span>Course resources</span><strong>1</strong><small>Interaction Design</small></div><div><span>Private files</span><strong>{role === 'student' ? 1 : 0}</strong><small>Only shown to the owner</small></div></div>
          <div className="demo-panel-grid">
            <section className="demo-feature-panel demo-panel-wide" aria-label="Sample files"><div className="demo-panel-heading"><h2>File library</h2><span>{visibleFiles.length} {visibleFiles.length === 1 ? 'document' : 'documents'}</span></div>{visibleFiles.map((file) => <button className={selectedFile.id === file.id ? 'demo-record-row demo-selected-row' : 'demo-record-row'} key={file.id} onClick={() => setSelectedFileId(file.id)}><span className="demo-file-symbol">TXT</span><span><strong>{file.name}</strong><small>{file.location}</small></span><span className="demo-file-kind">Preview →</span></button>)}</section>
            <aside className="demo-feature-panel demo-file-preview"><span className="demo-eyebrow">TEXT PREVIEW</span><h2>{selectedFile.name}</h2><small>{selectedFile.location}</small><p>{selectedFile.preview}</p><span className="demo-context-label">Read-only sample · No download required</span></aside>
          </div>
          <section className="demo-feature-panel demo-secondary-section"><div className="demo-panel-heading"><h2>Organized by access</h2><span>Course and personal storage</span></div><div className="demo-profile-course-grid"><div className="demo-person-card"><span className="demo-file-symbol">C</span><span><strong>Course resources</strong><small>Shared with enrolled learners in Interaction Design.</small></span></div>{role === 'student' && <div className="demo-person-card"><span className="demo-file-symbol">P</span><span><strong>Private files</strong><small>Visible only in the sample learner’s personal area.</small></span></div>}</div></section>
        </>
      )}

      {feature === 'profile' && (
        <>
          <div className="demo-panel-grid">
            <section className="demo-feature-panel demo-panel-wide" aria-label="Sample profile"><div className="demo-profile-head"><span className="demo-avatar">{person ? person.name.split(' ').map((part) => part[0]).join('') : 'DA'}</span><div><h2>{person?.name ?? 'Demo Administrator'}</h2><p>{role === 'admin' ? 'Administrator preview account' : person?.email}</p></div></div><div className="demo-profile-details"><span>Role</span><strong>{role[0].toUpperCase() + role.slice(1)}</strong><span>Account status</span><strong>Sample only</strong><span>Workspace</span><strong>Forma learning</strong><span>Data source</span><strong>Fictional Moodle export</strong></div></section>
            <aside className="demo-feature-panel"><h2>Account settings</h2><p>Your display name and password can be changed after signing in. The preview stores no personal changes.</p><div className="demo-context-divider" /><span className="demo-context-label">Current role</span><strong>{role[0].toUpperCase() + role.slice(1)}</strong></aside>
          </div>
          <section className="demo-feature-panel demo-profile-courses"><div className="demo-panel-heading"><h2>{role === 'admin' ? 'Visible sample courses' : 'My course connections'}</h2><span>{demoCourses.length} courses</span></div><div className="demo-profile-course-grid">{demoCourses.map((course) => <button key={course.id} onClick={() => onOpenCourse(course.id)}><span className="demo-pill">{course.subject}</span><strong>{course.title}</strong><small>{demoActivityCount(course)} activities · {role === 'student' ? 'Student' : role === 'teacher' ? 'Teacher' : 'Administrator'} view</small></button>)}</div></section>
        </>
      )}

      {feature === 'teaching' && (
        <>
          <div className="demo-metric-grid"><div><span>Courses</span><strong>3</strong><small>Teacher enrolments</small></div><div><span>Learners</span><strong>2</strong><small>Interaction Design</small></div><div><span>Activities</span><strong>10</strong><small>Across sample courses</small></div></div>
          <div className="demo-panel-grid"><section className="demo-feature-panel demo-panel-wide"><div className="demo-panel-heading"><h2>Course authoring</h2><span>Interaction Design</span></div>{demoCourses[0].sections.map((section) => <button className="demo-record-row" key={section.id} onClick={() => onOpenCourse(101)}><span className="demo-pill">{section.number === 0 ? 'General' : `Week ${section.number}`}</span><span><strong>{section.title}</strong><small>{section.activities.length} activities · {section.description}</small></span><span className="demo-record-arrow" aria-hidden="true">→</span></button>)}</section><aside className="demo-feature-panel"><h2>Review queue</h2><p>Interface critique has a sample grade and written feedback. Open the grade history to review it.</p><button className="demo-text-link" onClick={() => onOpenActivity(101, 302)}>Review feedback →</button></aside></div>
          <section className="demo-feature-panel demo-secondary-section"><div className="demo-panel-heading"><h2>Interaction Design participants</h2><span>1 teacher · 2 learners</span></div><div className="demo-profile-course-grid">{demoUsers.map((user) => <div className="demo-person-card" key={user.id}><span className="demo-avatar">{user.name.split(' ').map((part) => part[0]).join('')}</span><span><strong>{user.name}</strong><small>{user.role} · {user.email}</small></span></div>)}</div></section>
        </>
      )}

      {feature === 'administration' && (
        <>
          <div className="demo-metric-grid"><div><span>Users</span><strong>{demoUsers.length}</strong><small>Fictional accounts</small></div><div><span>Courses</span><strong>{demoCourses.length}</strong><small>Sample catalog</small></div><div><span>Enrolments</span><strong>{demoEnrolmentCount}</strong><small>Across three courses</small></div></div>
          <div className="demo-panel-grid"><section className="demo-feature-panel demo-panel-wide"><div className="demo-panel-heading"><h2>People</h2><span>{demoUsers.length} users</span></div>{demoUsers.map((user) => <div className="demo-record-row demo-static-row" key={user.id}><span className="demo-avatar">{user.name.split(' ').map((part) => part[0]).join('')}</span><span><strong>{user.name}</strong><small>{user.email}</small></span><span className="demo-pill">{user.role}</span></div>)}</section><aside className="demo-feature-panel demo-import-panel"><span className="demo-hero-tag">MIGRATION</span><h2>Import Moodle export</h2><p>The sample contains people, courses, activity history, files, messages, and notifications.</p><span>Preview only · No import is performed</span></aside></div>
          <section className="demo-feature-panel demo-secondary-section"><div className="demo-panel-heading"><h2>Course catalog</h2><span>{demoCourses.length} courses · {demoEnrolmentCount} enrolments</span></div>{demoCourses.map((course) => <button className="demo-record-row" key={course.id} onClick={() => onOpenCourse(course.id)}><span className="demo-file-symbol">{course.subject.slice(0, 2).toUpperCase()}</span><span><strong>{course.title}</strong><small>{course.summary}</small></span><span className="demo-file-kind">{demoActivityCount(course)} activities →</span></button>)}</section>
        </>
      )}

      {feature === 'providers' && (
        <>
          <div className="demo-metric-grid"><div><span>Example providers</span><strong>{demoProviders.length}</strong><small>Illustrative entries</small></div><div><span>Connected providers</span><strong>0</strong><small>No real credentials</small></div><div><span>Live changes</span><strong>0</strong><small>Preview is read-only</small></div></div>
          <div className="demo-panel-grid"><section className="demo-feature-panel demo-panel-wide"><div className="demo-panel-heading"><h2>Provider configuration</h2><span>{demoProviders.length} examples</span></div>{demoProviders.map((provider) => <div className="demo-record-row demo-static-row" key={provider.name}><span className="demo-file-symbol">AI</span><span><strong>{provider.name}</strong><small>{provider.type}</small></span><span className="demo-provider-status">{provider.status}</span></div>)}</section><aside className="demo-feature-panel"><h2>No secrets in preview</h2><p>These illustrative records are not connected to providers. Use the live administrator flow to configure real integrations.</p></aside></div>
          <section className="demo-feature-panel demo-secondary-section"><div className="demo-panel-heading"><h2>How live configuration differs</h2><span>Administrator access required</span></div><div className="demo-profile-course-grid"><div className="demo-person-card"><span className="demo-file-symbol">01</span><span><strong>Verify access</strong><small>Use the migration administrator key in the live provider tab.</small></span></div><div className="demo-person-card"><span className="demo-file-symbol">02</span><span><strong>Choose a provider type</strong><small>Review supported fields without revealing saved credentials.</small></span></div><div className="demo-person-card"><span className="demo-file-symbol">03</span><span><strong>Save to a test database</strong><small>Writes remain gated by the API configuration.</small></span></div></div></section>
        </>
      )}
    </div>
  )
}
