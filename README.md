# Erio — an AI team for a goal

A person tells Chief of Staff what they want to achieve. Chief proposes a short
plan, coordinates bounded work, and brings back results, evidence, progress, and
decisions. Communications is one project capability. The
[current product brief](docs/product-brief.md) defines the next features; the
[current work queue](docs/backlog.md) distinguishes built foundations from
unfinished agent execution.

The application uses React/Vite, ASP.NET Core, SQL Server with EF Core, a
separate Worker, Azure Bicep, and GitHub Actions. Local and CI flows use
synthetic data. The existing Communications workflow keeps its private
insight, specific excerpt clearance, evidence, immutable approval, and
deliberate export rules.

## Run locally

Prerequisites: Windows, a stable .NET 10 SDK in the feature band in
global.json, Node 22/npm 10, and SQL Server Express LocalDB. The launcher
uses the project-owned ERIOS-Development instance, never the default one.

~~~powershell
npm.cmd --prefix web ci --no-audit --no-fund
.\scripts\start-local.ps1 -Migrate -Seed
~~~

Open http://127.0.0.1:5173. Ctrl+C stops the launcher's API and Vite
processes; it preserves the project LocalDB data. Subsequent starts can omit
-Migrate and -Seed. Local demo sign-in is unavailable in hosted environments.
Use only synthetic content. See [operations](docs/operations.md) for Worker
startup and troubleshooting.

## Verify

~~~powershell
.\scripts\verify.ps1
.\scripts\validate-infra.ps1
~~~

For the SQL-backed Chromium journey, keep the local app and deterministic
Worker running, then run:

~~~powershell
npm.cmd --prefix web run test:e2e -- --project=chromium
~~~

These commands do not verify Azure deployment or live providers. See
[web setup](web/README.md), [provider boundaries](docs/providers.md), and
[dev infrastructure](infra/README.md) for the corresponding configuration.

## Team

Lead Developer coordinates the role files in .github/agents/. Read
[AGENTS.md](AGENTS.md) and [the team guide](docs/agent-team.md) before
delegation. Static role files are not proof that a named agent ran. Keep the
work queue short and current; do not append session history to Markdown.
