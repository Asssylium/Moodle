import {useEffect, useRef, useState} from 'react'
import './DemoWorkspace.css'

const glyphs = {
  home: 'm3 10 9-7 9 7v10H3z M9 20v-7h6v7',
  book: 'M3 5h5a4 4 0 0 1 4 4v12a4 4 0 0 0-4-4H3z M21 5h-5a4 4 0 0 0-4 4v12a4 4 0 0 1 4-4h5z',
  grid: 'M3 3h7v7H3z M14 3h7v7h-7z M3 14h7v7H3z M14 14h7v7h-7z',
  bell: 'M18 8a6 6 0 0 0-12 0c0 7-3 7-3 9h18c0-2-3-2-3-9 M10 21h4',
  folder: 'M3 6h7l2 2h9v12H3z',
  person: 'M16 7a4 4 0 1 1-8 0 4 4 0 0 1 8 0z M4 21v-2a5 5 0 0 1 5-5h6a5 5 0 0 1 5 5v2',
  users: 'M15 7a4 4 0 1 1-8 0 4 4 0 0 1 8 0z M3 21v-2a5 5 0 0 1 5-5h6a5 5 0 0 1 5 5v2 M18 3a4 4 0 0 1 0 8 M22 21v-2a5 5 0 0 0-2-4',
  upload: 'M12 17V3m-5 5 5-5 5 5 M4 16v5h16v-5',
  sparkle: 'M12 2c0 6 4 10 10 10-6 0-10 4-10 10 0-6-4-10-10-10 6 0 10-4 10-10z',
  search: 'M16 10a6 6 0 1 1-12 0 6 6 0 0 1 12 0z M15 15l5 5',
  arrow: 'M4 12h15m-6-6 6 6-6 6',
  back: 'M20 12H5m6-6-6 6 6 6',
  calendar: 'M3 6h18v15H3z M3 10h18 M8 3v5m8-5v5',
  check: 'm5 12 4 4L19 6',
  clock: 'M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0z M12 7v5l3 2',
  file: 'M5 3h9l5 5v13H5z M14 3v6h5 M8 13h8m-8 4h8',
  logout: 'M12 4H4v16h8 M10 12h11m-4-4 4 4-4 4',
  menu: 'M4 6h16M4 12h16M4 18h16',
} as const
type Glyph = keyof typeof glyphs
function Icon({name, size = 20}: {name: Glyph; size?: number}) {
  return <svg aria-hidden="true" width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.65" strokeLinecap="round" strokeLinejoin="round"><path d={glyphs[name]} /></svg>
}

