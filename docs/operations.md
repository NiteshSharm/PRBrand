# Local/CI operations and future hosted runbook

Status: local/CI procedures remain useful; hosted readiness must be rechecked
against the current dev deployment. See D006 and [hosting](hosting.md). The
founder AI team pivot extends this runbook. Local Chief of Staff projects,
manual assignments, Today, synthetic Speech dictation and private document
review exist; connector and agent-run operations are not implemented yet.

## Local prerequisites

- Windows; Windows PowerShell 5.1 or PowerShell 7; stable .NET SDK **10.0.302
  or a later 10.0.3xx patch** selected by `global.json`; Node **22 LTS, at least
  22.15.0**, with npm **10**.
  Workflows pin Node 22.15.0. Use a normal user shell, not a hosted/container shell.
- SQL Server Express LocalDB. The verified project instance is
  **`ERIOS-Development`**, SQL Server 2025 Express 17.0.4025.3. Never start, alter,
  delete, seed, or test against the user's `MSSQLLocalDB`.
- Git is needed for immutable GitHub artifact preparation, not for launching
  local development. This workspace is an existing Git checkout. Do not create
  another remote, push or dispatch workflows without user authorization.
- The first slice uses deterministic drafting, manual signals and synthetic text.
  It does not need Azure credentials, Docker, Blob/Queue emulators, arbitrary-audio
  transcription, Speech, Foundry or customer integration credentials.

Inspect a new machine with `dotnet --version`, `node --version`,
`npm.cmd --version` and `SqlLocalDB.exe versions`. A CLI under an older SQL tools
directory can discover newer installed LocalDB engines. On an approved new setup,
create **only** `ERIOS-Development` using a version actually listed by
`SqlLocalDB.exe versions`:

```powershell
# Template: replace the version argument with an installed major.minor.
# Do not run this on the existing verified instance.
SqlLocalDB.exe create ERIOS-Development <installed-major.minor> -s
```

The scripts also search SQL Server's versioned Tools/Binn directories if the
LocalDB CLI is not on PATH. They do not install SQL or substitute another database.
CI creates `ERIOS-CI-<run_id>-<run_attempt>` using the **highest discovered installed
LocalDB engine**, not a hardcoded SQL version. It stops/deletes only the CI
instance it successfully created, including on failure. Ephemeral-runner teardown
is the fallback if a job is forcibly cancelled.

## Backend/frontend integration hooks

The following application interfaces were inspected, not invented by operations:

| Interface | Current implementation / requirement |
| --- | --- |
| API SQL | `ConnectionStrings__Editorial`; launcher targets `(localdb)\ERIOS-Development`, database `Erio_Development`, integrated Windows authentication. `TrustServerCertificate=true` is local only. |
| Demo gate | `LocalDemo__Enabled=true`, Development, loopback listener/client, no hosted markers; Debug or explicit `EnableLocalDemo` compilation. No identity-header bypass. |
| Local migration/seed | API `--migrate [--seed-demo]`, finite explicit CLI; backend restricts this to the project LocalDB, `Erio_` database prefix and local gates. Not a hosted migration interface. |
| API schema export | API `--export-openapi`, offline metadata export, no listener/SQL/OIDC discovery. Writes `../../contracts/openapi.json` relative to the API content root. Verification redirects the **content root to ignored scratch**, never the source contract. |
| Frontend | `web`, Vite `127.0.0.1:5173`, same-origin `/api` proxy to `127.0.0.1:5180`. Scripts `build`, `test` (Vitest run), `typecheck`, `api:generate`, `api:check` exist. |
| Frontend formatting | `npm.cmd --prefix web run format:check` exists and passed in the 2026-12-05 baseline. |
| Test SQL override | `ERIO_TEST_SQL_CONNECTION` is the default. Verification supplies the project LocalDB connection; `SqlApiFixture` uses unique test databases and the `(localdb)\ERIOS-*` guard. The 2026-12-05 baseline passed 137 API SQL tests. |

Optional non-sensitive integration-name overrides are `ERIO_WEB_DIRECTORY`,
`ERIO_API_SQL_VARIABLE` (local only), `ERIO_DEMO_VARIABLE` and
`ERIO_OPENAPI_CHECK_SCRIPT`. Defaults are `web`, `ConnectionStrings__Editorial`,
`LocalDemo__Enabled` and `api:check`. The legacy `ERIO_TEST_SQL_VARIABLE` override
can name an alternative test-connection environment variable; otherwise the
confirmed `ERIO_TEST_SQL_CONNECTION` is used. **No shell or GitHub repository
variables are required for these known names.** Existing workflow repository
variables remain optional compatibility overrides only. No secrets are needed
by CI.

