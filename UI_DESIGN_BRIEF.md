# Moodle Migration App — UI Design Brief for Figma

## Project summary

Design a polished, responsive interface for a staged Moodle-to-React/.NET migration app. The current product supports account login, role-based course access and management, course activities, learning tools, imported Moodle history, and a separate AI-provider administration area.

The existing UI is functional but presents many tools as a long sequence of panels. The redesign should make the product easier to navigate and understand by grouping features into clear destinations, prioritizing courses, and revealing complex management tools only when relevant.

**Product name:** Moodle Migration (working name)  
**Primary users:** Students, teachers, and site administrators  
**Design target:** Desktop-first, fully responsive web application  
**Design principle:** Modern learning platform with a calm, trustworthy academic feel—not a generic database admin dashboard.

## Goals

1. Make it immediately clear where a user is and what they can do next.
2. Give students a direct path to courses, course activities, notifications, files, and account settings.
3. Give teachers a focused course workspace for content, assignments, grading, quizzes, forums, polls, and glossaries.
4. Give administrators a manageable home for courses, users, enrolments, imports, and AI provider configuration.
5. Reduce long-page scrolling by using navigation, tabs, sectioning, and contextual actions.
6. Make loading, empty, error, success, disabled, and confirmation states deliberate and consistent.
7. Preserve security cues around passwords, enrolment keys, imported personal data, and AI credentials.

## Product and behavior constraints

Design the existing product, not a full Moodle replacement. Avoid implying capabilities that are not implemented.

- Roles are **student**, **teacher**, and **administrator**. Access is role- and course-enrolment-dependent.
- Students see courses they are enrolled in; teachers manage courses where they have a teacher enrolment; administrators manage the site.
- Course tools include sections and activities, assignment submissions and grading, quizzes and attempts, forums, choice polls, glossaries, course files, direct messages, and imported history.
- Imported history can include notifications, private files, messages, grades, completions, groups, quiz attempts, and forum discussions.
- The Moodle import is a one-way JSON package flow. It has a 75 MB package limit and reports imported, skipped, and missing records.
- Imported users need an administrator-set temporary password before sign-in. Suspended source accounts remain unable to sign in.
- AI provider management is a separate admin area. It requires a migration administrator key. Provider secrets must never be shown in detail views; blank secret fields preserve existing values.
- Write operations may be disabled. When disabled, clearly explain that changes are unavailable rather than presenting enabled-looking controls.
- Avoid designing push/email notification settings, full Moodle capability management, or unsupported activity types as working features.

## Proposed information architecture

Use a persistent application shell after authentication. Navigation should adapt by role; do not show destinations a user cannot access.

### Shared shell

- **Top bar:** product mark/name, breadcrumb or current page title, current user menu, sign out.
- **Desktop side navigation:** compact, persistent, with clear active state and grouped destinations.
- **Mobile navigation:** collapsible drawer or accessible bottom navigation for the most common student destinations; keep admin tools in the drawer.
- **Main content:** one primary task per page, with a clear title, short context, and one dominant action.
- **Feedback area:** inline success/error messages near the relevant task, plus an optional dismissible global status region for session-level messages.

### Student navigation

- My courses
- Join a course
- Notifications
- My files
- My account

### Teacher navigation

- My courses
- Course workspace (entered from a course)
- My account

Teacher course work should appear in context within the selected course, not as a global page of unrelated forms.

### Administrator navigation

- Dashboard / courses
- Courses and content
- Accounts
- Enrolments
- Moodle import
- Self-enrolment settings
- AI provider settings
- My account

If the page count needs to stay small, related administrator tasks can be grouped under **Manage** with tabs or sub-navigation.

## Key screens and flows

### 1. Sign in

- Centered, focused authentication layout with product identity and a short explanation.
- Email and password fields, show/hide password affordance, clear validation, loading state, and actionable error text.
- Link to first-administrator setup only when appropriate for a new database.
- Do not display database/API configuration or technical stack information on the normal sign-in screen.

### 2. First administrator setup

- Explain that setup is available only for an empty database and happens once.
- Collect migration administrator key, display name, email, and a password (minimum 12 characters).
- Include password guidance and a clear completion/error state.
- Keep the form visually distinct from routine sign-in without making it feel dangerous or confusing.

