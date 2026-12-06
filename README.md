# Founder AI Team

**The product pivot is in progress.** The local runnable app now has a Chief of
Staff intake, Projects, and Today journey, plus the existing executive
Communications workspace. The new journey has been checked with synthetic
Speech, document extraction, and SQL-backed browser tests, but Google connections, actual
agent execution, project Communications and release verification remain open.
See the [current brief](docs/product-brief.md), [pivot map](docs/pivot-map.md),
and [delivery log](docs/backlog.md).
Dev Azure foundation, roles, and an API revision have been observed. On
2026-12-05, the public health and session endpoints returned 200; the deployed
source commit, authenticated journey, and this branch's changes are unverified.
See [dev infrastructure](infra/README.md) for the existing Azure deployment.

The existing Communications capability supports agency/client teams: private insights,
revocable excerpt clearance, evidence-backed content, exact-version approval,
and deliberate handoff. The full-release scope includes voice, monitoring,
production provider adapters, Azure infrastructure, and GitHub delivery.

**Database: SQL Server with EF Core's SQL Server provider.** This is the user's
correction to the expanded release brief; PostgreSQL and provisional SQLite are
superseded.

## Delivery team

Seven role definitions live in `.github/agents/`. Lead Developer is the single
user-facing coordinator. This Codex session uses bounded Codex subagents that
read those role files; it does not invoke Copilot's named custom-agent runtime.
The older Copilot activation steps remain in the
[team guide](docs/agent-team.md) for that client. For a future chat:

1. Open this repository and read `AGENTS.md`, the current brief, backlog, and
   decisions.
2. Read the relevant `.github/agents/` role before bounded delegation.
3. Use the existing tests and local workflow to verify each pivot increment.

The Copilot picker visibility described in the team guide applies to Copilot,
not Codex. Do not equate static role files with an actual agent call.

## Project state

- [Team configuration and activation verification](docs/agent-team.md)
- [Shared engineering rules](AGENTS.md)
- [Full-release brief and first vertical slice](docs/product-brief.md)
- [Backlog and resume state](docs/backlog.md)
- [Decisions and unresolved assumptions](docs/decisions.md)

## Local run and verification

### Prerequisites

Windows, stable .NET SDK 10.0.302 or a later 10.0.3xx patch, Node 22.15 or a
compatible Node 22 LTS, npm 10, and SQL Server Express LocalDB. A separate
project instance `ERIOS-Development`
(SQL Server 2025 Express 17.0.4025.3) was created and queried successfully here.
On a new machine, inspect `SqlLocalDB versions` and create only that project
instance with an installed engine; see [local prerequisites](docs/operations.md#local-prerequisites).
Never use an unrelated database or the user's default LocalDB instance.

### Start the local application

```powershell
npm.cmd --prefix web ci --no-audit --no-fund
.\scripts\start-local.ps1 -Migrate -Seed
```

Open `http://127.0.0.1:5173`. Ctrl+C stops the launcher's own processes; SQL data
is preserved. Later restarts use `.\scripts\start-local.ps1` without migration or
seeding. The launcher and demo identities are development-only, not hosted sign-in.

Use synthetic content only. Owner, Editor, Approver, Admin, and Outsider personas
have explicit server-side workspace/executive grants. Admin creates a profile
with its actual owner, then assigns Editor/Approver per profile in **Workspace &
team**. Sign in as the owner to capture private insights and clear specific
excerpts. Generate from cleared evidence, check each required claim, submit,
approve, and explicitly download/copy. Editing requires fresh review; revocation
blocks new exports and hides ineligible text. Manual export needs no Buffer account.

### Checks

```powershell
dotnet build .\Erio.slnx --nologo
dotnet test .\tests\Erio.Api.Tests\Erio.Api.Tests.csproj --nologo
dotnet test .\tests\Erio.Providers.Tests\Erio.Providers.Tests.csproj --nologo
npm.cmd --prefix web run api:check
npm.cmd --prefix web test
npm.cmd --prefix web run build

# While the local app is running in another shell:
.\scripts\smoke.ps1
npm.cmd --prefix web run test:e2e -- --project=chromium
```

Historical checks observed **75 API tests against SQL Server**, **53 provider
tests**, **56 frontend tests**, generated-client/format/type/build checks, and
**5 real Chromium scenarios** passing on an earlier source state. The browser
suite included a new profile
created for its owner, explicit scoped role assignment, the complete editorial
journey, exact export/edit/reapproval/revocation, role/tenant denial, and mobile
keyboard navigation. The API smoke additionally checks exact UTF-8 approval/export
hashes and replay rejection after revocation. Test databases are uniquely scoped;
no private customer content or live providers are used.

Those counts are historical; see the delivery log for this branch's current
baseline and pivot checks. See [the HTTP contract](docs/http-api.md),
[provider verification](docs/providers.md), and [operations](docs/operations.md).
The current app includes capture, a worker, and dev delivery files. The Chief of
Staff journey and pivot milestones remain open. Local and live checks are recorded
separately. No direct publishing is supported.