Changing an app/CLI/exporter interface requires coordination through Lead. A
missing key, npm script, contract, generated type or test is a failure, never an
`--if-present`, successful placeholder or silently skipped gate.

## Run a synthetic local demo

From `C:\AIPRBuilder`, after the app/package exists:

```powershell
npm.cmd --prefix web ci --no-audit --no-fund
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# Explicitly authorize local schema creation/update AND synthetic seed:
.\scripts\start-local.ps1 -Migrate -Seed

# Later restarts preserve the SQL database; no automatic migration or seed:
.\scripts\start-local.ps1
```

The launcher builds Debug with `-p:EnableLocalDemo=true`, starts the actual API
assembly and Vite's Node entry point as separate owned processes, and waits for
HTTP readiness. It checks `/api/session` for the local-demo flag and CSRF token,
then verifies Vite's index and proxied session. Deadlines plus repeated probes,
not a fixed startup sleep, determine readiness. A CLI that fails or does not exit
within the deadline does not count as a migration. `-Seed` requires `-Migrate`.

Open `http://127.0.0.1:5173`. Select an explicitly labelled synthetic persona;
refresh session/CSRF after login/logout. Fixtures are Meridian/Northstar/Harbor
and Avery/Sam/Quinn/Alex/Casey, with isolated grants defined by the shared contract.
Seeding does not constitute a completed editorial journey, valid approval or
observed product metric. Use no real executive text, recordings or customer data.

Ctrl+C enters `finally` cleanup for only the recorded API/Vite PIDs and their
descendants (including Vite helpers). No process-name/port-wide kills. PID creation
times guard against PID reuse. LocalDB is deliberately left running and its data
is preserved. A conflicting port is an actionable failure, not permission to stop
an unrelated process. If interrupted by forcibly terminating the whole shell,
inspect the exact printed PIDs before manual cleanup.

This launcher is a synthetic-development opt-in, not OIDC onboarding or production
authentication. It rejects hosted markers and a non-Development shell context.
The backend independently enforces its stronger hosted-marker and loopback gates.

For local research or website-watch processing, run the Worker in a separate
PowerShell session with the same deterministic source mode as the API:

```powershell
$env:DOTNET_ENVIRONMENT = 'Development'
$env:Intelligence__SourceMode = 'deterministic'
$env:ConnectionStrings__Editorial = 'Server=(localdb)\ERIOS-Development;Database=Erio_Development;Integrated Security=true;Encrypt=true;TrustServerCertificate=true'
dotnet run --project src/Erio.Worker/Erio.Worker.csproj
```

Stop that Worker with Ctrl+C after local checks. The dev Container Apps runtime
sets its own curated HTTP source mode and host list in Bicep; these deterministic
settings are only for synthetic local work.

A project manager can stop a website watch to end future checks, then use
**Delete history** in the watch panel to remove its SQL check rows and watch
record. **Delete history** is also available on a research run and removes its
findings and run record. Both actions require the current version and current
project manage access; a late Worker result must not restore deleted rows. The
content-free audit event remains. These actions do not delete the accepted
project website itself, other research runs, or SQL backups. Verify deletion
with the direct API tests and a local browser journey before relying on it in
hosted dev.

## Verify and synchronize contracts

With the backend fixture implementing the agreed `ERIO_TEST_SQL_CONNECTION`
contract, run without any integration-name setup:

```powershell
.\scripts\verify.ps1
```

Verification requires and runs:

1. Pinned toolchain and implementation preflight; actual project LocalDB, never
   an in-memory/SQLite replacement.
2. `dotnet restore Erio.slnx` and
   `dotnet format Erio.slnx --verify-no-changes --no-restore --verbosity minimal`
   for the Lead-owned solution, now including Contracts, Providers, Application,
   API and both API/Providers test projects. Operations never edits the solution;
   future Worker projects must be registered by Lead before verification.
3. Complete solution Debug build with explicit local-demo compilation; run both
   `Erio.Api.Tests` and `Erio.Providers.Tests`, each with a separate TRX file so
   results cannot overwrite each other. API tests use real SQL and a unique base
   database name. Backend owns per-test isolation and cleanup. TRX must show all
   selected tests executed and passed; empty, skipped or inconclusive runs fail.
4. Offline actual API schema export into `.local/verification/OpenApi/<unique>/`.
   Compare with `contracts/openapi.json`, normalizing only line endings/trailing
   whitespace. Missing/stale committed metadata fails without overwriting it.
5. In `web`: `npm ci --no-audit --no-fund`, `npm run format:check`,
   `npm run typecheck`, `npm run test -- --run`, `npm run build`,
   `npm run api:check` (or the explicitly configured real check).
