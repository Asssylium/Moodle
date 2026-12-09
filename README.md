# Moodle to React and .NET migration

This repository starts a **staged replacement** of the Moodle PHP application. It is not a completed conversion. The original PHP application remains functional in its own repository while features are ported and checked against existing data.

## First vertical slice: AI provider configuration

- `api/` is an ASP.NET Core 10 API for AI provider configuration. It can read an existing Moodle `ai_providers` table or the new SQL Server schema below.
- `web/` is a React + TypeScript UI for browsing providers, creating instances of built-in provider types, and updating names and supported configuration fields.
- The new core LMS slice has SQL Server users, password-based login, expiring bearer sessions, administrator/teacher/student roles, courses, and course enrolments. It is a new implementation, not Moodle feature parity.
- Courses can now contain ordered sections and plain-text pages. Administrators and enrolled teachers can create sections/pages and publish pages; enrolled students see published pages only.
- Enrolled teachers can create and publish text assignments, review student submissions, and enter 0–100 grades with feedback. Enrolled students can submit until the optional UTC due date and see their own grades; graded submissions cannot be changed.
- A basic gradebook shows published assignment and quiz scores with separate, clearly labelled averages of graded/attempted work (missing work is excluded). Teachers see enrolled students; students see only their own row.
- Course authors can upload files up to 10 MB as drafts or published resources. Enrolled students can list and download published files only. Downloads are forced as attachments with a non-executable content type. File bytes currently live in SQL Server.
- Course authors can create single-answer multiple-choice quizzes with 2–6 options per question, publish them, and assign points. Enrolled students get one attempt and an immediate score; correct-choice flags are not returned to students.
- Account management now includes profile and password changes, administrator role/status changes and password resets, session revocation, and a last-active-administrator guard. Course capabilities are exposed by role and enrolment. Besides manual enrolment, administrators can enable key-protected student self-enrolment; keys are hashed and attempts are rate limited.
- The API never returns provider credential values. Blank secret fields on update preserve the existing values. Unknown configuration keys are preserved.
- Writes require an explicit opt-in and should only be used against a test database until identity, capability checks, and plugin parity are complete.
- Moodle's `public/ai/configure.php` remains the production edit flow until provider-specific forms, permissions, and action settings are fully ported and verified.

### Local setup

For an existing Moodle installation, start with a read-only account and a non-production copy of its database. For a new installation, follow the SQL Server setup below. Set these environment variables for the API:

| Variable | Meaning |
| --- | --- |
| `Migration__AdminApiKey` | Temporary migration-only administrator key; required for every `/api/ai` request. |
| `ConnectionStrings__Moodle` | Connection string to the existing Moodle database. |
| `Moodle__DatabaseProvider` | Defaults to `sqlserver` for this project; `mysql`, `mariadb`, and `postgresql` are also supported. |
| `Moodle__TablePrefix` | Existing Moodle table prefix (defaults to `mdl_`). |
| `Migration__EnableWrites` | `true` to enable provider create/update on the test database; defaults to `false`. |
| `Migration__FreshInstall` | `true` only for a new database with no Moodle plugins or data. Defaults to `false`. |

Run `dotnet run --project api --launch-profile http` from the repository root. In another terminal, run `npm install` and `npm run dev` from `web`. The Vite dev server proxies `/api` to `http://localhost:5080`.

For SQL Server, point `ConnectionStrings__Moodle` at a **non-production copy** of your Moodle database. An Integrated Security connection string can use the form `Server=localhost\SQLEXPRESS;Database=<test database>;Integrated Security=True;Encrypt=True;TrustServerCertificate=True`. Change the server and certificate options for your environment. Keep the connection string outside source control.

### New SQL Server database (no existing Moodle data)

For a fresh installation, create a development database such as `MoodleReactDev`, then run [the AI schema](db/001_ai_provider_configuration.sql), [the core LMS schema](db/002_core_lms.sql), [the course content schema](db/003_course_content.sql), [the assignment schema](db/004_assignments.sql), [the course file schema](db/005_course_files.sql), [the quiz schema](db/006_quizzes.sql), and [the account/enrolment schema](db/007_accounts_and_enrolment.sql), in that order, against that database. These scripts are idempotent. Set `Migration__FreshInstall=true` so built-in provider configuration does not depend on Moodle plugin-installation rows. These schemas are **not** a full Moodle database schema. `Migration__EnableWrites` remains a separate, explicit switch.

