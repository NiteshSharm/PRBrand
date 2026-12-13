# Operations

Use this runbook for local synthetic work and for preparing an authorized
hosted dev check. It contains current procedures, not past run results.
[The current work queue](backlog.md) lists open acceptance gaps;
[infra/README.md](../infra/README.md) owns Azure-specific parameters.

## Local prerequisites

Use Windows, PowerShell, the stable .NET 10 SDK feature band selected by
global.json, Node 22 LTS (at least 22.15), npm 10, and SQL Server Express
LocalDB. The project instance is ERIOS-Development. Do not seed, migrate,
test against, stop, or delete an unrelated default LocalDB instance.

Inspect a new machine with dotnet --version, node --version,
npm.cmd --version, and SqlLocalDB.exe versions. Create only the project
instance with an actually installed LocalDB version when it is missing:

~~~powershell
SqlLocalDB.exe create ERIOS-Development <installed-major.minor> -s
~~~

The scripts locate versioned SQL tools if the command is not on PATH. CI
creates and cleans its own ERIOS-CI instance. Local/CI use synthetic data
without Azure credentials.

## Start the application

From the repository root:

~~~powershell
npm.cmd --prefix web ci --no-audit --no-fund
.\scripts\start-local.ps1 -Migrate -Seed
~~~

The launcher builds the local API, explicitly migrates/seeds the project
database, starts API on 127.0.0.1:5180 and Vite on 127.0.0.1:5173, and checks
readiness. Use the same 127.0.0.1 host for the browser session. Later starts
can omit -Migrate and -Seed. Ctrl+C stops only launcher-owned API/Vite
processes and leaves LocalDB data intact. A port conflict is a failure, not
permission to kill another process.

For deterministic research and website-watch processing, run the Worker in
another PowerShell session:

~~~powershell
$env:DOTNET_ENVIRONMENT = 'Development'
$env:Intelligence__SourceMode = 'deterministic'
$env:ConnectionStrings__Editorial = 'Server=(localdb)\ERIOS-Development;Database=Erio_Development;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
dotnet run --project src/Erio.Worker/Erio.Worker.csproj
~~~

Stop the Worker with Ctrl+C. Local demo identity requires Development,
loopback, and the explicit local compilation gate. It must not be used or
accepted in a hosted environment. Use no real customer data.

## Verify the repository

~~~powershell
.\scripts\verify.ps1
.\scripts\validate-infra.ps1
~~~

Verification checks the SDK/Node policy, restore, .NET format, a zero-warning
solution build, real LocalDB API tests, provider tests, offline OpenAPI
comparison, generated frontend types, frontend format/types/tests/build.
The script fails on zero, skipped, or inconclusive test runs. Infra validation
compiles Bicep; it does not deploy.

Keep NuGet vulnerability auditing enabled. The Application project explicitly
references Microsoft.Bcl.Cryptography 10.0.16 to override the vulnerable
IdentityModel transitive dependency in API and Worker dependency graphs
([GHSA-jhxf-6qff-p2jg](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)).
An SDK patch update alone does not update this standalone package.

With the API, Vite, and Worker running against synthetic LocalDB, run:

~~~powershell
.\scripts\smoke.ps1
npm.cmd --prefix web run test:e2e -- --project=chromium
~~~

Browser tests use the real local API and SQL. They do not prove hosted or
live-provider behavior. For a deliberate contract change, backend exports
contracts/openapi.json from the API content root; then regenerate and check
the frontend client:

~~~powershell
Push-Location src\Erio.Api
try {
    dotnet run --no-launch-profile --configuration Debug -p:EnableLocalDemo=true -- --export-openapi
}
finally { Pop-Location }
npm.cmd --prefix web run api:generate
npm.cmd --prefix web run api:check
~~~

Do not replace a failed export with a placeholder or weaken contract checks.

## Hosted dev workflow

The dev GitHub workflow uses federated Azure login, builds immutable API and
Worker images, validates and previews Bicep, deploys runtime, runs a deliberate
migration Job, enables the Worker, and probes the API/session/web root. See
[infra/README.md](../infra/README.md) for the exact environment and manual SQL
bootstrap. No new GitHub secret is needed for the nonsecret pipeline JSON;
OIDC and optional Google secret values stay in Key Vault.