6. Require `src/api.ts` to reference the generated schema module, in addition to
   strict typechecking; a generated-but-unused file beside temporary DTO mirrors
   is not synchronization.

The currently implemented exporter/generator commands below are for their
**owners** to deliberately update/review the contract and client. Operations does
not execute these against source files or own their generated changes:

```powershell
Push-Location src\Erio.Api
try {
    dotnet run --no-launch-profile --configuration Debug -p:EnableLocalDemo=true -- --export-openapi
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
finally { Pop-Location }
npm.cmd --prefix web run api:generate
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
npm.cmd --prefix web run api:check
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
```

Frontend must replace the temporary DTO declarations in `web/src/api.ts` with
generated schema aliases, not just generate an unused file. API.Tests subsequently
passed locally; Backend is integrating the confirmed CI connection hook and
Frontend is generating the typed client. These integrations require a later
verification run, not an assumption of CI success.

The earlier **19-parameter** OpenAPI mismatch was required `X-CSRF-TOKEN` header
metadata added by `AddOperationTransformer` in `src/Erio.Api/Program.cs` (lines
40-50 when inspected). The archived actual export has that header on 19 unsafe
operations. The then-committed `contracts/openapi.json` lacked the whole
`parameters` member for `POST /api/auth/demo` and `POST /api/auth/logout`; the
other 17 affected PUT/POST parameter arrays were one entry shorter. For example,
the JSON pointer was `/paths/~1api~1auth~1demo/post/parameters`, not a line-ending
difference. The saved actual document is
`.local/verification/OpenApi/operations-87ca90c6c8a64fc4ac667f004eb72569/debug/contracts/openapi.json`.
Lead/backend own contract regeneration/review; operations neither edits the source
contract nor weakens comparison. This describes the saved diagnostic, not a new
comparison against the in-progress contract.

## Build-only GitHub Actions and immutable payloads

`ci.yml` runs on PRs, pushes and manual dispatch, on `windows-latest` for LocalDB.
`release-artifacts.yml` is manual, default-branch-only artifact preparation.
Both use immutable action commit pins, .NET 10.0.302/Node 22.15.0, `contents: read`,
checkout without persisted credentials, no environment secrets and **no**
`id-token: write`, Azure login, deployment, provider calls or PR write permissions.
There is no `pull_request_target`. Review workflow changes before trusting them.

The release workflow reruns verification against its exact checkout, checks a
clean source tree, and publishes **Release only**, explicitly
`-p:EnableLocalDemo=false`, without an apphost or debug symbols. It offline-exports
the **published** API's route metadata and fails if `/api/auth/demo` exists or
`/api/session` is absent. This is a Release route/compilation gate, not a hosted
authentication or OIDC smoke test. The generated payload excludes the known
`appsettings.Development.json` file; source application settings are not edited.

Hosted artifact limitations are deliberate: the API's current URL/AllowedHosts
defaults are loopback-oriented, the static frontend is a separate output (not yet
served by an approved BFF/container composition), and there is no production
migration runner, image digest, hosted identity/bootstrap, durable cookie key-ring
configuration or verified hosted health/smoke path. A later authorized deployment
assignment must supply and review those settings; do not make a Release DLL
"work" by enabling demo auth or bypassing the local-only migration gate.

The one immutable upload contains `api/`, `web/`, `worker/` only if implemented,
`manifest.json` and per-file `checksums.sha256` (including the manifest). The
manifest identifies commit/repository/ref/run/attempt/toolchain/components/checks
and **`UNCONFIGURED_NOT_AUTHORIZED`** deployment status. Upload names include full
commit, run and attempt, do not overwrite, and expire after 14 days; synthetic
test TRX diagnostics expire after 3 days. GitHub artifacts are not permanent
backups. Payloads are portable .NET/static outputs, not tested Linux images.

Future authorized promotion must retrieve this exact artifact ID/digest, verify
its expected repository/run/commit and every checksum/path, and reject missing,
extra or mismatched files. Checksums are integrity data, not a signature or proof
that a malicious workflow was trustworthy. Do not rebuild on environment
promotion; any future container/image composition also needs an immutable digest
and separate Linux verification. No preview/provision/promotion workflow is
implemented in this assignment. Bicep validation is **not applicable yet**, not
a green skipped infrastructure check.

## Future environment bootstrap and access (not executed)

Every action here needs a later bounded assignment and user authority through
Lead. Exact resource/service configuration keys beyond the first slice are not
implemented; do not make up runnable deployment commands.

