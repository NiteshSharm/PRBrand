# Decision log

## D001 - Copilot-native workspace agent configuration

Status: bootstrap choice, based on installed VS Code 1.147.0 and official reference.

- Use `.github/agents/*.agent.md`, `target: github-copilot`, explicit tools, and
  separate `user-invocable` / `disable-model-invocation` fields.
- Lead Developer alone is project-picker-visible. Specialists are model-invocable,
  have no delegation tool, and report to Lead Developer. Read-only roles have only
  `read` and `search`; implementers also have `edit` and `execute`.
- Use `agent` on Lead Developer to enable Copilot's native `task` tool. Do not use
  Local-only `agents` allowlists, `handoffs`, or `agent/runSubagent`.
- No model pinning, user-wide setting changes, new extensions, or policy overrides.
- Tradeoff: actual discovery and effective tool restrictions must be verified in
  the target session; file validity alone cannot prove runtime behavior.

## D002 - Local-first vertical slice, not release completion

Status: first milestone retained; earlier local-only release limit superseded by D004.

React/Vite frontend, ASP.NET Core/.NET backend, synthetic data, deterministic
drafting, manual approved-text export. Azure, Azure AI Foundry, voice, monitoring,
and optional Buffer draft handoff follow within the full release, not bootstrap
dependencies. External deployment needs authorization; direct publishing is excluded.
Tradeoff: deterministic content proves the editorial controls, not model quality
or the commercial hypothesis.

## D003 - SQLite for local persistence (superseded)

Status: superseded by D004 before any implementation.

Use a local SQLite database for profiles, private insights, specific excerpt
clearances, signals, draft versions/evidence, and approvals. It requires no service
or cloud account, persists across restarts, and supports transactions needed for
version/approval consistency. Prefer a standard .NET persistence library once the
available SDK and contract are established.

Tradeoffs: not a production tenancy/authentication solution or a multi-instance
deployment decision. All queries and workflow commands still require server-side
workspace and permission enforcement. Revisit production persistence separately.

## D004 - Full release and SQL Server correction

Status: explicit user requirements on 2026-11-30, not specialist recommendations.

The expanded release includes agency accounts/workspaces, OIDC/roles/invitations,
voice/Speech/Foundry providers, library lifecycle/revocation, curated monitoring,
matching, multiple formats, safe approval/handoff, queue/scorecard, Bicep, Actions,
observability, runbooks, and release acceptance. The first local slice is not the
delivery stopping point. [The brief](product-brief.md) preserves the complete scope.

The user explicitly corrected the database to **SQL Server instead of PostgreSQL**.
Use EF Core's SQL Server provider for durable application state in local development
and release design. Do not implement PostgreSQL or retain provisional SQLite.
Evaluate compatible Azure SQL hosting with Architect and Azure/DevOps Engineer;
no cloud topology, licensing purchase, resource creation, or cost is authorized
merely by the engine choice.

Tradeoff: use real SQL Server semantics for database/concurrency verification; do
not substitute an in-memory/SQLite provider and call SQL Server behavior verified.
Document a local SQL Server setup compatible with the user's available environment.

## D005 - Add Azure/DevOps Engineer and verify named delegation

Status: named runtime invocation verified in the resumed delivery session.

Add a hidden, model-invocable Azure/DevOps Engineer with read/search/edit/execute/web
tools and no onward delegation. It owns assigned infra/workflow/operational files,
coordinates hosting with Architect, and must not perform external actions without
authorization. Architect may read public official documentation with the web tool;
Product Owner and Security Reviewer retain read/search-only access.

Historical bootstrap calls were interrupted and did not verify participation.
In the resumed delivery session all six specialists appear by name in the native
task inventory. Actual Product Owner, Architect, Security Reviewer, and
Azure/DevOps Engineer calls returned read-only reports. These reports establish
consultation, not implementation acceptance or tests. UI picker visibility and
all runtime tool restrictions are not independently certified by those reports.

## D006 - First implementation boundaries

Status: Lead synthesis of returned Product Owner, Architect, Security Reviewer,
and Azure/DevOps Engineer consultations; implementation and acceptance pending.

- Use .NET 10 LTS, React/strict TypeScript/Vite, SQL Server and EF Core SQL Server.
  The root SDK pin is stable 10.0.302. Backend owns contracts, persistence and
  migrations; Frontend consumes those contracts; Lead owns shared root configuration.