### 3. Student home / My courses

- Welcome header with a concise next step.
- Course cards or a compact list showing title, enrolment role if useful, summary, and a clear **Open course** action.
- Thoughtful empty state when the user has no courses, with **Join a course** where applicable.
- Avoid inventing course progress, deadlines, grades, or activity completion indicators unless backed by data.

### 4. Course workspace

- Course title and summary at the top, with a clear return path to courses.
- Show course sections in a readable outline or section list. General section should be recognizable.
- Render activities as distinct, scannable items with activity type, title, and relevant action.
- For teachers/admins, use contextual **Edit**, **Delete**, and **Add** actions. Destructive actions require confirmation.
- Organize course tools in tabs, a secondary navigation, or progressively disclosed panels:
  - Content
  - Assignments and submissions
  - Gradebook
  - Quizzes and attempts
  - Forums
  - Choice polls
  - Glossary
  - Files and messages
  - Imported history (only when present)
- On small screens, stack section/activity content and avoid dense multi-column layouts.

### 5. Course content management

- Separate **Create section** and **Add activity** tasks, with course/section context visible.
- Use a clear activity-type selector and reveal only fields relevant to the selected type.
- Support editable section number, name, summary; activity type, title, content or URL.
- Make save/cancel actions explicit. Prevent accidental loss of edits when navigating away if feasible.
- Provide confirmation before deleting a section or activity, including a concise description of what will be removed.

### 6. Assignments and grading

- Assignment list with clear draft/published status where available.
- Student view: instructions, submission form, submission status, and feedback/grade when present.
- Teacher view: assignment creation/editing and a submission review list with grading actions.
- Make grade scale and submission status explicit. Distinguish empty, submitted, and graded states.

### 7. Quizzes, forums, polls, and glossary

- Keep activity-specific interfaces focused and consistent with the course workspace.
- Quiz: settings, questions, attempt state, timer/window information where applicable, submission, and review.
- Forum: discussion list, replies, locked/hidden states, and moderation actions for authorized users.
- Choice poll: options, voting state, and results visibility state.
- Glossary: entry list, approval state, entry creation, and edit/delete actions where authorized.
- Avoid mixing authoring controls into the student-taking experience.

### 8. Accounts and enrolments (administrator)

- Use searchable/filterable tables or lists for accounts and courses; do not place all forms in one large page.
- Account detail/edit surface should cover display name, role, active state, and password reset.
- Explain that role/status updates revoke existing sessions; make this impact visible before saving.
- Enrolment flow should select a course, select a user, choose course role, and confirm the result.
- Prevent accidental self-role changes where the backend disallows them.

### 9. Moodle import

- Wizard-like flow: choose JSON file → confirm import → show progress → review report.
- State the 75 MB limit and sensitive-data warning before file selection.
- Clearly summarize created/imported records, skipped records, unsupported modules, and records missing from the export but preserved.
- Make temporary password setup for imported accounts an explicit follow-up task in the report.
- Use plain language and avoid suggesting that the import is a full Moodle restore or ongoing sync.

### 10. AI provider settings

- Separate admin-only area, with the key-entry gate before provider information is shown.
- Provider list should show name, provider type, enabled/disabled status, and selected state.
- Detail view may show configured field names and action status, but never secret values.
- Make write-disabled state conspicuous, with controls disabled and a short explanation.
- Creating a provider should explain that a new provider is disabled until configured for use.

### 11. Notifications, files, and account

- Notifications: distinguish read/unread, show sender/context/date, provide a clear mark-as-read action.
- Private files: show filename, folder/path, size, and download action.
- Account: display name update and password change with clear session sign-out consequences.
- Use compact lists/cards rather than large blocks of plain text.

## Visual direction

### Mood

Calm, welcoming, credible, and efficient. Use a restrained education/productivity aesthetic: generous whitespace, clear typography, warm-neutral surfaces, and a confident blue accent with a small teal secondary accent. Avoid excessive gradients, oversized decorative elements, dense borders, and a “card for everything” layout.

### Suggested design tokens

These are starting points for the Figma exploration, not fixed implementation requirements.