- Obtain app-onboarding approval, tenant/subscription/region, residency, budget,
  quotas, domains/TLS/DNS, allowed networks and authorized operators.
- Register a separate server-side OIDC client per environment (or approved
  issuer arrangement): authority/issuer and `Oidc__ClientId` are non-sensitive.
  Register the implemented callback `/api/auth/callback` on the approved HTTPS
  origin; validate provider logout behavior/redirects separately. Authorization
  code + PKCE, issuer/subject validation and server-side cookies are required.
  `Oidc__ClientSecret`, if required by the provider, belongs in Key Vault/environment
  secrets, never in `VITE_*`, source, logs or artifacts. Backend currently resolves
  pre-provisioned issuer/subject accounts; invitation/bootstrap membership UI is
  not supplied by this runbook. Agency/client account support and test memberships
  need explicit provisioning and verification.
- Later GitHub-to-Azure authentication must use workload identity federation:
  issuer `https://token.actions.githubusercontent.com`,
  audience `api://AzureADTokenExchange`, and an **exact** trusted
  repository/environment subject from that repository's real OIDC claims.
  GitHub's subject format can include immutable repository/owner IDs for newer
  repositories; do not copy an old branch-subject example blindly. Protect
  staging/production environments with reviewers, branch restrictions and no
  self-approval. Only an authorized deployment job would receive `id-token: write`.
  Separate deployment principals per environment, no stored Azure client secret.
- Provision reviewed, parameterized/versioned Bicep only after the hosting/access
  gates. Persist/encrypt Data Protection keys separately from ephemeral ACA
  replicas and isolate cookie keys by environment; prove cookie continuity and
  invalidation across restart/revision changes.

Least-privilege **target grants, none granted here**:

| Principal | Narrow scope / separation |
| --- | --- |
| API identity | Contained Entra SQL user with needed schema DML/execute grants, not `db_owner`/DDL. Blob data permissions only on its authorized audio container; Storage Queue Data Message Sender on its queue. Blob Data Contributor is justified only if actual upload/read/delete operations need it. |
| Worker identity | Separate contained SQL user for job/state operations; Storage Queue Data Message Processor at queue scope; audio Blob Data Reader and output writes only on the relevant result container. Recheck workspace/executive authorization and revocation when executing. |
| Migration identity | Deliberate, time-bounded schema DDL/history permissions, separate from runtime; no automatic migration on replica startup. Azure control-plane SQL roles do not create contained data-plane users. |
| Deletion/maintenance identity | Only the specific Blob/SQL/provider deletion operations; no universal purge or subscription-owner role. Reconcile all versions/snapshots/derived records. |
| App/worker secret access | Key Vault Secrets User only where unavoidable and scoped to the environment vault/secrets. Purge authority is separate. |
| Model/Speech caller | Endpoint-specific inference/transcription data-plane role only after endpoint/auth support is confirmed (for example Cognitive Services OpenAI User for an Azure OpenAI endpoint, Cognitive Services Speech User for supported Speech operations). Foundry project endpoints need their actual project role, not an assumed interchangeable role. |
| Image/runtime/deployer | Runtime registry pull only; build/push and environment deployment roles separate. Resource-group management is not automatic authority to grant roles or read content/secrets. Bootstrap RBAC administration is a distinct operator responsibility. |

ACA Jobs Operator/Contributor roles can include secret-reading wildcard actions,
and even job-start permission can allow execution overrides using the job's
identity/secrets. Treat a job starter as privileged; a custom minimal operation
list alone does not remove that execution risk.

Later Blob/Queue/Speech/Foundry configuration must record private endpoints/DNS,
resource IDs, containers/queues, managed identities, endpoint/API/model/version,
locale, quotas, timeouts, disabled-by-default live-provider switches and retention.
Local full-release Blob/Queue testing can use a pinned, project-owned Azurite
installation on loopback with isolated test data; it is **not installed or needed
for this slice**. It does not prove Azure RBAC/private-link behavior. Local audio
uses a labelled fixture or manual transcript, never fabricated arbitrary-audio
recognition. A selected unconfigured live adapter must report unavailable.

## Deliberate migrations, hosted verification and rollback

Hosted migration tooling is **not implemented**. The first-slice API's
`--migrate` is explicitly local-only and must not be used/bypassed in Release.
A later approved migration bundle/runner must use the exact reviewed migration
artifact and target identity, serialize schema changes, verify migration history
and fail visibly. Capture an operational backup/restore point before changes.

Use expand/backfill/contract changes compatible with both N and N-1 app/worker
revisions during rollout. Bound backfill size/locks; test on representative
synthetic SQL Server **and Azure SQL**, not just LocalDB. Contract/drop/rename
only after old replicas/jobs drain and rollback compatibility is signed off.
Do not invoke destructive Down migrations automatically.

