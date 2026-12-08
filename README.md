# Moodle to React and .NET migration

This repository starts a **staged replacement** of the Moodle PHP application. It is not a completed conversion. The original PHP application remains functional in its own repository while features are ported and checked against existing data.

## First vertical slice: AI provider configuration

- `api/` is an ASP.NET Core 10 API. It reads the existing Moodle `ai_providers` table using MySQL/MariaDB or PostgreSQL. It does **not** alter the database.
- `web/` is a React + TypeScript UI for browsing existing AI providers and their action status.
- The API exposes configuration **field names only**, never provider credential values or action-setting values.
- Moodle's `public/ai/configure.php` remains the working edit flow until provider-specific forms, validation, permissions and updates are fully ported.

### Local setup

Use a read-only database account for this initial slice. Set these environment variables for the API:

| Variable | Meaning |
| --- | --- |
| `Migration__AdminApiKey` | Temporary migration-only administrator key; required for every `/api/ai` request. |
| `ConnectionStrings__Moodle` | Connection string to the existing Moodle database. |
| `Moodle__DatabaseProvider` | `mysql`, `mariadb`, or `postgresql`. |
| `Moodle__TablePrefix` | Existing Moodle table prefix (defaults to `mdl_`). |

Run `dotnet run --project api --launch-profile http` from the repository root. In another terminal, run `npm install` and `npm run dev` from `web`. The Vite dev server proxies `/api` to `http://localhost:5080`.

The key is entered into the UI and kept only in React state. For a deployed system, replace this temporary key with a migrated identity and capability system before enabling writes. Do not expose the dev server or API publicly.

### Migration order

1. Inventory the current database engine, table prefix, plugins, customizations, authentication methods, and all active user flows. Freeze parity requirements and build a representative test dataset.
2. Implement .NET identity, roles/capabilities, audit logging, and data access against existing Moodle data. Verify existing accounts and permissions before opening write endpoints.
3. Port the AI provider form schema and validation for every enabled provider plugin, then implement create/update/delete with parity tests against Moodle's manager and hooks. Move `public/ai/configure.php` traffic only after those tests pass.
4. Port the rest of AI administration, then courses, enrolment, activities, files, grades, messaging, reports, and plugin integrations as separate vertical slices. Preserve legacy routes or redirect them deliberately.
5. Reconcile data and behavior, run end-to-end acceptance tests, and only then retire PHP. Keep a rollback path and a verified backup throughout cutover.

**Current limitations:** this slice is read-only; it does not replace Moodle authentication, provider forms, plugin hooks, action settings, or other Moodle modules. SQL Server support is not included yet. No database connection is included in this repository, so integration with live Moodle data requires the environment variables above and a test database.