- Verified a separate project-owned LocalDB instance, `ERIOS-Development`, on
  SQL Server 2025 Express 17.0.4025.3 using an actual SQL query. Do not modify the
  user's existing `MSSQLLocalDB` instance or use substitute database providers.
- Same-origin cookie/OIDC BFF with anti-CSRF checks on unsafe operations. Local
  synthetic identities must require explicit Development-only, loopback-only
  configuration and reject hosted environment markers. No identity-header bypass.
- Explicit combined roles are allowed; admin alone is membership administration,
  not private-content, clearance, editing, or approval authority. Private internal
  access requires an executive grant. Public and internal retrieval stay distinct.
- Immutable excerpt revisions and draft versions; clearance is exact-excerpt only.
  Guard consequential workspace operations using a SQL transaction and consistent
  workspace lock order. Recheck permissions/evidence/version on export and replay.
  Revocation synchronously invalidates dependent approvals and pending transfers.
- Use explicit integer expected-version commands and `409` stale-version failures
  rather than ETags for the initial typed browser contract. This is a deliberate
  simplification of Architect's proposed If-Match convention, not a relaxation of
  database concurrency checks.
- Adopt Container Apps web/API plus Container Apps Jobs as the preferred Azure
  topology, with Azure SQL Database evaluated against actual volume/latency needs.
  Both Architect and Azure/DevOps favored this over dedicated App Service capacity
  and a separate Functions programming model for an intermittent pilot. No region,
  price, resource provisioning, or deployment is verified or authorized.
- Manual export stays independent of Buffer. An external transfer has an audited
  in-flight authorization point; already-transmitted bytes cannot be recalled.
  Uncertain provider outcomes require reconciliation, never blind retry. Keep
  live transfer disabled unless configured and explicitly authorized.
- Local transcription cannot pretend to recognize arbitrary audio. Use a known
  labelled synthetic fixture or require a manually corrected transcript. Selected
  live providers without configuration must return an explicit unavailable state.

Product Owner's first acceptance gates require reproducible SQL setup and restart
persistence, private capture/explicit clearance, claim-level evidence, immutable
approval/exact export, API isolation/concurrency tests, and an actual browser
journey. Full A-G release acceptance remains required after that slice.

## D007 - Independent security findings before live integration

Status: corrections in progress; no hosted integration accepted.

The independent slice review found (1) SQL collation could alias distinct
case-sensitive OIDC identities, and (2) ambiguous Buffer JSON/body-read outcomes
could escape reconciliation classification. Backend implemented an exact persisted
SHA256 identity key with ordinal verification and reported real-SQL backfill/
case-distinction tests; Lead's independent verification/re-review is pending.
Lead fixed Buffer object/type/body-read handling, with targeted tests passing.
No live OIDC or Buffer account was exercised.

## D008 - Scoped roles, durable generation, and provider ports

Status: Architect returned read-only recommendations; Lead adopted the contracts.

- Return real profile-scoped role grants, not only workspace-wide role unions.
  Add compatible scoped request/response fields; reject ambiguous legacy writes
  against heterogeneous assignments. Keep ownership/private-reference independent
  of delegated editor/approver roles, and make membership deactivation explicit.
- New generation/revision/opportunity UI uses durable jobs in both local and
  production modes. Model calls are outside SQL workspace transactions; prepare,
  fenced lease/dispatch, then revalidate permissions/all dependencies/base version/
  tombstones before one immutable result commit.
- Human-reviewed paraphrases need exact evidence-substring spans, a rationale,
  and reviewer/time; literal-source equality is not semantic proof. Preserve
  immutable review snapshots and unresolved/eligibility approval blockers.
- SDK-free Erio.Ports owns typed public/private generation, revision, interview,
  speech, audio, feed, queue and failure interfaces. Erio.Providers owns adapters;
  Application/Worker orchestration need not depend on Azure SDKs.
- Publication dates remain unknown when absent; Atom updated is not publication.
  Format limits apply to exact stored output, not merely a preview or input.
- Erasure is a narrow authorized purge under the workspace guard, with tombstones,
  historical payload removal, retained non-content hashes/audit, and no late-job
  resurrection. Do not relax ordinary immutability or promise instant backup erasure.