After an authorized deployment, record separately:

1. App startup/liveness and dependency readiness; do not let routine readiness
   probes unintentionally keep serverless SQL permanently awake.
2. Exact image/artifact/migration identifiers; OIDC sign-in with an approved test
   account, membership/executive boundaries, CSRF, secure cookies and
   `demoEnabled=false`; demo login remains unavailable even if a flag is supplied.
3. Worker finite execution, lease renewal, retries, duplicate delivery, visible
   failure, shutdown and queue-to-SQL reconciliation. A worker build is not health.
4. Authenticated synthetic private capture/clearance/draft/approval/export,
   revocation and stale/concurrent rejection, without external handoff.
5. Provider checks only when separately configured **and authorized**. No live
   customer integrations, real posts or real recordings are implied by a smoke
   test. Redact even synthetic tokens from diagnostics.

Rollback routes traffic to the previous verified immutable digest only if the
current schema remains compatible; pause affected Jobs first. Do not rebuild old
source or assume an automatic schema rollback. If a data restore is necessary,
restore into an isolated/new database, verify loss since the restore point,
reapply deletion tombstones/clearance revocations, invalidate stale approvals and
reconcile earlier exports/provider operations before reopening traffic. Backups
do not retract bytes already transferred externally.

## Job recovery and unknown external outcomes

The current separate Worker uses an executive-scoped durable SQL job ledger,
bounded attempts, leases, queue notifications, and recovery paths. The founder
pivot still needs a distinct project-scoped run contract. Enqueue only opaque IDs, not audio,
transcripts, prompts or credential-bearing URLs. An outbox reconciler must recover
SQL-to-queue gaps; queue messages are not the sole record of work.

Classify transient errors versus permanent validation/auth failures. On terminal
failure retain a content-free reason and show operator recovery, using an explicit
failed/poison state/queue implemented by the worker; Storage Queue alone does not
supply application dead-letter policy or exactly-once processing. Configure TTL
deliberately and reconcile expired/missing messages against SQL. Renew long jobs'
visibility before it expires; delete a message only after durable completion.

Timeout/disconnection after a provider call is **unknown**, not known failed.
Do not blindly retry a model/transcription/transfer with potential duplicate
effects/billing. Persist the provider operation/idempotency ID, query/reconcile
when authorized, and require operator resolution when the provider cannot prove
the outcome. Recheck current permissions/evidence/version before replay or export.
The local 2026-12-05 browser run verified one audio job with the Worker active;
live worker recovery and ambiguous external outcomes remain unverified.

## Retention, deletion and recovery caveats

Product/legal must approve a per-environment retention matrix; none is silently
enabled by these files. Track recording, transcript revisions, excerpts,
drafts/evidence, embeddings/indexes/caches, jobs/outbox, provider copies, logs and
backups, including owner, retention trigger, soft-delete window, hard-delete
mechanism, legal hold and proof of completion.

- Revoke access/clearance and invalidate dependent approvals synchronously before
  asynchronous erasure. Enumerate tenant-scoped derived objects and provider
  results; deny reads during deletion; retry deletion safely with tombstones.
- **Blob:** soft delete retains deleted blobs/snapshots/versions for a configured
  1-365 days; account/container protection is separate. Disabling soft delete does
  not erase already retained objects. Versions/snapshots/lifecycle and backup
  policies must be included, not just deleting the current blob URL. Expiry is
  not a promise of immediate application-wide erasure.
- **SQL Database:** automated PITR retention is 7 days by default, configurable
  1-35 days (Basic 1-7). Optional LTR can retain up to 10 years. Backups can persist
  after database deletion, and restore chains can require backups up to a week
  older than the configured window. Service-managed backups are not directly
  downloadable. Verify actual retention/redundancy and perform an approved restore
  drill into an isolated database. LocalDB has **no equivalent managed backup
  service**; use only synthetic data and an explicit local backup if needed.
- **Queue:** messages are at most 64 KiB; default TTL is 7 days when omitted.
  Current API versions can specify other positive TTLs or no expiry. Neither TTL
  nor dequeue visibility is a substitute for an application deletion/retry policy.
- **Speech batch:** the inspected submit API requires `timeToLiveHours` of
  6 hours to 31 days after completion. Deliberately delete completed service jobs
  after safe ingestion, and separately delete source audio and customer-storage
  result copies. Do not assume service job deletion deletes our Blob copies.
  The returned provider adapter instead uses inline **fast** transcription;
  batch TTL values are **not** a retention guarantee for that endpoint. Backend/
  Architect must confirm the selected fast API's handling before hosted use;
  no live Speech call or additional capability check was performed here.
