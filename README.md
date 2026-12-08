# Moodle to React and .NET migration

This repository starts a **staged replacement** of the Moodle PHP application. It is not a completed conversion. The original PHP application remains functional in its own repository while features are ported and checked against existing data.

## First vertical slice: AI provider configuration

- `api/` is an ASP.NET Core 10 API for the existing Moodle `ai_providers` table. It supports MySQL/MariaDB, PostgreSQL, and SQL Server.
- `web/` is a React + TypeScript UI for browsing providers, creating instances of built-in provider types, and updating names and supported configuration fields.
- The API never returns provider credential values. Blank secret fields on update preserve the existing values. Unknown configuration keys are preserved.
- Writes require an explicit opt-in and should only be used against a test database until identity, capability checks, and plugin parity are complete.
- Moodle's `public/ai/configure.php` remains the production edit flow until provider-specific forms, permissions, and action settings are fully ported and verified.

### Local setup

Start with a read-only account and a non-production copy of the Moodle database. Set these environment variables for the API:

| Variable | Meaning |
| --- | --- |
| `Migration__AdminApiKey` | Temporary migration-only administrator key; required for every `/api/ai` request. |
| `ConnectionStrings__Moodle` | Connection string to the existing Moodle database. |
| `Moodle__DatabaseProvider` | Defaults to `sqlserver` for this project; `mysql`, `mariadb`, and `postgresql` are also supported. |
| `Moodle__TablePrefix` | Existing Moodle table prefix (defaults to `mdl_`). |
| `Migration__EnableWrites` | `true` to enable provider create/update on the test database; defaults to `false`. |

Run `dotnet run --project api --launch-profile http` from the repository root. In another terminal, run `npm install` and `npm run dev` from `web`. The Vite dev server proxies `/api` to `http://localhost:5080`.

For SQL Server, point `ConnectionStrings__Moodle` at a **non-production copy** of your Moodle database. An Integrated Security connection string can use the form `Server=localhost\SQLEXPRESS;Database=<test database>;Integrated Security=True;Encrypt=True;TrustServerCertificate=True`. Change the server and certificate options for your environment. Keep the connection string outside source control.

The key is entered into the UI and kept only in React state. The API allows create/update only for built-in provider types known to this migration, checks plugin installation on create, validates required fields and rate limits, and rejects stale edits. It never changes the provider's enabled state or existing action settings. For a deployed system, replace this temporary key with a migrated identity and capability system before enabling writes. Do not expose the dev server or API publicly.

Run `dotnet test tests/MoodleMigration.Api.Tests/MoodleMigration.Api.Tests.csproj` to check schema validation and secret redaction. Run `npm run build` and `npm run lint` from `web` to verify the frontend.

The optional SQL Server integration test uses uniquely named tables in `tempdb` and drops them afterward. Run it with `MOODLE_SQLSERVER_TEST_CONNECTION` set to a connection string whose database is exactly `tempdb`; it refuses any other database. It verifies create, read, update, conflict detection and secret redaction without using Moodle tables.

### Migration order

1. Inventory the current database engine, table prefix, plugins, customizations, authentication methods, and all active user flows. Freeze parity requirements and build a representative test dataset.
2. Implement .NET identity, roles/capabilities, audit logging, and data access against existing Moodle data. Verify existing accounts and permissions before opening write endpoints.
3. Port remaining provider plugins, action settings, Moodle authentication and capabilities, then verify create/update behavior against Moodle's manager and hooks. Move `public/ai/configure.php` traffic only after parity and integration tests pass.
4. Port the rest of AI administration, then courses, enrolment, activities, files, grades, messaging, reports, and plugin integrations as separate vertical slices. Preserve legacy routes or redirect them deliberately.
5. Reconcile data and behavior, run end-to-end acceptance tests, and only then retire PHP. Keep a rollback path and a verified backup throughout cutover.

**Current limitations:** this slice is not a full Moodle conversion. It does not replace Moodle authentication, custom provider plugins, action settings, course and grade flows, or the other Moodle modules. There is no database connection in this repository, so live-data integration and write behavior have not been verified against a Moodle installation. Production writes must remain disabled until that work is complete.
