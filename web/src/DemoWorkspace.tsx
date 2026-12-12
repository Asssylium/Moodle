import {useState, type ReactNode} from 'react'
import {demoActivityCount, demoChoiceOptions, demoCompletion, demoCourses, demoFeedback, demoForumDiscussion, demoGlossaryEntries, demoLearner, demoNotifications, demoQuizAttempt, type DemoActivity} from './demoData'
import DemoFeaturePages from './DemoFeaturePages'
import {demoNav, demoNavGroups, type DemoFeature, type DemoRole} from './demoNavigation'
import DashboardRoundedIcon from '@mui/icons-material/DashboardRounded'
import MenuBookRoundedIcon from '@mui/icons-material/MenuBookRounded'
import ChecklistRoundedIcon from '@mui/icons-material/ChecklistRounded'
import GradeRoundedIcon from '@mui/icons-material/GradeRounded'
import ChatBubbleOutlineRoundedIcon from '@mui/icons-material/ChatBubbleOutlineRounded'
import NotificationsNoneRoundedIcon from '@mui/icons-material/NotificationsNoneRounded'
import FolderOpenRoundedIcon from '@mui/icons-material/FolderOpenRounded'
import PersonOutlineRoundedIcon from '@mui/icons-material/PersonOutlineRounded'
import EditNoteRoundedIcon from '@mui/icons-material/EditNoteRounded'
import AdminPanelSettingsRoundedIcon from '@mui/icons-material/AdminPanelSettingsRounded'
import AutoAwesomeRoundedIcon from '@mui/icons-material/AutoAwesomeRounded'
import ChevronLeftRoundedIcon from '@mui/icons-material/ChevronLeftRounded'
import ChevronRightRoundedIcon from '@mui/icons-material/ChevronRightRounded'
import MenuRoundedIcon from '@mui/icons-material/MenuRounded'
import CloseRoundedIcon from '@mui/icons-material/CloseRounded'
import './DemoWorkspace.css'

type DemoView =
  | {page: 'overview'}
  | {page: 'feature'; feature: DemoFeature}
  | {page: 'course'; courseId: number}
  | {page: 'activity'; courseId: number; activityId: number}

const activityLabels: Record<DemoActivity['type'], string> = {
  page: 'Page',
  assignment: 'Assignment',
  quiz: 'Quiz',
  forum: 'Forum',
  choice: 'Choice',
  glossary: 'Glossary',
}

const navIcons: Record<DemoFeature, ReactNode> = {
  courses: <MenuBookRoundedIcon fontSize="small" />,
  activities: <ChecklistRoundedIcon fontSize="small" />,
  grades: <GradeRoundedIcon fontSize="small" />,
  messages: <ChatBubbleOutlineRoundedIcon fontSize="small" />,
  notifications: <NotificationsNoneRoundedIcon fontSize="small" />,
  files: <FolderOpenRoundedIcon fontSize="small" />,
  profile: <PersonOutlineRoundedIcon fontSize="small" />,
  teaching: <EditNoteRoundedIcon fontSize="small" />,
  administration: <AdminPanelSettingsRoundedIcon fontSize="small" />,
  providers: <AutoAwesomeRoundedIcon fontSize="small" />,
}