After an authorized dev run, separately verify signed-in OIDC behavior, a
complete Chief journey, Worker progress/recovery, and synthetic live Speech
and Foundry calls. Health endpoints alone are not this acceptance. Report
local, hosted dev, and live-provider results separately. Production is not
in the current deployment scope.

For public source discovery, the hosted Worker uses the existing Foundry
endpoint, deployment, and managed identity; no new GitHub variable is required.
The dev Worker schedule is one minute. Check that the selected deployment
supports the [Foundry Responses web-search tool](https://learn.microsoft.com/en-us/azure/foundry/openai/how-to/web-search)
and that the Worker identity can call it. Submit a synthetic goal without a URL,
approve the exact public search from Chief's team proposal, and start the team.
Confirm the job moves from queued to research options. Choose one option,
check that the investigation fills in its name and URL, then review the fetched
pages. Read model notes as preliminary and inspect the linked source. A selected page is fetched through
the per-host DNS, redirect, size, and time guard; the source is not evidence
until the person accepts its extracted text. A `discoveryWebSearchUnavailable` or
`discoverySearchNotPerformed` run needs model/tool capability checks;
`discoveryAuthenticationFailed` points to the Worker identity, and
`discoveryProviderFailed` needs the provider response and Worker logs checked.

For website intelligence, choose **Scout website** from a search result or
enter a company's public HTTPS site in the project. Name the target and approve
one exact host; the Worker reads at most five pages on that host. Review each
extracted page before its text or published contact link appears on the site
findings card. The card is a sourced site summary, not a verified investor fit
or a permission to contact someone. The site's host is checked again for each
page and redirect, including DNS and private-address checks. A failed page
stays visible as a failure; Stop and Retry preserve the recorded state. The
existing `Intelligence__SourceMode` and Worker configuration support this
flow. No new GitHub variable or secret is required for the scout.

## Recovery and deletion

- A `503 chiefPlannerFailed` means the conversation was saved but planning
  failed; it does not by itself mean the provider is unconfigured. Correlate
  the response trace ID with the API's `Chief planning failed` warning.
  The warning records the failure code, type, and a fixed validation category,
  not conversation text or provider response bodies. A `validationFailed`
  category points to the exact rejected field or rule; `contextProvenance`
  means the model did not provide an eligible founder excerpt or selected
  source reference. A rejected Foundry proposal receives one validation-aware
  retry; the final plan must still pass all server checks. Check configuration
  for `chiefNotConfigured`,
  identity access for `chiefFoundryAuthenticationFailed` or HTTP 401/403,
  capacity for HTTP 429, and output validation for `chiefInvalidOutput` or
  `chiefIncomplete`. Retry the saved conversation after resolving the cause;
  do not ask the founder to re-enter private content.
- SQL is the authoritative ledger. A queue notification can repeat or arrive
  late; compare stored scope, lease token, version, and terminal state before
  doing or committing work. A cancelled or revoked run cannot persist a late
  result or start dependent work.
- An uncertain external send or create result requires inspection and
  reconciliation before resend. A timeout is not proof that nothing happened.
- Review migration compatibility and exact immutable image digest before
  rollback. Restore SQL only through an approved isolated path, then reapply
  revoked permissions and deletion tombstones before exposing it.
- A project manager can Stop a watch to end future checks, or Delete history
  to remove its SQL watch/check rows. Research history deletion removes a run
  and findings. Current project manage permission and exact version are
  required; a content-free audit remains. Neither action deletes the
  accepted website or SQL backups.
- A project manager can delete a public discovery run and its saved query and
  URL candidates at the exact current version. A content-free key tombstone
  prevents the same request from recreating it; the search still counts toward
  the hourly request limit. This removes local SQL content, not provider copies
  or SQL backups. Provider retention and erasure remain unverified.
- A project manager can delete a website scout and all of its captured page
  text and contact links from application SQL. The text-free request tombstone
  keeps the hourly limit in force and blocks reuse of its idempotency key.
  This does not erase the external website or SQL backups.
- Define environment retention for recordings, transcripts, private sources,
  derived artifacts, jobs, connector tokens, logs, Blob versions, provider
  copies, and backups before claiming erasure. Revoke access and invalidate
  dependent outputs synchronously, then reconcile asynchronous deletion.
  Keep private content and credentials out of routine logs.

The person authorizing any external deployment or live integration acts
through Lead Developer. No direct publication is part of this release.
