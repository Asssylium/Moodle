export type DemoActivity = {
  id: number
  type: 'page' | 'assignment' | 'quiz' | 'forum' | 'choice' | 'glossary'
  title: string
  description: string
}

export type DemoSection = {
  id: number
  number: number
  title: string
  description: string
  activities: DemoActivity[]
}

export type DemoCourse = {
  id: number
  title: string
  summary: string
  subject: string
  accent: string
  image: string
  instructor: string
  sections: DemoSection[]
}

// A small, public-facing subset of db/sample-moodle-export.json. It never enters
// the authenticated LMS state and makes no API writes.
export const demoLearner = {name: 'Alex Morgan', initials: 'AM'} as const

export const demoCourses: DemoCourse[] = [
  {
    id: 101,
    title: 'Interaction Design',
    summary: 'Turn user observations into clearer, more accessible digital products.',
    subject: 'Design',
    accent: 'green',
    image: '/demo/interaction-design.jpg',
    instructor: 'Maya Chen',
    sections: [
      {
        id: 201,
        number: 0,
        title: 'Start here',
        description: 'Get oriented before the first studio session.',
        activities: [
          {id: 301, type: 'page', title: 'Course guide', description: 'Each studio includes a reading, an exercise, and peer critique.'},
        ],
      },
      {
        id: 202,
        number: 1,
        title: 'Interface hierarchy',
        description: 'Use typography, spacing, and contrast to guide attention.',
        activities: [
          {id: 302, type: 'assignment', title: 'Interface critique', description: 'Describe three hierarchy choices and propose an accessible improvement.'},
          {id: 303, type: 'quiz', title: 'Hierarchy knowledge check', description: 'Review visual emphasis and reading order.'},
          {id: 304, type: 'forum', title: 'Studio discussion', description: 'Share an example of a clear interface.'},
        ],
      },
      {
        id: 203,
        number: 2,
        title: 'Research synthesis',
        description: 'Turn observations into actionable design decisions.',
        activities: [
          {id: 305, type: 'choice', title: 'Choose a studio focus', description: 'Select an area to focus on next.'},
          {id: 306, type: 'glossary', title: 'Research glossary', description: 'Collect shared definitions from the readings.'},
        ],
      },
    ],
  },
  {
    id: 102,
    title: 'Data Literacy',
    summary: 'Read charts, spot misleading comparisons, and explain findings with confidence.',
    subject: 'Data',
    accent: 'blue',
    image: '/demo/data-literacy.jpg',
    instructor: 'Maya Chen',
    sections: [
      {
        id: 204,
        number: 1,
        title: 'Reading charts',
        description: 'Identify the question, axis, and units before interpreting a chart.',
        activities: [
          {id: 307, type: 'page', title: 'How to read a chart', description: 'Start with the title, axes, and units.'},
          {id: 308, type: 'assignment', title: 'Chart annotation', description: 'Annotate a chart and explain its main finding.'},
        ],
      },
    ],
  },
  {
    id: 103,
    title: 'Writing for the Web',
    summary: 'Use plain language and clear structure to make online content easier to scan.',
    subject: 'Writing',
    accent: 'clay',
    image: '/demo/writing-for-the-web.jpg',
    instructor: 'Maya Chen',
    sections: [
      {
        id: 205,
        number: 1,
        title: 'Plain language',
        description: 'Rewrite headings and actions so readers can find what they need.',
        activities: [
          {id: 309, type: 'page', title: 'Plain-language checklist', description: 'Lead with the action and use familiar terms.'},
          {id: 310, type: 'forum', title: 'Rewrite and discuss', description: 'Post a before-and-after example for feedback.'},
        ],
      },
    ],
  },
]

export const demoCompletion = {courseId: 101, activityId: 301, learnerName: demoLearner.name} as const
export const demoFeedback = {
  courseId: 101,
  activityId: 302,
  grade: 92,
  comment: 'Clear examples. Add a note about keyboard focus in your next critique.',
} as const

export const demoUsers = [
  {id: 11, name: 'Maya Chen', email: 'maya.chen@forma.example.invalid', role: 'Teacher'},
  {id: 12, name: 'Alex Morgan', email: 'alex.morgan@forma.example.invalid', role: 'Student'},
  {id: 13, name: 'Jordan Lee', email: 'jordan.lee@forma.example.invalid', role: 'Student'},
] as const

export const demoEnrolmentCount = 7

export const demoNotifications = [
  {id: 801, title: 'Interface critique feedback is ready', body: 'Open the imported grade history in Interaction Design to read your feedback.', course: 'Interaction Design', unread: true},
  {id: 802, title: 'Week 2 materials are available', body: 'Review the research synthesis section before the next studio.', course: 'Interaction Design', unread: false},
] as const

export const demoMessages = [
  {id: 701, sender: 'Maya Chen', subject: 'Interface critique feedback', body: 'Your feedback is ready. Bring one example to the next studio.', course: 'Interaction Design'},
] as const

export const demoFiles = [
  {id: 901, name: 'studio-checklist.txt', location: 'Interaction Design · Course files', kind: 'Text document', preview: 'Bring one example for peer critique.'},
  {id: 902, name: 'studio-notes.txt', location: 'My private files', kind: 'Text document', preview: 'Review the course guide before studio.'},
] as const

export const demoQuizAttempt = {
  activityId: 303,
  title: 'Hierarchy knowledge check',
  score: 100,
  question: 'What should guide the visual hierarchy?',
  answer: 'The reader’s most important task.',
} as const

export const demoForumDiscussion = {
  activityId: 304,
  title: 'Share a clear interface',
  posts: [
    {author: 'Maya Chen', body: 'Which visual cue helped you decide what to do first?'},
    {author: 'Alex Morgan', body: 'A single prominent action made the next step clear.'},
  ],
} as const

// These two activities are in the sample course; their entries illustrate the
// authoring states because the import example contains no poll or glossary rows.
export const demoChoiceOptions = ['Accessibility review', 'Research synthesis', 'Visual systems'] as const
export const demoGlossaryEntries = [
  {term: 'Visual hierarchy', definition: 'The order in which a design guides attention through its content.'},
  {term: 'Research synthesis', definition: 'Combining observations into patterns that inform decisions.'},
] as const

export const demoProviders = [
  {name: 'OpenAI', type: 'AI provider', status: 'Not configured'},
  {name: 'Azure OpenAI', type: 'AI provider', status: 'Not configured'},
] as const

export function demoActivityCount(course: DemoCourse): number {
  return course.sections.reduce((count, section) => count + section.activities.length, 0)
}
