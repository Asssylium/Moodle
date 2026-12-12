export type DemoRole = 'student' | 'teacher' | 'admin'
export type DemoFeature = 'courses' | 'activities' | 'grades' | 'messages' | 'notifications' | 'files' | 'profile' | 'teaching' | 'administration' | 'providers'

export const demoNav: {feature: DemoFeature; label: string; roles: DemoRole[]}[] = [
  {feature: 'courses', label: 'My courses', roles: ['student', 'teacher', 'admin']},
  {feature: 'activities', label: 'Activities', roles: ['student', 'teacher', 'admin']},
  {feature: 'grades', label: 'Grades', roles: ['student', 'teacher', 'admin']},
  {feature: 'messages', label: 'Messages', roles: ['student', 'teacher']},
  {feature: 'notifications', label: 'Notifications', roles: ['student']},
  {feature: 'files', label: 'Files', roles: ['student', 'teacher', 'admin']},
  {feature: 'profile', label: 'My profile', roles: ['student', 'teacher', 'admin']},
  {feature: 'teaching', label: 'Teaching tools', roles: ['teacher', 'admin']},
  {feature: 'administration', label: 'Administration', roles: ['admin']},
  {feature: 'providers', label: 'AI provider preview', roles: ['admin']},
]

export const demoNavGroups: {label: string; features: DemoFeature[]}[] = [
  {label: 'Learning', features: ['courses', 'activities', 'grades']},
  {label: 'Personal', features: ['messages', 'notifications', 'files', 'profile']},
  {label: 'Manage', features: ['teaching', 'administration', 'providers']},
]