The additive [HTTP contract](http-api.md) and shared DTOs are implementation targets,
not evidence that every later module is built. Backend remains sole migration
owner; Lead owns shared contracts/ports and integration.

## D009 - Invitation withdrawal must outlive email changes

Status: independent Medium finding; final model/test integration pending.

Revoking only pending invitations addressed to an account's current email is
insufficient: an issuer can change or omit email without changing subject/account.
Use the existing SQL workspace guard and a monotonic workspace version counter
for invitation issuance and authority withdrawal. Persist each invitation's issue
version and each membership's invitation floor; acceptance rejects an invitation
at or below that stable floor before reactivating or granting authority. Do not
rely on client claims, mutable email, or wall-clock ordering for revocation.

Verified-recipient checks still apply. A newly issued invitation after withdrawal
is the deliberate restoration path. Legacy pending tokens without an issuance
version must be revoked during the upgrade and explicitly reissued; accepted
history remains. Backend is the sole schema/migration owner; Lead owns the service
correction and regression tests. No release acceptance until the mutable-email,
actual-admin-demotion, both SQL lock orders, and replay cases execute successfully.

## Environment observed, not application verification

On 2026-11-30: Node 22.15.0, npm 10.9.2, stable .NET SDKs 10.0.301/10.0.302
(plus older/preview SDKs), and Azure CLI 2.93.0 are installed. Docker and standalone
Bicep were not found on PATH. An equivalent local SQL Server setup and Bicep
validation tooling remain unverified. No dependencies were installed and no
Azure login, provisioning, deployment, remote repository action, or live provider
test was performed.

## Open assumptions to resolve with specialists

- Exact roles, clearance/approval permissions, and a development-only synthetic
  identity approach that cannot silently enable production access.
- Clearance revocation is required in the release; settle exact timing within the
  milestones, default-deny handling of revoked/deleted evidence, and transactional
  invalidation across dependent drafts/approvals/queued handoffs.
- Exact draft/evidence contract, unsupported-claim review UX, optimistic concurrency,
  and atomic edit/approve/export semantics.
- Local SQL Server setup (Docker is not on PATH), supported .NET LTS pin,
  implementation layout, OpenAPI ownership, tests, and CI dependency strategy.
- Hosting topology, Azure SQL option, region, model deployments, verified retention
  behavior, OIDC provider registration, Buffer capabilities, and live credentials.
- Product metrics and pilot targets need definition; no results have been observed.

## D010 - Dev Azure foundation and staged runtime

Status: foundation deployed and resource state read back in dev; runtime not
deployed or application-verified (2026-12-01).

Use one isolated dev resource group with a private SQL/Blob/Queue/Key Vault
foundation and Container Apps VNet. An optional runtime module deploys the API,
scheduled finite Worker, and a manual migration Job only after immutable images,
OIDC and provider inputs are supplied. Three managed identities separate API,
Worker and schema migration. Runtime SQL uses managed identity; SQL contained
users and data-plane permissions require a deliberate Entra admin bootstrap.
The API persists Data Protection keys to a private Blob and wraps them with a
Key Vault key. Do not enable hosted demo sign-in.

This dev-first split avoids inventing secret, OIDC or SQL bootstrap details.
The Azure owner supplied the subscription, region and model deployment later;
broader cost and policy design is deferred for dev at their request. Review
what-if before deployment. Model/Speech roles are assigned and read back;
private-path secret creation, SQL grants, image build, migration, proxy
behavior and live application checks remain open.
No staging or production deployment is implied. See [the dev runbook](../infra/README.md).

## D011 - Use the owner's Foundry model and Speech resource for dev

Status: configuration recorded and Bicep compiled; live calls unverified
(2026-12-01).

Use the existing Foundry deployment `gpt-6.1-sol` version `2026-09-29` and SQL
administrator group `erio-dev-sql-admins` in the dev parameters. Microsoft's
model documentation lists Chat Completions and structured outputs for this model,
so retain the current `AzureOpenAIClient` chat adapter for the first live probe.
The Foundry portal's Responses URL is not the endpoint passed to this adapter;
use the Azure OpenAI resource root. The current SDK and request still need a live
synthetic structured-output test before runtime acceptance.

At this decision point the owner's Speech S0 resource `branding-speech` supplied
only a regional endpoint. Retain the app's managed-identity Speech adapter and
require the actual custom-subdomain endpoint; the regional URL is not an
interchangeable configuration value. The later Azure read-back confirmed
`https://branding-speech.cognitiveservices.azure.com/`.