const courses = [
  {id: 'DS', title: 'Design Foundations', code: 'DES 101', teacher: 'Maya Chen', subject: 'Design', color: 'lavender', lessons: 8, description: 'Explore visual hierarchy, typography, and the principles behind clear, expressive design.'},
  {id: 'PS', title: 'Introduction to Psychology', code: 'PSY 110', teacher: 'Jordan Lee', subject: 'Social science', color: 'mint', lessons: 6, description: 'Build an understanding of perception, memory, and how people think and learn.'},
  {id: 'CW', title: 'Creative Writing Studio', code: 'WRI 201', teacher: 'Sam Rivera', subject: 'Writing', color: 'peach', lessons: 5, description: 'Experiment with voice, structure, and revision in a supportive writing workshop.'},
  {id: 'DT', title: 'Data Literacy', code: 'DAT 104', teacher: 'Maya Chen', subject: 'Technology', color: 'sky', lessons: 7, description: 'Learn to read, interpret, and communicate data with confidence.'},
]
type Course = typeof courses[number]
const initialJoined = ['DS', 'PS', 'CW']
const notices = [
  {title: 'Week 3 materials are ready', course: 'Design Foundations', description: 'Start with the visual hierarchy reading before the next studio session.'},
  {title: 'A new discussion is open', course: 'Introduction to Psychology', description: 'Share an example of selective attention from your everyday life.'},
  {title: 'Workshop notes are available', course: 'Creative Writing Studio', description: 'Review the feedback prompts before the next peer workshop.'},
]
const deadlines = [
  {id: 'DS', title: 'Visual hierarchy exercise', days: 1, icon: 'file'},
  {id: 'PS', title: 'Memory and learning quiz', days: 3, icon: 'check'},
  {id: 'CW', title: 'Peer feedback workshop', days: 6, icon: 'users'},
] as const
const roleLabels = {student: 'Student', teacher: 'Teacher', admin: 'Administrator'}
type Role = keyof typeof roleLabels
type Page = 'Overview' | 'My courses' | 'Course catalog' | 'Notifications' | 'My files' | 'My account' | 'Accounts' | 'Enrolments' | 'Moodle import' | 'AI providers'
const learning: [Page, Glyph][] = [['Overview', 'home'], ['My courses', 'book'], ['Course catalog', 'grid']]
const personal: [Page, Glyph][] = [['Notifications', 'bell'], ['My files', 'folder'], ['My account', 'person']]
const admin: [Page, Glyph][] = [['Accounts', 'users'], ['Enrolments', 'book'], ['Moodle import', 'upload'], ['AI providers', 'sparkle']]
const courseTabs = ['Content', 'Assignments', 'Gradebook', 'Quizzes', 'Forums', 'Polls', 'Glossary', 'Files & messages', 'Imported history'] as const
type CourseTab = typeof courseTabs[number]
const courseTools: Record<Exclude<CourseTab, 'Files & messages'>, [string, string][]> = {
  Content: [['Welcome to the course', 'Review the course outline and make a note of the topics you want to explore.'], ['Learning materials', 'Review the core concepts, then apply them in the practice activity.']],
  Assignments: [['Practice exercise', 'Choose an example from the course materials and explain how it illustrates a core concept.']],
  Gradebook: [['Practice exercise', 'No grade has been recorded in this sample.']],
  Quizzes: [['Knowledge check', 'Review what you learned before moving on to the next topic.']],
  Forums: [['Introduce yourself', 'Share what brought you to this course and one thing you hope to learn.']],
  Polls: [['Which topic should we revisit?', 'Sample choices: core concepts, practical examples, or review strategies.']],
  Glossary: [['Core concept', 'A foundational idea that helps explain the rest of the course material.']],
  'Imported history': [['Course orientation', 'Example Moodle record: orientation marked complete.']],
}
const providerSamples = [
  {name: 'OpenAI · Classroom', type: 'OpenAI', status: 'Enabled', fields: ['API key', 'Organization ID', 'Model']},
  {name: 'Azure AI · Sandbox', type: 'Azure AI', status: 'Disabled', fields: ['Endpoint', 'Deployment name', 'API key']},
]
const dateAfter = (days: number) => {
  const date = new Date()
  date.setDate(date.getDate() + days)
  return date
}

function HeroArt() {
  return <svg aria-hidden="true" viewBox="0 0 470 272" fill="none">
    <defs><pattern id="hero-dots" width="13" height="13" patternUnits="userSpaceOnUse"><circle cx="2" cy="2" r="1" fill="#aebcf3" opacity=".5" /></pattern></defs>
    <circle cx="302" cy="134" r="154" fill="#445ba2" opacity=".32" />
    <circle cx="302" cy="134" r="120" stroke="#95a7e5" opacity=".35" />
    <circle cx="302" cy="134" r="89" stroke="#95a7e5" opacity=".35" />
    <path d="M60 95H144V174H60zM391 178h72v70h-72z" fill="url(#hero-dots)" />
    <path d="M146 205c100-88 168-111 282-101" stroke="#a7b9f8" strokeDasharray="4 7" />
    <g transform="rotate(-12 278 142)">
      <path d="M278 93c-37-31-85-42-129-26v104c47-12 92 0 129 27 37-27 82-39 129-27V67c-44-16-92-5-129 26Z" fill="#17295b" stroke="#b3c4ff" strokeWidth="2" />
      <path d="M278 86c-37-31-80-39-122-28v105c42-10 85 0 122 30V86Z" fill="#f5efff" />
      <path d="M278 86c37-31 80-39 122-28v105c-42-10-85 0-122 30V86Z" fill="#cbd7ff" />
      <path d="M174 85c26-3 58 5 83 19m-83 0c26-3 58 5 83 19m-83 0c26-3 58 5 83 19M299 104c25-14 57-22 83-19m-83 37c25-14 57-22 83-19" stroke="#7789bd" strokeWidth="2" strokeLinecap="round" />
      <path d="M341 63v50l13-13 13 6V58z" fill="#6982df" />
    </g>
    <path d="M177 29c0 14 8 22 22 22-14 0-22 8-22 22 0-14-8-22-22-22 14 0 22-8 22-22Z" fill="#eddfad" />
    <path d="M413 156c0 9 5 14 14 14-9 0-14 5-14 14 0-9-5-14-14-14 9 0 14-5 14-14Z" fill="#dbe3ff" />
    <circle cx="376" cy="37" r="5" fill="#bed1ff" /><circle cx="153" cy="195" r="5" fill="#eddfad" />
  </svg>
}