- **Foundry:** stateless inference is not a blanket zero-retention guarantee:
  optional stateful APIs/files/vector stores and abuse-monitoring processes have
  distinct data handling. Global/DataZone processing can leave the resource's
  region. Record the selected feature/model's current terms and delete stored
  state explicitly. Modified abuse-monitoring approval must not be assumed,
  especially for models made available on/after 2026-11-01.
- **Key Vault:** soft-delete retention is 7-90 days, configured at creation;
  purge protection prevents early purge during that window. Recovery does not
  automatically restore RBAC assignments or Event Grid subscriptions. Rotating
  or deleting a secret is not proof every provider token/copy has been revoked.
- **Telemetry/artifacts:** choose explicit workspace retention and artifact
  expiry/access, and document provider-side diagnostic retention. App deletion
  does not erase backups, logs, build artifacts or already exported external
  copies. Keep private content out of these stores in the first place.

## Content-free observability and cost controls

Correlate request `traceId`/W3C trace context, opaque job/operation ID, attempt,
component/version, provider category and safe error code. Propagate correlation
through queue/outbox/provider operation metadata. Audit consequential permissions,
clearance, approval/export and integration actions with scoped opaque identifiers;
restrict audit access separately from aggregate dashboards.

Collect aggregate request latency/status, SQL transient/conflict failures, queue
age/attempt/failure/unknown counts, transcription duration/status, model
name/version and aggregate input/output tokens, throttles, ingestion/integration
failure rates and deletion/backup drill outcomes. Do not use executive/workspace
names or high-cardinality private IDs as public metric labels.

Never log HTTP bodies, executive text/prompts/completions, transcript/audio,
private source URLs/SAS query strings, cookies, CSRF/auth headers, connection
strings or secrets. Disable SQL sensitive-data logging and provider payload
tracing. Bound and sample content-free telemetry; alert on aggregate failure and
cost trends rather than capturing content to debug them.

Use per-workspace request/token/audio limits, bounded retries/ingestion polling,
max ACA replicas/Job concurrency and telemetry volume/retention. Track active,
idle, SQL-storage/backup and provider usage separately. Budgets/alerts are not a
hard spending cap. See hosting assumptions before committing to any SKU/price.

## Validation evidence and known gaps

This package is not evidence that GitHub Actions or Azure ran. Actual commands
and integration outcomes are reported to Lead separately; do not convert an AST
parse/YAML parse into a claim of workflow execution, app acceptance, Linux image
compatibility, hosted health, provider verification or complete release delivery.

Initial available tools: Windows PowerShell 5.1, .NET 10.0.302, Node 22.15.0,
npm 10.9.2, Git and LocalDB CLI. PowerShell 7/actionlint were not on PATH. A Python
YAML parse initially failed with `ModuleNotFoundError: yaml`; only after that
failure, `python -m pip install --user PyYAML==6.0.3` supplied the validation
dependency. No application manifests/shared configuration were changed.

### Observed local results, 2026-11-30

These are the earlier package's individual local checks, **not an overall green CI result**. Commands
ran from the workspace root unless a working directory is stated. Generated
build/test/schema outputs are under ignored `bin/`, `obj/`, `web/dist/` and
`.local/`; no source contract, migration or application code was edited.