| Token | Suggested value | Use |
| --- | --- | --- |
| App background | `#F5F7FA` | Main canvas |
| Surface | `#FFFFFF` | Panels, menus, forms |
| Primary text | `#18263A` | Headings and body |
| Secondary text | `#5E6B7E` | Supporting copy |
| Primary | `#3158B8` | Main actions and active navigation |
| Primary hover | `#24469A` | Hover/pressed state |
| Secondary accent | `#16877B` | Positive/learning accent, used sparingly |
| Border | `#DFE5ED` | Dividers and control borders |
| Success | `#18794E` | Successful status |
| Warning | `#936300` | Important caution |
| Error | `#B4232D` | Error/destructive status |

Use semantic color tokens in components. Check text/background combinations for WCAG AA contrast; never rely on color alone to communicate status.

### Typography and layout

- Use a highly readable sans-serif such as Inter, Geist, or the system UI stack.
- Establish a compact type scale: page title, section title, card title, body, supporting text, labels.
- Keep body copy comfortable to read and avoid long lines.
- Suggested desktop shell: 240–260 px navigation rail, flexible content area, maximum content width around 1200 px.
- Use a consistent spacing scale (4/8 px base), 8–12 px control radii, and restrained shadows.
- Prefer tables for dense administration data, cards for courses, and simple rows for notifications/files.

## Shared component inventory

Please include reusable components and variants for:

- App shell, sidebar, mobile navigation, top bar, breadcrumbs, user menu
- Primary/secondary/tertiary/destructive buttons; loading and disabled variants
- Text, password, URL, number, select, checkbox, textarea, file upload
- Field labels, helper text, validation errors, character/size hints
- Course card, section header, activity row, status badge
- Data table/list with empty, loading, and error states
- Tabs/secondary navigation and disclosure/accordion
- Alert, inline feedback, confirmation dialog, toast (if used)
- Import stepper and import report
- Provider list row and secret-field form pattern

## States and interaction requirements

Design these states for every major screen/component:

- Initial loading / skeleton
- Empty state with a useful next action
- Inline validation and server-side error
- Successful save/creation/import
- Disabled/read-only due to permissions or writes being off
- Busy state that prevents duplicate submission
- Confirmation before destructive action
- Long names, long text, and narrow viewport behavior
- Session expired / sign-in required

Use clear action labels (for example **Save changes**, **Create course**, **Mark as read**) rather than vague labels such as **Submit** where possible. Keep unsaved changes and destructive consequences visible.

## Accessibility and responsive requirements

- Target WCAG 2.2 AA.
- Provide visible keyboard focus, logical tab order, semantic headings, and accessible names for icon-only controls.
- Ensure all actions work without hover and do not rely on color alone.
- Maintain readable contrast, scalable text, and adequately sized touch targets (aim for at least 44 × 44 px on touch layouts).
- Support reduced-motion preferences.
- At tablet widths, collapse the navigation without hiding the current location.
- At mobile widths, use a single-column content layout; tables may scroll horizontally or transform into labeled rows.
- Dialogs and drawers must manage focus, support Escape where appropriate, and return focus to the invoking control.

## Suggested Figma file organization

1. **00 — Cover & design principles**
2. **01 — Foundations** (color, type, spacing, elevation, icon treatment)
3. **02 — Components** (base components and states)
4. **03 — App shell & responsive behavior**
5. **04 — Authentication**
6. **05 — Student flows**
7. **06 — Teacher course workspace**
8. **07 — Administrator flows**
9. **08 — AI provider settings**
10. **09 — Prototype flows**

### Priority prototype flows

1. Student signs in → opens a course → opens an activity → returns to course list.
2. Teacher opens a course → edits content → reviews a submission → records a grade.
3. Administrator creates a course → creates/enrols a user.
4. Administrator imports an export → reviews the report → sets an imported account password.
5. Administrator enters the AI settings key → inspects a provider → sees write-disabled behavior.

## Handoff expectations

- Desktop designs at 1440 px and responsive designs around 768 px and 390 px.
- Include at least one complete example for each role and the shared empty/loading/error states.
- Specify component variants, spacing, typography, colors, and interaction behavior.
- Keep labels and data examples realistic but fictional; do not use real credentials, personal information, or production database details.
- Flag any design that assumes new API behavior so it can be reviewed before implementation.
