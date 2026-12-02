# Executive Reputation & Intelligence OS

**Dev infrastructure is authored locally, not deployed or release-ready.**
[Dev Bicep, packaging and the owner-run setup sequence](infra/README.md) are now
available. Saved application features still need integrated validation, and no
Azure resource or remote repository has been created.

Executive communications workspace for agency/client teams: private insights,
revocable excerpt clearance, evidence-backed content, exact-version approval,
and deliberate handoff. The full-release scope includes voice, monitoring,
production provider adapters, Azure infrastructure, and GitHub delivery.

**Database: SQL Server with EF Core's SQL Server provider.** This is the user's
correction to the expanded release brief; PostgreSQL and provisional SQLite are
superseded.

## Start here: Lead Developer

The seven-agent team is active in the current delivery session. Named Product Owner,
Architect, Security Reviewer, and Azure/DevOps Engineer consultations returned
actual reports. Backend and frontend implementation assignments are in progress.
For a future chat:

1. Open a new chat in this workspace using the **Copilot** harness.
2. Run **Chat: Open Customizations**, open **Agents**, and confirm all seven workspace
   definitions have no file errors.
3. Select **Lead Developer** and send the
   [activation and delivery prompt](docs/agent-team.md#fresh-chat-handoff).

Lead Developer is the only selectable agent among the seven project definitions.
It consults hidden specialists, assigns bounded implementation, integrates and
verifies changes, and reports back through one point of entry.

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

Lead independently observed **75 API tests against SQL Server**, **53 provider
tests**, **56 frontend tests**, generated-client/format/type/build checks, and
**5 real Chromium scenarios** passing. The browser suite includes a NEW profile
created for its owner, explicit scoped role assignment, the complete editorial
journey, exact export/edit/reapproval/revocation, role/tenant denial, and mobile
keyboard navigation. The API smoke additionally checks exact UTF-8 approval/export
hashes and replay rejection after revocation. Test databases are uniquely scoped;
no private customer content or live providers are used.

See [the HTTP contract](docs/http-api.md), [provider verification](docs/providers.md),
and [operations](docs/operations.md). These verified milestones do not establish
full-release completion. Capture/worker and remaining release modules are in progress.

The first runnable slice is an intermediate milestone. Continue through the
[full-release backlog](docs/backlog.md), including Bicep/Actions and provider adapters.
External provisioning/deployment and live customer integrations require access and
authorization. GitHub workflow execution, complete release, live OIDC/Speech/
Foundry/Buffer and cloud deployment remain unverified. No direct publishing.