Start the API with `ConnectionStrings__Moodle`, `Migration__FreshInstall=true`, `Migration__EnableWrites=true`, and `Migration__AdminApiKey` set in the process environment. In the React app, choose **Create first administrator** and enter that key, an email, a display name, and a password of at least 12 characters. Bootstrap works only while the users table is empty. Afterwards, sign in with the new account. The administrator can add users, create courses, and enrol students or teachers. Other users see only courses in which they are enrolled. Sessions expire after 12 hours and are held in browser memory; signing out revokes the session. Login and bootstrap are rate limited by client IP. The temporary AI administrator key remains separate from LMS accounts.

The supplied SSMS connection string needs `Database=MoodleReactDev` (or `Initial Catalog=MoodleReactDev`) before the API can use it. Omit `Command Timeout=0` from the API connection string; configure command timeouts in application code if needed. With `Encrypt=True;TrustServerCertificate=False`, SQL Server must present a certificate trusted by the Windows account running the API. A local SQL Express instance with a self-signed certificate may fail until its certificate is trusted. `TrustServerCertificate=True` is suitable only as an explicit local-development workaround, not the production target. No connection string or key should be committed.

The key is entered into the UI and kept only in React state. The API allows create/update only for built-in provider types known to this migration, checks plugin installation on create when using an existing Moodle database, validates required fields and rate limits, and rejects stale edits. It never changes the provider's enabled state or existing action settings. For a deployed system, replace this temporary key with a migrated identity and capability system before enabling writes. Do not expose the dev server or API publicly.

Run `dotnet test tests/MoodleMigration.Api.Tests/MoodleMigration.Api.Tests.csproj` to check schema validation and secret redaction. Run `npm run build` and `npm run lint` from `web` to verify the frontend.

The optional SQL Server integration test uses uniquely named tables in `tempdb` and drops them afterward. Run it with `MOODLE_SQLSERVER_TEST_CONNECTION` set to a connection string whose database is exactly `tempdb`; it refuses any other database. It verifies create, read, update, conflict detection and secret redaction without using Moodle tables.

### Migration order

1. Inventory the current database engine, table prefix, plugins, customizations, authentication methods, and all active user flows. Freeze parity requirements and build a representative test dataset.
2. Implement .NET identity, roles/capabilities, audit logging, and data access against existing Moodle data. Verify existing accounts and permissions before opening write endpoints.
3. Port remaining provider plugins, action settings, Moodle authentication and capabilities, then verify create/update behavior against Moodle's manager and hooks. Move `public/ai/configure.php` traffic only after parity and integration tests pass.
4. Port the rest of AI administration, then courses, enrolment, activities, files, grades, messaging, reports, and plugin integrations as separate vertical slices. Preserve legacy routes or redirect them deliberately.
5. Reconcile data and behavior, run end-to-end acceptance tests, and only then retire PHP. Keep a rollback path and a verified backup throughout cutover.

**Current limitations:** this is not a full Moodle conversion. The course capabilities are a foundational fixed role map, not Moodle's complete context/capability system. External identity provider sign-in (OIDC, LDAP, etc.) is not configured; local passwords remain the only sign-in method. Core users and courses are new tables, not an import of Moodle accounts or courses. Course pages and submissions support plain text only; file uploads are course resources, not assignment attachments. Quizzes currently support only single-answer multiple choice, one attempt, and no question editing after attempts. The gradebook shows assignment and quiz averages separately but has no weighted/course total or categories. Messaging and plugin integrations are still absent. SQL Server file storage is suitable only for small files and needs a scalable storage design before larger deployments. AI configuration still lacks custom provider plugins and action settings. Authentication, editing, publication visibility, submissions, grading, gradebook visibility, file access, quiz scoring, and the new account/enrolment flows have been smoke-tested against a fresh local SQL Server database, not an existing Moodle installation; production deployment needs further security, authorization, and end-to-end review.