export default function DemoWorkspace({onSignIn}: {onSignIn: () => void}) {
  const [view, setView] = useState<DemoView>({page: 'overview'})
  const [role, setRole] = useState<DemoRole>('student')
  const [sidebarOpen, setSidebarOpen] = useState(true)
  const [mobileOpen, setMobileOpen] = useState(false)
  const course = view.page === 'course' || view.page === 'activity'
    ? demoCourses.find((item) => item.id === view.courseId) ?? null
    : null
  const activity = view.page === 'activity'
    ? course?.sections.flatMap((section) => section.activities).find((item) => item.id === view.activityId)
    : null
  const rolePerson = role === 'teacher' ? {name: 'Maya Chen', initials: 'MC'}
    : role === 'admin' ? {name: 'Demo Administrator', initials: 'DA'} : demoLearner
  const visibleNav = demoNav.filter((item) => item.roles.includes(role))

  function changeRole(nextRole: DemoRole) {
    setRole(nextRole)
    setMobileOpen(false)
    setView(nextRole === 'student' ? {page: 'overview'} : {
      page: 'feature', feature: nextRole === 'teacher' ? 'teaching' : 'administration',
    })
  }

  function openCourse(courseId: number) {
    setView({page: 'course', courseId})
    setMobileOpen(false)
  }

  function openActivity(courseId: number, activityId: number) {
    setView({page: 'activity', courseId, activityId})
    setMobileOpen(false)
  }

  function openView(nextView: DemoView) {
    setView(nextView)
    setMobileOpen(false)
  }

  return (
    <main className={`demo-workspace${sidebarOpen ? '' : ' is-collapsed'}${mobileOpen ? ' is-mobile-open' : ''}`} aria-label="Sample learning workspace">
      {mobileOpen && <button className="demo-sidebar-scrim" aria-label="Close navigation" onClick={() => setMobileOpen(false)} />}
      <aside className="demo-sidebar">
        <div className="demo-sidebar-top">
          <span className="demo-sidebar-title">Workspace</span>
          <button className="demo-sidebar-toggle" aria-label={sidebarOpen ? 'Collapse sidebar' : 'Expand sidebar'} aria-expanded={sidebarOpen} aria-controls="demo-navigation" onClick={() => setSidebarOpen((value) => !value)} title={sidebarOpen ? 'Collapse sidebar' : 'Expand sidebar'}>{sidebarOpen ? <ChevronLeftRoundedIcon fontSize="small" /> : <ChevronRightRoundedIcon fontSize="small" />}</button>
          <button className="demo-sidebar-close" aria-label="Close navigation" onClick={() => setMobileOpen(false)}><CloseRoundedIcon fontSize="small" /></button>
        </div>
        <nav id="demo-navigation" aria-label="Sample navigation" className="demo-sidebar-group">
          {demoNavGroups.map((group) => {
            const items = group.features.map((feature) => visibleNav.find((item) => item.feature === feature)).filter((item) => item !== undefined)
            if (group.label === 'Learning' && role === 'student') items.unshift({feature: 'courses', label: 'Overview', roles: ['student']})
            if (!items.length) return null
            return <div className="demo-nav-group" key={group.label}>
              <span className="demo-nav-caption">{group.label}</span>
              {items.map((item) => item.label === 'Overview'
                ? <button key="overview" aria-label="Overview" title="Overview" aria-current={view.page === 'overview' ? 'page' : undefined} className={view.page === 'overview' ? 'demo-nav-link active' : 'demo-nav-link'} onClick={() => openView({page: 'overview'})}><DashboardRoundedIcon fontSize="small" /><span>Overview</span></button>
                : <button key={item.feature} aria-label={item.label} title={item.label} aria-current={view.page === 'feature' && view.feature === item.feature ? 'page' : undefined} className={view.page === 'feature' && view.feature === item.feature ? 'demo-nav-link active' : 'demo-nav-link'} onClick={() => openView({page: 'feature', feature: item.feature})}>{navIcons[item.feature]}<span>{item.label}</span></button>)}
            </div>
          })}
        </nav>
        <div className="demo-sidebar-account"><span className="demo-avatar">{rolePerson.initials}</span><span className="demo-account-copy"><strong>{rolePerson.name}</strong><small>Sample {role}</small></span></div>
      </aside>

      <div className="demo-main">
        <div className="demo-preview-banner" role="status">
          <span><strong>Sample workspace</strong> · Read-only preview with fictional data</span>
          <div className="demo-preview-actions"><button className="demo-mobile-menu-button" aria-label="Open navigation" aria-expanded={mobileOpen} onClick={() => setMobileOpen(true)}><MenuRoundedIcon fontSize="small" /></button><label htmlFor="demo-role">Preview as</label><select id="demo-role" value={role} onChange={(event) => changeRole(event.target.value as DemoRole)}><option value="student">Student</option><option value="teacher">Teacher</option><option value="admin">Administrator</option></select><button onClick={onSignIn}>Sign in to your account <span aria-hidden="true">→</span></button></div>
        </div>

        {view.page === 'overview' && (
          <div className="demo-content">
            <span className="demo-eyebrow">WELCOME TO FORMA</span>
            <h1>Good morning, Alex.</h1>
            <p className="demo-lead">Explore courses and see how your learning is organized.</p>

            <div className="demo-overview-top">
              <section className="demo-hero" aria-labelledby="demo-next-title">
                <div><span className="demo-hero-tag">FEEDBACK READY</span><h2 id="demo-next-title">Your interface critique has feedback</h2><p>Interaction Design · Week 1 · Assignment</p>
                  <button onClick={() => openActivity(demoFeedback.courseId, demoFeedback.activityId)}>Read feedback <span aria-hidden="true">→</span></button>
                </div>
                <div className="demo-hero-art" aria-hidden="true">92</div>
              </section>
              <aside className="demo-overview-snapshot" aria-label="Learning snapshot">
                <h2>Learning snapshot</h2>
                <div><strong>{demoCourses.length}</strong><span>Enrolled courses</span></div>
                <div><strong>{demoCourses.reduce((count, item) => count + demoActivityCount(item), 0)}</strong><span>Activities to explore</span></div>
                <div><strong>1</strong><span>Imported completion</span></div>
              </aside>
            </div>

            <div className="demo-section-heading"><h2>My courses</h2><span>{demoCourses.length} courses</span></div>
            <div className="demo-course-grid">
              {demoCourses.map((item) => (
                <button key={item.id} className={`demo-course-card demo-accent-${item.accent}`} onClick={() => openCourse(item.id)}>
                  <span className="demo-pill">{item.subject}</span>
                  <strong>{item.title}</strong>
                  <span className="demo-course-summary">{item.summary}</span>
                  <span className="demo-course-meta">{item.sections.length} {item.sections.length === 1 ? 'section' : 'sections'} · {demoActivityCount(item)} activities <span aria-hidden="true">→</span></span>
                </button>
              ))}
            </div>

            <div className="demo-overview-bottom">
              <section>
                <div className="demo-section-heading"><h2>Continue learning</h2></div>
                <button className="demo-continue-card" onClick={() => openActivity(101, 301)}>
                  <span className="demo-date-tile">01</span><span><strong>Course guide</strong><small>Interaction Design · Completed page</small></span><span className="demo-complete-tag">Completed</span><span className="demo-inline-link">Open page →</span>
                </button>
              </section>
              <section>
                <div className="demo-section-heading"><h2>Recent updates</h2></div>
                <div className="demo-recent-list">
                  <button onClick={() => openActivity(101, demoQuizAttempt.activityId)}><span className="demo-recent-symbol">Q</span><span><strong>Knowledge check scored {demoQuizAttempt.score}/100</strong><small>Interaction Design · Quiz attempt</small></span><span aria-hidden="true">→</span></button>
                  <button onClick={() => openView({page: 'feature', feature: 'notifications'})}><span className="demo-recent-symbol">N</span><span><strong>{demoNotifications[1].title}</strong><small>Course notification</small></span><span aria-hidden="true">→</span></button>
                </div>
              </section>
            </div>
            <section className="demo-overview-roadmap">
              <div className="demo-section-heading"><h2>Course map</h2><span>Start with a section that interests you</span></div>
              <div className="demo-profile-course-grid">{demoCourses.map((item) => <button key={item.id} onClick={() => openCourse(item.id)}><span className="demo-pill">{item.subject}</span><strong>{item.sections.find((section) => section.number > 0)?.title ?? item.sections[0].title}</strong><small>{item.title} · {demoActivityCount(item)} activities</small></button>)}</div>
            </section>
          </div>
        )}

        {view.page === 'feature' && <DemoFeaturePages feature={view.feature} role={role} onOpenCourse={openCourse} onOpenActivity={openActivity} />}

        {view.page === 'course' && course && (
          <div className="demo-content">
            <button className="demo-breadcrumb" onClick={() => setView({page: 'feature', feature: 'courses'})}>My courses <span aria-hidden="true">/</span> {course.title}</button>
            <h1>{course.title}</h1>
            <p className="demo-lead">{course.summary}</p>
            <section className="demo-course-banner" aria-label="Course overview">
              <span className="demo-hero-tag">COURSE OVERVIEW</span>
              <h2>Learn one activity at a time.</h2>
              <p>{course.sections.length} {course.sections.length === 1 ? 'section' : 'sections'} · {demoActivityCount(course)} activities</p>
            </section>
            <div className="demo-section-heading"><h2>Course content</h2><span>All sections</span></div>
            <div className="demo-course-layout">
              <div className="demo-section-list">
                {course.sections.map((section) => (
                  <section className="demo-section-card" key={section.id} aria-labelledby={`demo-section-${section.id}`}>
                    <span className="demo-pill">{section.number === 0 ? 'GENERAL' : `WEEK ${String(section.number).padStart(2, '0')}`}</span>
                    <h3 id={`demo-section-${section.id}`}>{section.title}</h3>
                    <p>{section.description}</p>
                    <div className="demo-activity-list">
                      {section.activities.map((item) => (
                        <button key={item.id} onClick={() => openActivity(course.id, item.id)}>
                          <span className={`demo-type-tag demo-type-${item.type}`}>{activityLabels[item.type]}</span>
                          <strong>{item.title}</strong>
                          {item.id === demoCompletion.activityId && <span className="demo-row-status">Completed</span>}
                          {item.id === demoFeedback.activityId && <span className="demo-row-status">Feedback ready</span>}
                          <span className="demo-row-arrow" aria-hidden="true">→</span>
                        </button>
                      ))}
                    </div>
                  </section>
                ))}
              </div>
              <aside className="demo-context-card" aria-label="Course at a glance">
                <h3>At a glance</h3>
                <span className="demo-context-label">Preview role</span><span className="demo-pill">{role}</span>
                <div className="demo-context-divider" />
                <span className="demo-context-label">Course structure</span>
                <strong>{demoActivityCount(course)} activities</strong>
                <span className="demo-context-label">Across {course.sections.length} {course.sections.length === 1 ? 'section' : 'sections'}</span>
                {course.id === demoCompletion.courseId && <><div className="demo-context-divider" /><span className="demo-context-label">Imported completion</span><strong>Alex Morgan completed the course guide</strong></>}
              </aside>
            </div>
          </div>
        )}

        {view.page === 'activity' && course && activity && (
          <div className="demo-content">
            <button className="demo-breadcrumb" onClick={() => openCourse(course.id)}>{course.title} <span aria-hidden="true">/</span> {activity.title}</button>
            <h1>{activity.title}</h1>
            <p className="demo-lead">{activityLabels[activity.type]} · {course.title}</p>
            <div className="demo-activity-layout">
              <section className="demo-activity-card">
                <span className={`demo-type-tag demo-type-${activity.type}`}>{activityLabels[activity.type]}</span>
                <h2>About this activity</h2>
                <p>{activity.description}</p>
                {activity.id === demoFeedback.activityId && (
                  <div className="demo-feedback-card"><span className="demo-eyebrow">IMPORTED GRADE HISTORY</span><h3>Feedback from Maya Chen</h3><p>{demoFeedback.comment}</p><strong>{demoFeedback.grade} / 100</strong></div>
                )}
                {activity.id === demoCompletion.activityId && <div className="demo-completed-note">Marked complete in the sample Moodle export.</div>}
                {activity.id === demoQuizAttempt.activityId && <div className="demo-feedback-card"><span className="demo-eyebrow">IMPORTED QUIZ ATTEMPT</span><h3>{demoQuizAttempt.score} / 100 · Finished</h3><p><strong>{demoQuizAttempt.question}</strong></p><p>{demoQuizAttempt.answer}</p></div>}
                {activity.id === demoForumDiscussion.activityId && <div className="demo-feedback-card"><span className="demo-eyebrow">IMPORTED DISCUSSION</span><h3>{demoForumDiscussion.title}</h3>{demoForumDiscussion.posts.map((post) => <p key={post.author}><strong>{post.author}:</strong> {post.body}</p>)}</div>}
                {activity.type === 'choice' && <div className="demo-feedback-card"><span className="demo-eyebrow">ILLUSTRATIVE POLL OPTIONS</span><h3>Choose a studio focus</h3><ul className="demo-option-list">{demoChoiceOptions.map((option) => <li key={option}>{option}</li>)}</ul></div>}
                {activity.type === 'glossary' && <div className="demo-feedback-card"><span className="demo-eyebrow">ILLUSTRATIVE GLOSSARY ENTRIES</span><h3>Shared terms</h3>{demoGlossaryEntries.map((entry) => <p key={entry.term}><strong>{entry.term}:</strong> {entry.definition}</p>)}</div>}
              </section>
              <aside className="demo-context-card"><h3>Preview only</h3><p>Sign in to access live course activities, submit work, or see your own grades.</p><button className="demo-sign-in-link" onClick={onSignIn}>Sign in to continue →</button></aside>
            </div>
          </div>
        )}
      </div>
    </main>
  )
}