## D012 - Model and Speech inference roles in a separate dev Bicep stage

Status: deployed and role assignments read back in dev (2026-12-01).

Use a reusable resource-group module to assign `Cognitive Services OpenAI User`
on the existing Foundry account and `Cognitive Services Speech User` on the
existing Speech account to both API and Worker managed identities. The Foundry
module targets its existing resource group; it does not recreate the account.
Keep `deployProviderRoles` off for the first foundation deployment, then enable
it in a separate deployment after managed identities exist. This avoids making
foundation creation depend on cross-resource-group role-assignment rights.
The runtime remains a later stage. Azure read-back showed the four expected
role assignments. Actual token acquisition, role propagation and provider
calls remain unverified.

## D013 - Subscription-scope dev/prod naming and Key Vault key bootstrap

Status: dev foundation deployed on 2026-12-01; prod templates compiled only.

Use a subscription-scope Bicep entry point that creates the selected resource
group if absent, then reconciles workload resources in incremental mode. Both
environments use `aibrand`/`swc` naming; new hyphen-capable names end in `-dev`
or `-prod`. Storage and Registry names end in `dev`/`prod` without a hyphen.
Keep separate dev/prod groups and address spaces. The owner will create a
separate Foundry account with `-prod` names and has not authorized prod
deployment. Prod SQL reuses the supplied Entra admin group.

The first dev foundation deployment failed only on the ARM-created Key Vault
`data-protection` key: the vault denies non-private connections and has no
trusted-services bypass. Microsoft documents that the bypass remains effective
with public network access disabled. An automatic approval review rejected
enabling this bypass without explicit security-boundary approval. Leave it off
by default, condition key creation on `createDataProtectionKey`, and require an
explicit script switch when enabling it. The foundation retry succeeded with
the key deferred. Before runtime, create the key through an approved private
network path or explicitly approve the bypass and deploy the key stage. The
key is not present merely because the foundation succeeded.

## D014 - Dev OIDC registration and manual Key Vault network drift

Status: configuration recorded and locally compiled; hosted sign-in unverified
(2026-12-02).

Use the owner's `branding-app` registration in the existing Entra tenant for
dev only. Its Azure read-back showed the expected client/object IDs,
`AzureADMyOrg` audience and exact API callback. The `branding-app-secret`
reference exists and is enabled in the dev vault; no secret value was read.
The app's ID-token optional claims are unset. Current onboarding trusts only
an exact validated `email_verified=true` claim for verified-email invitations,
so test a real dev token before claiming invitation compatibility. This
single-tenant workforce registration does not establish a customer sign-in
solution for production.

The dev vault now has public access enabled with one explicit `/32` IP allow
rule, whereas Bicep declares public access disabled and no IP rules. This was
an external manual change after the foundation deployment. Do not silently
overwrite it: review the next what-if and decide whether the temporary access
can be closed before redeploying. This change did not enable the trusted Azure
services bypass and did not create the Data Protection key.

## D015 - Dev GitHub runtime deployment and key storage exception

Status: code and dev GitHub identity prepared; GitHub workflow and live runtime
not yet executed (2026-12-02).

Use a manual workflow tied to the `dev` GitHub environment and a federated
user-assigned identity. Store only nonsecret Azure IDs and names in
`infra/dev.pipeline.json`. Build API/Worker images in ACR and deploy by digest.
Give the identity scoped Reader, Container Apps and Jobs Contributor, ACR task
and push, plus Managed Identity Operator on the three runtime identities. It
does not deploy the foundation or prod. Deploy the API at zero replicas until
the migration Job succeeds, then scale it up and probe SQL readiness.

For dev only, persist the ASP.NET Data Protection key ring in a private Blob
container without Key Vault wrapping. The hosted app rejects this option
unless `Deployment:Environment` is exactly `dev`. This allows the requested
early dev rollout without the currently absent Key Vault key; prod still
requires that key. The dev risk is that principals with blob data access can
read the unwrapped key ring, so keep blob RBAC narrowly scoped. The initial
SQL contained users remain a manual prerequisite. Azure later confirmed that
the existing `branding-speech` account already has its custom subdomain;
no new Speech service is needed for dev.

## D016 - Match SDK checks to global.json patch policy