function CourseCover({course}: {course: Course}) {
  return <div className={`forma-cover ${course.color}`}>
    <span>{course.code}</span>
    <svg aria-hidden="true" viewBox="0 0 300 118" preserveAspectRatio="xMidYMid slice">
      <g fill="none" stroke="currentColor" opacity=".35"><circle cx="227" cy="65" r="72" /><circle cx="227" cy="65" r="58" /><circle cx="227" cy="65" r="44" /><path d="M112 89h168M112 105h168M165 0v118M266 0v118" strokeDasharray="3 5" /></g>
      {course.color === 'lavender' ? <g transform="rotate(-11 215 62)"><rect x="158" y="30" width="62" height="62" rx="8" fill="#6556ae" /><circle cx="230" cy="63" r="36" fill="#a490df" /><path d="m251 26 36 67h-72z" fill="#ece5ff" /></g> :
        course.color === 'mint' ? <g fill="none" strokeWidth="13"><circle cx="200" cy="61" r="34" stroke="#397d70" /><circle cx="240" cy="61" r="34" stroke="#6fa696" /><circle cx="220" cy="43" r="34" stroke="#e8f6e9" /></g> :
        <g transform="rotate(-13 220 60)"><rect x="188" y="21" width="63" height="82" rx="7" fill="currentColor" opacity=".55" /><rect x="203" y="16" width="62" height="81" rx="7" fill="#fff" opacity=".7" /><path d="M215 39h38m-38 13h32m-32 13h38m-38 13h23" stroke="currentColor" strokeWidth="2" /></g>}
    </svg>
  </div>
}