| Exact command / check | Observed outcome |
| --- | --- |
| `dotnet --version`; `node --version`; `npm.cmd --version` | 10.0.302; v22.15.0; 10.9.2. |
| `SqlLocalDB.exe versions`; `SqlLocalDB.exe info ERIOS-Development` | Installed engines 15.0.4382.1 / 17.0.4025.3; project instance running on 17. No default-instance operation. |
| `dotnet build src\Erio.Api\Erio.Api.csproj --configuration Debug -p:EnableLocalDemo=true --nologo --verbosity minimal` | Exit 0, zero warnings/errors. |
| `dotnet test tests\Erio.Api.Tests\Erio.Api.Tests.csproj --configuration Debug -p:EnableLocalDemo=true --nologo --verbosity minimal --logger 'trx;LogFileName=operations-local.trx' --results-directory .local\verification\TestResults\operations-local` | Exit 0, **14 passed, zero failed/skipped**, actual SQL on the project LocalDB. This does not prove a dedicated CI instance override. |
| `dotnet test tests\Erio.Providers.Tests\Erio.Providers.Tests.csproj --configuration Debug --no-build --no-restore --nologo --verbosity minimal --logger 'trx;LogFileName=operations-providers.trx' --results-directory .local\verification\TestResults\operations-providers` | Exit 0, **12 passed, zero failed/skipped**. Deterministic fixtures/stub HTTP handlers/fake credentials only; no live provider/Buffer/customer calls. Final verification now restores/formats/builds `Erio.slnx` and runs both registered test projects with distinct TRX names. |
| In `web`: `npm.cmd ci --no-audit --no-fund`; `npm.cmd run typecheck`; `npm.cmd run test -- --run`; `npm.cmd run build` | All exit 0; **20 tests / 4 files passed**; Vite production output built. Existing `whatwg-encoding` deprecation warning observed; no dependency changes made by operations. |
| `dotnet format src\Erio.Contracts\Erio.Contracts.csproj --verify-no-changes --no-restore --verbosity minimal` | Exit **2**, end-of-line/format violations. |
| `dotnet format src\Erio.Application\Erio.Application.csproj --verify-no-changes --no-restore --verbosity minimal` | Exit **2**, whitespace/format violations. |
| `dotnet format src\Erio.Api\Erio.Api.csproj --verify-no-changes --no-restore --verbosity minimal` | Exit **2**, whitespace/format violations. |
| `dotnet format tests\Erio.Api.Tests\Erio.Api.Tests.csproj --verify-no-changes --no-restore --verbosity minimal` | Exit **2**, whitespace/format violations. None auto-fixed; Lead/backend own these sources and formatting policy. |
| `powershell.exe -NoProfile -File .\scripts\verify.ps1` | Earlier package: exit **1**, then-missing confirmed backend test-variable name. The follow-up now defaults to agreed `ERIO_TEST_SQL_CONNECTION`; this entry point is not rerun during Access work. |
| `powershell.exe -NoProfile -File .\scripts\verify.ps1 -TestConnectionEnvironmentVariable ERIO_NEGATIVE_PREFLIGHT_ONLY` | Negative preflight check: exit **1**, missing `format:check`; rejected before SQL access. This synthetic name was not used as an actual backend override. |
| `npm.cmd --prefix web run api:check` | Exit **1**, generated API types missing. |
| Extracted client-import check: `node.exe -e $checkClientImport` from `web` | Exit **1**, actual `src/api.ts` still mirrors DTOs instead of consuming generated types; expected fail-closed gate. |
| Offline Debug exporter: `dotnet.exe <Debug Erio.Api.dll> --export-openapi`, with `ASPNETCORE_CONTENTROOT` and working directory set to `.local/verification/OpenApi/<unique>/debug/src/Erio.Api` | Export itself exited 0 into scratch; comparison **failed**. A structural diagnostic found **19 parameter differences** from the committed document. No committed document was overwritten. Backend/Lead must regenerate/review it using the owner commands above. |
| `dotnet publish src\Erio.Api\Erio.Api.csproj --configuration Release --no-restore --nologo --self-contained false -p:EnableLocalDemo=false -p:UseAppHost=false -p:DebugType=None -p:DebugSymbols=false -p:ContinuousIntegrationBuild=true -p:Deterministic=true --output <unique .local/verification/ReleaseRoute-.../api>` | Exit 0. Published assembly then ran `--export-openapi` with a separate scratch content root: session route present, demo route absent. No bundle/upload/deployment claimed. |
| `.\scripts\start-local.ps1 -Migrate -Seed -StartupTimeoutSeconds 60`, inside a bounded PowerShell runspace | Final check passed: finite CLI exit 0, synthetic local migration/seed, API/Vite/proxied session ready. Pipeline cancellation executed `finally`; observed owned server/helper PIDs exited. |
| `.\scripts\start-local.ps1 -StartupTimeoutSeconds 60`, same bounded cancellation harness | Passed after restart, no migration/seed CLI invoked; API/Vite/proxy ready and all observed owned PIDs cleaned up. This is not browser journey acceptance. |
| Windows PowerShell `[System.Management.Automation.Language.Parser]::ParseFile` for both scripts; `ParseInput` for all five workflow `run` blocks | Passed under actual Windows PowerShell 5.1. |
| Python/PyYAML `yaml.load(..., Loader=yaml.BaseLoader)` for both workflows | Parsed; asserted permitted triggers, SHA-pinned actions, Windows runners, read-only permissions, no secrets/deployment environment, immutable uploads and non-persisted checkout credentials. Relative links in both owned docs resolved. Not an actionlint/GitHub execution result. |