Status: local script checks updated; GitHub rerun passed the SDK gate (2026-12-02).

Keep `global.json` at stable `10.0.302` with `latestPatch` and
`allowPrerelease=false`. Accept the selected stable SDK only within the
`10.0.3xx` feature band at patch 302 or later. This includes the GitHub
runner's `10.0.303` while excluding older patches, previews and later feature
bands. The previous exact-version check contradicted `global.json` and stopped
the dev workflow before verification.

The subsequent GitHub run passed backend and contract checks but found four
frontend files with CRLF line endings on its Windows checkout. Keep Prettier's
LF requirement and add explicit `.gitattributes` rules for HTML, CSS and MJS,
matching the existing TypeScript rules. The follow-up GitHub run is pending.

## D017 - Bind dev GitHub federation to immutable repository IDs

Status: deployed and read back in Azure; GitHub login rerun pending
(2026-12-02).

GitHub presented an immutable OIDC subject with owner ID `14062718` and
repository ID `1479233108`, followed by `environment:dev`. Bind the dev
managed identity to that exact subject, issuer and audience in Bicep. A
name-only credential cannot match the presented assertion; after the new
credential was deployed and verified, remove the obsolete one. Keep the
GitHub environment name `dev`. The next workflow run must confirm token
exchange; Azure read-back alone is not a successful GitHub login.

## D018 - Keep Docker build SDK in the pinned feature band

Status: Dockerfiles updated; ACR rebuild pending (2026-12-04).

The dev ACR API build `dt2` failed because `sdk:10.0` had advanced to SDK
`10.0.404`, while `global.json` requires `10.0.302` with `latestPatch` within
the `10.0.3xx` feature band. Pin both API and Worker build stages to the
published `sdk:10.0.302` tag. The runtime base images can continue to float
within .NET 10's runtime patch line. A new GitHub run must verify both image
builds and the subsequent deployment.

## D019 - Probe the hosted API with its allowed host and stage SQL readiness

Status: Bicep and script prepared; live deployment rerun pending (2026-12-04).

The first dev runtime ARM deployment failed. Container Apps system logs showed
HTTP 400 for liveness and readiness, then liveness restarts. The application
accepts only its public FQDN as Host, so each HTTP probe now sends that Host
header. During bootstrap, use `/health/live` for readiness while the schema
does not exist; after the migration Job succeeds, switch the readiness probe
to `/health/readiness` and require the script's external SQL readiness check.
The two Container Apps Jobs failed provisioning with empty provider details;
their exact cause remains unverified until a rerun or more diagnostic evidence.

## D020 - Trust the observed Container Apps ingress proxy for HTTPS forwarding

Status: dev Bicep prepared; live rerun pending (2026-12-05).

The delegated Container Apps VNet subnet is not necessarily the source address
seen by the API. In the live dev container, ingress connections to port 8080
came from `100.100.0.22` and `100.100.0.45`, outside the configured
`10.90.0.0/23` trusted range. Use a separate `proxyTrustedNetwork` parameter,
set to `100.100.0.0/16` for this dev environment, to accept forwarded HTTPS
from the observed ingress range. Keep ASP.NET Core's known-network check;
do not trust arbitrary forwarded headers. The observed range is not a published
Azure guarantee, so confirm it for other environments. The deployment gate
must request `/api/session` and receive a CSRF token before reporting success.
The live 500 fix remains unverified until the next dev pipeline run.

## D021 - Separate spoken intake, interview AI and website evidence

Status: implemented locally; dev deployment and live end-to-end checks pending
(2026-12-05).

Profile creation now offers consented Speech transcription into a selected field,
with human review before saving. It uses the existing Speech account and never
stores this short recording as a profile artifact. The existing Foundry deployment
can handle interview follow-ups and extraction; the adapter now sends
`max_completion_tokens`, which the deployed model accepts, in place of its
rejected `max_tokens` request. No second model is required for this workflow.

An HTTPS URL mentioned in an interview stays private interview text until an
authorized editor explicitly adds it in Intelligence. The dev curated-host list
contains `www.haritikagroup.com` at the user's request. An approved webpage is
read through the bounded curated reader as one attributed signal with unknown
publication date and review warnings. It does not become an executive opinion
or automatically public evidence. Live Speech, Foundry, site ingestion and the
updated UI still require a GitHub dev deployment and smoke check.