export default function DemoWorkspace({onSignIn}: {onSignIn: () => void}) {
  const [page, setPage] = useState<Page>('Overview')
  const [role, setRole] = useState<Role>('student')
  const [joined, setJoined] = useState(initialJoined)
  const [course, setCourse] = useState<Course | null>(null)
  const [tab, setTab] = useState<CourseTab>('Content')
  const [query, setQuery] = useState('')
  const [read, setRead] = useState<number[]>([])
  const [name, setName] = useState('Alex Morgan')
  const [draft, setDraft] = useState(name)
  const [feedback, setFeedback] = useState('')
  const [menu, setMenu] = useState(false)
  const [provider, setProvider] = useState(0)
  const titleRef = useRef<HTMLHeadingElement>(null)
  const shouldFocus = useRef(false)
  const myCourses = courses.filter(item => role === 'admin' || (role === 'teacher' ? item.teacher === 'Maya Chen' : joined.includes(item.id)))
  const assignments = deadlines.filter(item => myCourses.some(enrolled => enrolled.id === item.id))
  const unread = notices.length - read.length
  const firstName = name.split(' ')[0]
  const initials = name.split(' ').slice(0, 2).map(word => word[0]).join('')
  const heading = course?.title ?? page

  useEffect(() => {
    if (shouldFocus.current) titleRef.current?.focus()
  }, [heading])

  function go(next: Page) {
    shouldFocus.current = true
    setPage(next); setCourse(null); setQuery(''); setMenu(false); setFeedback('')
    setDraft(name)
    window.scrollTo(0, 0)
  }
  function open(item: Course, nextTab: CourseTab = 'Content') {
    shouldFocus.current = true
    setPage('My courses'); setCourse(item); setTab(nextTab); setFeedback('')
    window.scrollTo(0, 0)
  }
  function nav(items: [Page, Glyph][]) {
    return items.map(([label, icon]) => <button type="button" key={label} aria-current={page === label ? 'page' : undefined} onClick={() => go(label)}>
      <Icon name={icon} />{label}{label === 'Notifications' && unread > 0 && <span className="forma-nav-count">{unread}</span>}
    </button>)
  }
  function cards(items: Course[], catalog = false) {
    const filtered = items.filter(item => `${item.title} ${item.code} ${item.teacher} ${item.subject}`.toLowerCase().includes(query.trim().toLowerCase()))
    return filtered.length ? <div className="forma-cards">{filtered.map(item =>
      <article className="forma-card" key={item.id}>
        <CourseCover course={item} />
        <div className="forma-card-body">
          <p className="forma-kicker">{item.subject}</p>
          <h3>{item.title}</h3>
          <p>{catalog ? item.description : item.teacher}</p>
          <div className="forma-card-footer">
            <span><Icon name="book" size={16} />{item.lessons} sample lessons</span>
            {catalog && role === 'student' && !joined.includes(item.id) ?
              <button className="forma-text-button" onClick={() => setJoined(current => [...current, item.id])}>Join demo course <Icon name="arrow" size={17} /></button> :
              <button className="forma-text-button" onClick={() => open(item)} aria-label={`Open ${item.title}`}>Open <Icon name="arrow" size={17} /></button>}
          </div>
        </div>
      </article>)}</div> : <div className="forma-surface"><p>No courses match your search.</p><button className="forma-text-button" onClick={() => setQuery('')}>Clear search</button></div>
  }

  return <div className="forma">
    <a className="forma-skip" href="#forma-main">Skip to content</a>
    <aside className={`forma-sidebar${menu ? ' is-open' : ''}`} id="forma-sidebar">
      <button className="forma-brand" onClick={() => go('Overview')} aria-label="Forma overview"><span><Icon name="book" size={23} /></span><strong>Forma<span>.</span></strong></button>
      <div className="forma-workspace"><span className="forma-workspace-glyph">F</span><span><strong>Learning workspace</strong><small>Campus demo</small></span></div>
      <nav aria-label="Workspace">
        <p>Learning</p>{nav(learning)}
        <p>Personal</p>{nav(personal)}
        {role === 'admin' && <><p>Administration</p>{nav(admin)}</>}
      </nav>
      <div className="forma-sidebar-end"><label htmlFor="forma-role">Preview as</label><select id="forma-role" value={role} onChange={event => {setRole(event.target.value as Role); go('Overview')}}>
        {Object.entries(roleLabels).map(([value, label]) => <option value={value} key={value}>{label}</option>)}
      </select><button onClick={onSignIn}><Icon name="logout" /> Live sign-in</button></div>
    </aside>
    <div className="forma-work">
      <div className="forma-top">
        <div className="forma-crumb"><button className="forma-icon forma-menu" aria-label={menu ? 'Close navigation' : 'Open navigation'} aria-controls="forma-sidebar" aria-expanded={menu} onClick={() => setMenu(!menu)}><Icon name="menu" /></button><span>Workspace</span><span aria-hidden="true">/</span><strong>{course ? 'Course workspace' : page}</strong></div>
        <div className="forma-top-actions"><span className="forma-demo-tag"><span /> Demo mode</span><button className="forma-icon forma-bell" aria-label={`Notifications: ${unread} unread`} onClick={() => go('Notifications')}><Icon name="bell" />{unread > 0 && <i />}</button>
          <button className="forma-avatar" aria-label="My account" onClick={() => go('My account')}>{initials}</button>
        </div>
      </div>
      <main className="forma-main" id="forma-main" tabIndex={-1}>
        <div className="forma-page-heading">
          {course ? <button className="forma-text-button" onClick={() => go('My courses')}><Icon name="back" size={17} /> My courses</button> : <p className="forma-kicker">{page === 'Overview' ? 'Your learning space' : 'Forma workspace'}</p>}
          <h1 tabIndex={-1} ref={titleRef}>{heading}</h1>
          <p>{course?.description ?? (page === 'Overview' ? 'Pick up where you left off and see what’s coming next.' : 'Explore this page with sample data. Nothing here touches your live account.')}</p>
        </div>
        {course ? <>
          <nav className="forma-tabs" aria-label="Course tools">{courseTabs.map(item => <button type="button" aria-pressed={tab === item} key={item} onClick={() => setTab(item)}>{item}</button>)}</nav>
          <section className="forma-surface"><h2>{tab}</h2>
            {(tab === 'Files & messages' ? [['Course notes', 'Example resource from the course orientation.'], ['Instructor message', 'Welcome to the course! Start by reviewing the orientation materials.']] : courseTools[tab]).map(([label, detail]) =>
              <details className="forma-detail" key={label}><summary>{label}</summary><p>{detail}</p></details>)}
            {role !== 'student' && <p className="forma-footnote">Authoring and grading require the live workspace.</p>}
          </section>
        </> : page === 'Overview' ? <>
          <section className="forma-hero"><div className="forma-hero-copy"><p className="forma-kicker"><Icon name="sparkle" size={15} /> Learn at your pace</p><h2>Welcome back, {firstName}.</h2><p>Your courses, activities, and next steps are all right here.</p><button onClick={() => go('My courses')}>View my courses <Icon name="arrow" size={18} /></button></div><HeroArt /></section>
          <div className="forma-metrics">
            {([{label: 'My courses', value: myCourses.length, icon: 'book', tone: 'lavender', next: 'My courses'}, {label: 'Upcoming activities', value: assignments.length, icon: 'calendar', tone: 'mint', next: null}, {label: 'Unread notifications', value: unread, icon: 'bell', tone: 'peach', next: 'Notifications'}] as const).map(metric =>
              <button key={metric.label} className="forma-metric" onClick={() => metric.next ? go(metric.next) : document.getElementById('forma-upcoming')?.focus()}><span className={`forma-tile ${metric.tone}`}><Icon name={metric.icon} /></span><span><strong>{metric.value}</strong><small>{metric.label}</small></span><Icon name="arrow" size={16} /></button>)}
          </div>
          <div className="forma-overview">
            <section><div className="forma-section-head"><div><h2>My courses</h2><p>Jump back into your learning.</p></div><button className="forma-text-button" onClick={() => go('My courses')}>View all <Icon name="arrow" size={16} /></button></div>{cards(myCourses.slice(0, 2))}</section>
            <section id="forma-upcoming" tabIndex={-1}><div className="forma-section-head"><div><h2>Coming up</h2><p>Sample activity deadlines</p></div></div>
              <div className="forma-surface forma-agenda">{assignments.map(item => {
                const due = dateAfter(item.days), target = courses.find(entry => entry.id === item.id)!
                return <button key={item.id} onClick={() => open(target, item.icon === 'check' ? 'Quizzes' : item.icon === 'users' ? 'Forums' : 'Assignments')}>
                  <span className="forma-date"><small>{due.toLocaleDateString(undefined, {month: 'short'})}</small><strong>{due.getDate()}</strong></span>
                  <span><strong>{item.title}</strong><small>{target.title}</small></span><Icon name="arrow" size={16} />
                </button>
              })}{!assignments.length && <p>No upcoming activities.</p>}</div>
            </section>
          </div>
        </> : page === 'My courses' || page === 'Course catalog' ? <>
          <label className="forma-search"><Icon name="search" /><input type="search" value={query} onChange={event => setQuery(event.target.value)} aria-label="Search courses" placeholder="Search by course, instructor, or subject" /></label>
          {cards(page === 'My courses' ? myCourses : courses, page === 'Course catalog')}
        </> : page === 'Notifications' ? <section className="forma-surface">
          <div className="forma-section-head"><h2>Inbox <span className="forma-count">{unread} unread</span></h2><button className="forma-text-button" disabled={!unread} onClick={() => setRead(notices.map((_, i) => i))}>Mark all read</button></div>
          {notices.map((item, i) => <article className="forma-row" key={item.title}><span className="forma-tile lavender"><Icon name="bell" /></span><div><strong>{item.title}</strong><p>{item.course} · {item.description}</p></div>{read.includes(i) ? <span className="forma-subtle">Read</span> : <button className="forma-text-button" onClick={() => setRead(current => [...current, i])}>Mark as read</button>}</article>)}
        </section> : page === 'My files' ? <section className="forma-surface"><h2>Private files</h2>
          {['Study notes', 'Workshop checklist'].map(item => <div className="forma-row" key={item}><span className="forma-tile lavender"><Icon name="file" /></span><div><strong>{item}.txt</strong><p>Personal folder · Sample text file</p></div><a className="forma-text-button" href={`data:text/plain,${encodeURIComponent(`${item}\n\nThis is an example file from the Forma demo workspace.`)}`} download={`${item.toLowerCase().replaceAll(' ', '-')}.txt`}>Download</a></div>)}
        </section> : page === 'My account' ? <section className="forma-surface"><h2>Profile settings</h2>
          <form className="forma-form" onSubmit={event => {event.preventDefault(); if (draft.trim()) {setName(draft.trim()); setFeedback('Demo profile updated for this session.')}}}>
            <label htmlFor="forma-name">Display name</label><input id="forma-name" required maxLength={60} value={draft} onChange={event => setDraft(event.target.value)} />
            <label htmlFor="forma-email">Email</label><input id="forma-email" readOnly value="alex@example.invalid" />
            <button className="forma-primary" disabled={!draft.trim() || draft.trim() === name}>Save display name</button><p role="status">{feedback}</p>
          </form>
        </section> : page === 'AI providers' ? <div className="forma-provider-grid"><section className="forma-surface"><h2>Example providers</h2>
          {providerSamples.map((item, i) => <button className="forma-provider" key={item.name} aria-pressed={provider === i} onClick={() => setProvider(i)}><Icon name="sparkle" /> <strong>{item.name}</strong> <span>{item.status}</span></button>)}
        </section><section className="forma-surface"><h2>{providerSamples[provider].name}</h2><p>{providerSamples[provider].type} · Sample configuration</p><ul>{providerSamples[provider].fields.map(field => <li key={field}>{field}</li>)}</ul><p className="forma-footnote">No credentials are stored in this demo. Live configuration remains protected by the administrator key.</p></section></div>
        : page === 'Moodle import' ? <section className="forma-surface"><h2>Import a Moodle export</h2><p>The live workflow accepts a Moodle JSON export up to 75 MB. Export packages can contain sensitive account and course data; do not upload them in a demo.</p><ol className="forma-steps"><li>Choose a JSON export</li><li>Review and confirm the import</li><li>Review the result and set temporary passwords for imported accounts</li></ol></section>
        : <section className="forma-surface"><h2>{page === 'Accounts' ? 'Example accounts' : 'Course enrolments'}</h2>
          {(page === 'Accounts' ? [['Alex Morgan', 'Student'], ['Maya Chen', 'Teacher'], ['Taylor Quinn', 'Administrator']] : courses.map(item => [item.title, item.teacher])).map(([label, detail]) =>
            <div className="forma-row" key={label}><span className="forma-tile lavender"><Icon name={page === 'Accounts' ? 'person' : 'book'} /></span><div><strong>{label}</strong><p>{detail}</p></div></div>)}
          <p className="forma-footnote">Sample records only. Changes to real accounts and enrolments require live sign-in.</p>
        </section>}
        <footer className="forma-footer">Forma learning workspace <span>Sample data · Changes reset on refresh</span></footer>
      </main>
    </div>
  </div>
}