AST-extracted helper checks also exercised native `node.exe -e
'process.exit(23)'` error propagation, finite owned processes with exit **0** and
**29**, missing-TRX rejection, occupied-port rejection, and real synthetic
parent/child cleanup. Initial cleanup exposed a termination race and the first
launcher check exposed Windows PowerShell's null `Start-Process` exit status;
both were fixed and rechecked. The final implementation retains the actual .NET
process handle, rejects an unknown exit status and waits for targeted termination.
Parent-first cleanup was subsequently verified with synthetic descendants and
the actual restarted API/Vite processes. No helper service was left running.
Both scripts also rejected `DOTNET_RUNNING_IN_CONTAINER=true` and a synthetic
`WEBSITE_*` marker even with value `false`, before any app/SQL startup.

The cancellation check used PowerShell pipeline `Stop()` (the script's `finally`
path), not a physical keyboard Ctrl+C. PowerShell 7 execution, actionlint, actual
GitHub runs, dedicated CI instance creation/deletion, full verification success,
full manifest/checksum/upload preparation, browser E2E, worker health, Linux
container execution, authenticated hosted smoke, Bicep, deployment and live
providers were **not run**. Full artifact preparation is additionally blocked by
the absent authorized Git repository/remote/run identity.
The final solution-wide restore/format/build path was parsed and its six project
registrations checked, but not rerun past the unresolved preflight gates; the
individual observed checks above must not be relabelled as a green full pipeline.
Application logging-category configuration still needs Lead/backend review;
the content-free logging guidance here is not hosted telemetry verification.

Lead follow-up, without broadening this assignment:

1. Backend: finish the agreed `ERIO_TEST_SQL_CONNECTION` fixture hook, retaining
   per-test `Erio_Test_<GUID>` isolation/teardown and the project-instance guard;
   prove use of the selected CI instance after Access integration is complete.
2. Lead owns Providers/Contracts formatting fixes; Backend owns Application/Api/
   tests formatting fixes. Lead/backend own OpenAPI regeneration/review using the
   metadata cause above. No operations auto-format or contract edits.
3. Frontend: finish the real `format:check`/generated-client work and pass
   `api:check` and typecheck.
4. Lead: rerun `.\scripts\verify.ps1` after the active backend task completes;
   no repository-variable setup is needed. Activate GitHub preparation only with
   separate repository/action authorization. Keep cloud gates closed.

Follow-up scope, 2026-11-30: Lead reports API **18/18** and provider **44/44**
tests (including FeedTests); these are Lead's results, not an operations rerun.
This surgical default-name change is limited to parser/YAML validation during
Backend Access work. No shared-solution build/test, formatter, exporter, app
launch or artifact preparation is run in this follow-up. Saved source/build
outputs are not complete-release acceptance.
Validation passed (exit 0): Windows PowerShell
`[System.Management.Automation.Language.Parser]::ParseFile` for both scripts,
static AST assertions of all four confirmed fallback names, Python/PyYAML
`yaml.load(..., Loader=yaml.BaseLoader)` for both workflows, and
`Parser::ParseInput` for all five embedded workflow run blocks. A read-only
`rg` count confirmed 19 `X-CSRF-TOKEN` parameter entries in the archived export.
No tools were installed or external actions performed in this follow-up.

External actions performed by this assignment: **none** of login, provisioning,
repository creation/push, workflow dispatch, deployment, live-provider/customer
calls or real-content transfer. Public official documentation/action references
were read only. Exact remaining access is listed in [hosting](hosting.md);
local contract/formatter/test-hook blockers stay with Lead and their owners.

## Official behavior references

Read 2026-11-30; recheck selected features/terms before cloud authorization:

- [GitHub federation with Azure](https://docs.github.com/en/actions/how-tos/secure-your-work/security-harden-deployments/oidc-in-azure).
- [Immutable artifact action behavior](https://github.com/actions/upload-artifact).
- [ACA Jobs execution and privileged start permissions](https://learn.microsoft.com/en-us/azure/container-apps/jobs).
- [Blob soft delete and surviving retained objects](https://learn.microsoft.com/en-us/azure/storage/blobs/soft-delete-blob-overview).
- [Azure SQL backup retention, restore and backup chains](https://learn.microsoft.com/en-us/azure/azure-sql/database/automated-backups-overview?view=azuresql).
- [Queue sizes and TTL defaults](https://learn.microsoft.com/en-us/azure/storage/queues/storage-queues-introduction).
- [Speech batch completion TTL and deletion](https://learn.microsoft.com/en-us/azure/ai-services/speech-service/batch-transcription-create).
- [Foundry state, monitoring and geography](https://learn.microsoft.com/en-us/azure/foundry/responsible-ai/openai/data-privacy?view=foundry-classic).
- [Key Vault soft deletion/purge protection/recovery](https://learn.microsoft.com/en-us/azure/key-vault/general/soft-delete-overview).
