# Delivery log and release backlog

## Chief dev onboarding repair — 2026-12-07

- The founder's hosted dev screenshots exposed three avoidable dead ends: the
  Tejomay subdomain was absent from the approved fetch hosts, a months-long
  project horizon was entered into a seven-day availability window, and the
  optional Google connector was shown although its OAuth client is not yet
  configured. Added the exact Tejomay host to dev deployment parameters,
  explained and checked the availability limit before API submission, and
  moved optional sources into a separate Chief onboarding stage with collapsed
  website/document, availability, and Google sections.
- Chief now presents Tell Chief, Add context (optional), and Review & start as
  visible stages. The answer remains the primary action, and a proposal opens
  the review stage. Focused frontend tests passed 11/11 for stage navigation,
  existing Chief flows, and long-window rejection; typecheck, Prettier, the
  production frontend build, Playwright test discovery, and Bicep compilation
  also passed. A whole-frontend Vitest invocation produced no result after
  several minutes and was interrupted; it is not counted as passed.
- The real SQL/Chromium journey remains unrun in this environment: the
  `ERIOS-Development` LocalDB instance does not exist here, and the local
  launcher could not read the user's NuGet config from this sandbox. Hosted
  dev deployment and website fetching must be checked after a user push and
  pipeline run. Google OAuth still needs the operator setup in `infra/README.md`;
  it is optional for finishing Chief onboarding.

## CI LocalDB database creation timeout — 2026-12-06

- GitHub run `47706747799` built successfully with zero warnings, then its
  real-SQL API suite reported 172 passed and 4 failed. The supplied log shows
  `SqlCommand.ExecuteNonQueryAsync` timing out at `CREATE DATABASE` in
  `SqlApiFixture.CreateTestDatabaseAsync`; this is test setup before the
  affected API assertions. Tests already run serially. Raised the test-only
  `CREATE DATABASE` command timeout from SqlCommand's 30-second default to a
  bounded 120 seconds for slower Windows CI LocalDB provisioning. The two
  named failing Access API tests passed locally 2/2 with the new setting, and
  the test project format check passed. The full GitHub CI rerun is still
  required to verify the change under runner load. No GitHub variable changes
  or Azure deployment are involved.

## Milestone 1 active — Chief of Staff intake and first day, 2026-12-05

- Implemented account-owned text intake before workspace creation, a resumable
  question/proposal conversation, explicit AI consent, corrected proposals,
  atomic and idempotent multi-workspace commit, creator project grants, manual
  first assignments, and a grant-filtered Today view. The frontend now opens on
  Chief of Staff and retains authorized Communications navigation. Two additive
  EF migrations create the Chief tables and allow pre-conversation speech audit.
- Implemented account/conversation-scoped Speech dictation with authorization
  and CSRF before upload buffering. It returns editable text; only a separate
  confirmed intake action saves a turn. Speech upload/dispatch/outcome audits
  contain no transcript or audio. A local synthetic tone exercises this path;
  live microphone/Azure Speech behavior remains unverified.
- Implemented private conversation document intake: owner-only upload/list/detail
  and deletion; bounded UTF-8, DOCX and text-bearing PDF extraction; content-bound
  upload retries; and an additive SQL migration. Raw files are discarded, and
  extracted text remains outside planning unless explicitly transferred. Images
  and scanned PDFs return an explicit 422; the UI gives a manual transcription
  or OCR-to-TXT path. Built-in OCR and backup erasure remain open.
- Planner dispatch now commits its audit before the model call and releases SQL
  locks during the call. A cancelled request can be retried after a two-minute
  lease; a stale response cannot overwrite a newer attempt.
- Added opt-in, separate read-only Google Drive, Gmail and Calendar grants.
  Drive imports an exact selected file; Gmail searches IDs, previews headers,
  then imports one consented plain-text body without attachments; Calendar
  returns primary-calendar busy intervals for a requested range. Account-bound
  one-use PKCE state, protected tokens, disconnect fences, bounded reads, and
  Worker state cleanup are in place. Dev Bicep injects an optional client ID
  and Key Vault secret reference; neither is checked in. Live authorization,
  provider revocation, and hosted deployment remain unrun.
- Added explicit project passage transfer: the source owner highlights exact
  text, selects one project from that conversation, and sends a source-hash-
  bound idempotent request. The API rechecks membership and project manage
  grant, copies only that substring, and atomically erases dependent project
  passages when the private source is deleted. This text is project-internal;
  it does not enter the planner or Communications public drafting path.
- Verified on the settled connector/passage increment: `./scripts/verify.ps1`
  passed 164/164 real-SQL API, 60/60 provider, and 101/101 frontend tests,
  zero-warning build, .NET/frontend format, production frontend build and
  OpenAPI/generated-client comparison. `./scripts/validate-infra.ps1` compiled
  dev/prod Bicep. With a separate local Worker, the complete SQL-backed
  Chromium suite passed 12/12, including one- and two-venture Chief journeys,
  exact passage transfer/deletion, Capture, Communications, access denials and
  mobile navigation. This supersedes an earlier 138/140 diagnostic; no hosted
  pivot deployment or live provider check has run.
- The first browser launch after connector work stopped on EF
  `PendingModelChangesWarning`; rebuilding the Application assembly exposed an
  aligned snapshot. The additive passage migration then applied to the local
  development DB and the browser rerun passed. `dotnet ef migrations
  has-pending-model-changes --no-build` returned no changes after the rebuild.
- Added a corrected first-day plan: candidate due date with suggested versus
  founder-confirmed basis, priority reason, founder or unassigned first-action
  owner, and an optional bounded decision with stable option IDs. Commit persists
  these fields. Today sorts and displays due/priority, lets the founder resolve
  the exact current decision version, and lets an authorized executor claim an
  unassigned action before starting it. Direct SQL-backed Chief API tests passed
  30/30, focused frontend tests 8/8, and the complete local SQL-backed Chromium
  suite passed 12/12 after scoping one repeated-text assertion to its project.
  The full repository `./scripts/verify.ps1` passed after stopping the
  API/Worker that initially locked build output files on Windows: zero-warning
  solution build, 167/167 real-SQL API tests, 60/60 provider tests, OpenAPI and
  generated-client match, frontend format/types, 102/102 frontend tests, and
  production frontend build. `./scripts/validate-infra.ps1` compiled dev/prod
  Bicep; `git diff --check` passed. The independent Security Reviewer found no
  remaining P1/P2 in the new claim/decision paths by read-only code review.
- Added explicit pre-project planning selections. An owner chooses an exact
  SHA-bound private source substring or a founder-stated window. Calendar
  availability requires an exact consented free/busy check, a fresh read consent
  at selection, and a second check of the same window. Only active selections
  enter the planner; the proposal records their IDs. Commit requires every
  selected passage and window to be acknowledged for each destination project.
  Additive migrations record selection and project lineage. Revocation or
  disconnect blocks dependent first work and conservatively redacts derived
  project fields; unrelated projects remain active. Calendar check rows retain
  only busy/clear state, and the Worker clears expired state. The independent
  Security Reviewer identified consent, reconnect, stale-read, retention and
  availability-lineage gaps; fixes were applied, but its final re-review was
  interrupted when specialist agents reported the workspace was out of credits.
  Focused real-SQL planning tests passed 4/4, fake-Google capability tests 5/5,
  the corrected Chief frontend test passed 8/8, and complete SQL-backed browser
  journeys passed 13/13 with a synthetic Worker. The full API suite passed
  173/173 real-SQL tests, provider tests 60/60, frontend 105/105, format,
  OpenAPI/generated types and dev/prod Bicep compilation. `verify.ps1` was
  interrupted during its quiet 14-minute API phase; the equivalent gates were
  run separately with results recorded here.
- Added a destination-specific website review action. A typed intake URL stays
  inert. A current project manager explicitly fetches one approved HTTPS page
  through the bounded curated reader; the result is plain text awaiting human
  review, with publisher and unknown-date flags. An exact-version accept makes
  it internal project knowledge. Project readers can see it, and removal redacts
  SQL URL/text. One additive migration stores project-scoped fetch/review state;
  the Worker marks interrupted fetches failed. The new direct API/SQL test passed
  1/1, including no provider call on denied/unapproved requests, idempotency,
  cross-grant denial, accept and redaction. Its focused UI test passed 1/1;
  the actual one-venture Chromium journey passed 1/1 through fetch, review,
  sign-out/return and removal. Local fixture only; the user's live website and
  hosted configuration were not contacted or deployed.
- Added owner-private website reference review during Chief intake. A URL typed
  in an answer stays inert until the owner consents to one approved HTTPS fetch.
  The bounded reader returns an attributed plain-text preview for exact-version
  acceptance or dismissal. Acceptance creates a private source; only a separate
  highlighted exact passage enters planning, labeled as external unverified
  evidence, with per-destination acknowledgement. Deleting the source redacts
  the website record and blocks dependent projects. One additive migration
  stores the conversation fetch state. Direct SQL website tests passed 2/2;
  focused frontend 1/1 and the local SQL-backed Chromium intake journey 1/1.
  The project website journey also passed 1/1 after the intake UI adjustment.
  The full frontend suite passed 107/107 before the M2 delegation change.
- Still required for M1 acceptance: independent security re-review and live
  connector checks when authorized. Google OAuth setup and live authorization
  require operator input; failed provider revocation has no durable retry yet.
- M2–M5 remain open: agent execution and replanning; three reusable
  acceptance scenarios; project Communications handoff; and release, migration,
  retention, delivery, and live integration checks. Do not label the pivot complete
  from the first-day slice.

## Milestone 2 active — reviewed human delegation, 2026-12-06

- Added a manager-offered, member-accepted, bounded assignment with explicit
  project read/execute grant, idempotent creation, optimistic versions, owner
  submission, and manager approval or change request. The earlier first-day
  manual completion path remains. Today and Projects show the full lifecycle.
  The additive `ChiefDelegatedAssignments` migration stores creation and review
  metadata; private-source revocation redacts review notes as well as result.
  An owner can decline an offer; a manager can revoke project access, blocking
  active assigned work. Direct SQL API test passed 1/1 for grant boundaries,
  stale requests, review, decline, and revoked-grant denial. The actual local
  browser journey passed 1/1 across founder and teammate sign-out/return,
  submission, review and revocation. OpenAPI types and EF model checks pass.
  The first browser attempt exposed an unbound frontend API method; it was
  fixed and the rerun passed. Later browser assertions needed the manager to
  reopen the access panel after Today reloaded; the final rerun passed. Final
  sequential gates passed: 176/176 real-SQL API tests, 60/60 provider tests,
  107/107 frontend tests, zero-warning solution build, C# and frontend format,
  OpenAPI/generated-client sync, and production frontend build. A first broad
  parallel rerun timed out creating a LocalDB test database and starting two
  Vitest workers; stopping that overloaded run and retrying the suites alone
  produced the clean results above. The browser test is local and synthetic.
- Added a bounded, project-scoped scan of one to three previously accepted
  website summaries. It has a SQL run ledger, Worker progress, exact source
  versions and citations, unknown/partial/failure states, internal review,
  retry limits, idempotency, and source-removal redaction. One active run per
  project and 20 new requests per project/hour bound the queue. Direct SQL API
  tests cover stale and forged project access, inactive membership, duplicate
  work, saturation, and revocation during a run. This is a cited summary scan,
  not fresh web research, synthesis, investor discovery, or planner context.
- Shortened Chief first use to three visible stages. The proposal shows a
  compact summary of each project's outcome, owner, due basis, limit, priority,
  and decision; details expand for correction. Completion has an explicit next
  action. Research keeps its open result visible after review refresh.
- Verification for this increment: full solution build 0 warnings, real-SQL
  API 177/177, provider 60/60, OpenAPI comparison, frontend format/type/API
  generation, 112/112 frontend tests, and production web build passed. The
  full Chromium run passed 14/15; the remaining test had stale navigation
  assertions after staging the onboarding, and its targeted rerun passed 1/1.
  After the research run limit change, focused direct SQL API passed 1/1; after
  the research panel refresh fix, focused frontend passed 12/12 and the web
  build passed. All checks used local synthetic data. The local API and Worker
  were stopped after browser testing; ports 5173/5180 have no listener.
- D032 website watches and D033 explicit history deletion now have focused local
  coverage. Research/watch SQL API tests passed 6/6, research/watch frontend
  tests passed 15/15, EF reported no pending model changes, the full backend
  solution format check passed, and `git diff --check` passed. The research race
  test pauses after candidate selection,
  deletes before workspace-gate entry, then verifies the worker leaves no run
  or source rows. Watch tests cover deletion during a late fetch and retained
  reviewed history after stop. These checks are local and synthetic; no full
  browser journey or hosted migration was run for this increment.
- Architect re-reviewed the final locking and migration contract and found no
  code blocker, while requesting the legacy-key policy be documented.
  Security review found and prompted a fix for cross-workspace replay of a
  legacy tombstone with unknown owner. Such tombstones now block a matching key
  globally within their resource type; this fail-closed choice may deny another
  account reusing that exact key. Security re-review found no remaining
  confirmed finding in the bounded D033 scope. Product Owner accepted the D033
  API criteria against the supplied test evidence, without assessing UI.
- M2 remains open: more useful sourced research, prominent Today progress, and
  replanning are still required. Validate M3's three reusable scenarios, deliver
  project Communications in M4, and complete M5 release checks. Environment
  backup retention and hosted behavior remain unverified. No remote deployment
  or live provider action has run for this pivot.


## Founder AI Team pivot — Milestone 0 complete locally, 2026-12-05

- The 2026-12-05 handoff is the current product direction. The existing app is
  still executive Communications. Retain/adapt/retire mapping is in
  `docs/pivot-map.md`; the brief, shared rules, role instructions, and stale
  README/operations claims have been reconciled. Existing records, routes,
  resource names, and dev URL are preserved.
- Product Owner, Architect, Security Reviewer, and Azure/DevOps bounded Codex
  subagents read the corresponding repository role files and returned read-only
  assessments. These were Codex delegations, not Copilot named custom-agent
  calls. Their shared requirement is explicit project/resource authority before
  new work or tools, while preserving the exact Communications approval path.
- `git status --short` was clean before edits. The first attempted full verify
  command with `-CreateLocalDb` failed its documented CI-only instance guard.
  `./scripts/verify.ps1` against `ERIOS-Development` then passed: restore,
  .NET format, zero-warning solution build, 137/137 real-SQL API tests,
  60/60 provider tests, offline OpenAPI comparison, frontend format/type,
  90/90 frontend tests, production build, and generated-client synchronization.
- `./scripts/start-local.ps1` booted API and Vite, but the first
  `./scripts/smoke.ps1` failed at demo login with HTTP 500 because the existing
  local development DB lacked `EmailVerified` and `OidcIdentityKey`. After
  stopping only the launcher-owned processes, `start-local.ps1 -Migrate -Seed`
  applied the explicit local migration and synthetic seed. The rerun of
  `smoke.ps1` passed all 14 SQL-backed workflow assertions. The first Chromium
  run passed 9/10; the audio test remained queued because the separate Worker
  was not started by the API/Vite launcher. With the Worker running, that
  focused scenario passed, then the full Chromium suite passed 10/10. The
  launcher and Worker were stopped; ports 5173/5180 have no listener. Existing
  local records were not bulk-deleted.
- Azure read-only check: dev Container App latest ready revision
  `ca-aibrand-swc-api-dev--0000006`, provisioning succeeded. Public
  `/health/live` and `/api/session` returned 200. The live source commit,
  authenticated workflow, and pivot are not verified.
- `git diff --check` passed for the cleanup. Local Bicep compilation passed for
  the subscription/workload files and dev/prod example parameters. Milestone 0
  is local-only; the current live source commit and authenticated hosted journey
  remain unknown.
- Product Owner acceptance review found stale Copilot guide and operations
  statements plus an implicit retire/defer choice. Those docs were corrected
  and the retire/defer condition is now explicit in `docs/pivot-map.md`. These
  final edits are documentation-only; the application checks above were run on
  unchanged application code. A final `git diff --check` passed.
- Next: stabilize the Milestone 1 API/data contract, then implement the text
  intake to two persisted projects and Today with project authorization. Voice,
  documents, and read-only connections follow within Milestone 1. No remote
  deployment or push in this turn.

## Spoken profile and interview website references — 2026-12-05

- Added consented Speech transcription to profile creation, an admin-scoped
  upload endpoint, and API authorization tests. Local real-SQL focused API
  tests passed 3/3 and the full API suite passed 137/137; live
  microphone/Speech behavior is unverified.
- Traced the dev interview HTTP 503 to Foundry rejecting `max_tokens` for
  `gpt-6.1-sol`. A synthetic live request with `max_completion_tokens`
  succeeded, and the adapter now sends that parameter. Provider wire tests
  passed. The deployed application still needs a dev rerun.
- A saved interview URL can be handed to Intelligence by an authorized editor.
  The dev curated-host list approves `www.haritikagroup.com`; HTML is ingested
  as one attributed, undated signal for review. Entry in an interview does not
  fetch the URL. Live worker ingestion has not been run. No new model or GitHub
  variable is needed for these changes.
- Provider tests passed 60/60; frontend tests passed 90/90. Frontend contract,
  format and production build checks passed, and dev/prod example Bicep
  parameters compiled. The temporary LocalDB test instance was removed.

## Dev session failure — 2026-12-05

- The live dev API revision and migration Job succeeded. External
  `/health/live` and `/health/readiness` returned 200, but `/api/session`
  returned 500 and the app could not load its workspace. Console logs
  reported `InvalidOperationException` for the failed request. The session
  handler first creates an antiforgery token; ASP.NET Core rejects this with
  that exception when its secure-cookie policy sees plain HTTP. Container
  Apps terminates HTTPS at ingress and forwards the original scheme. The
  container TCP table showed ingress peers `100.100.0.22` and
  `100.100.0.45`, while the app trusted only `10.90.0.0/23`, the delegated
  ACA VNet subnet. The runtime Bicep now has a distinct
  `proxyTrustedNetwork` value, set to `100.100.0.0/16` for dev. This is a
  diagnosis from request flow and observed peer addresses, not a captured
  stack trace. The dev workflow must be rerun and `/api/session` must return
  a CSRF token before the live issue is considered fixed. The deployment
  script now fails if that check does not pass. Prod proxy addresses are
  unverified and must be observed before prod runtime deployment. Local Bicep
  compilation and PowerShell parsing passed. Azure group validate succeeded;
  what-if predicted three runtime resources to deploy and 31 existing
  resources to ignore. The preview did not apply any changes.

## Dev pipeline update — 2026-12-04

- The latest GitHub run built both images, but bootstrap ARM deployment failed
  while provisioning the API and both jobs. Live Container Apps system events
  showed the API image pulling and starting, followed by HTTP 400 on both
  health probes and repeated liveness restarts. The app allows only its public
  FQDN; Container Apps probes use the pod IP unless given a `Host` header.
  Runtime Bicep now sets the public FQDN as the probe Host. The bootstrap
  readiness probe uses `/health/live` until the migration Job succeeds, then
  switches to SQL-backed `/health/readiness`. Local Bicep compilation,
  PowerShell parsing, compiled probe inspection and live Azure validate/what-if
  passed without applying the revised deployment. Both jobs remain in Failed
  provisioning state with no persisted identity, image or registry fields; ARM
  returned no specific cause and system logs yielded no job events. Their
  behavior must be checked on the next GitHub run. No migration or readiness
  success has been observed.
- GitHub dev verification run `47408745960` passed 134 API and 58 provider
  tests, then failed one of 88 frontend tests. The recorded-file upload test
  checked preview URL revocation immediately after the uploaded status appeared;
  React cleanup can complete after that status render. The assertion now waits
  for the expected revocation. Five focused local runs and the full 88-test
  frontend suite passed; the GitHub deployment path still needs a rerun.
- The GitHub rerun reached ACR build `dt2` and correctly reported a failed API
  image build. Azure's saved raw log shows the frontend stage completed, then
  `dotnet restore` failed: `global.json` requests SDK `10.0.302`, while the
  floating `mcr.microsoft.com/dotnet/sdk:10.0` image had `10.0.404` and cannot
  roll back to the `10.0.3xx` feature band. Both Docker build stages now use
  `sdk:10.0.302`; the public registry reports that tag and a Linux amd64
  manifest. The verification script now rejects SDK tags that differ from
  `global.json`; its matching and mismatched cases passed locally. API/Worker
  image builds and runtime deployment need a GitHub rerun.
- The latest GitHub dev run passed local verification and Azure OIDC login, then
  Azure CLI on the Windows runner crashed while streaming an ACR build log:
  cp1252 could not encode a checkmark character. The CLI exception does not
  establish whether the remote API build eventually succeeded. The workflow now
  uses `az acr build --no-logs` for API and Worker; Azure CLI polls each run and
  fails on an unsuccessful terminal status before resolving image digests. The
  step also sets `PYTHONIOENCODING=utf-8`. Local YAML and PowerShell parsing
  passed; the corrected ACR and runtime deployment path need a GitHub rerun.

## Dev infrastructure update — through 2026-12-02

- The GitHub dev deploy run reached `azure/login` but Entra rejected its OIDC
  token: GitHub presented the immutable subject
  `repo:NiteshSharm@14062718/PRBrand@1479233108:environment:dev`, while the
  Azure credential used the older name-only subject. Updated
  `infra/github-dev-identity.bicep`; Azure validate/what-if and create
  succeeded. Read-back confirmed the exact immutable subject, issuer and
  audience, then the obsolete name-only credential was removed. The next
  GitHub run is needed to verify actual token exchange and later stages.

- GitHub dev verification failed before restore because the runner resolved
  .NET SDK `10.0.303` while `verify.ps1` demanded `10.0.302` exactly.
  `global.json` already uses `latestPatch`, so the verification and local
  startup guards now accept stable SDK `10.0.302` or a later `10.0.3xx`
  patch, rejecting older versions, a different feature band and previews.
  The GitHub rerun cleared this gate, passed 134 API tests, 58 provider tests,
  and OpenAPI comparison, then failed Prettier on four HTML/CSS/MJS files.
  Local Prettier passes; GitHub's Windows checkout was missing LF attributes
  for those extensions. `.gitattributes` now forces LF for them. The next
  GitHub run after this change remains unverified.

- 2026-12-02: added a manual GitHub `Deploy dev` workflow, checked-in
  nonsecret dev JSON, ACR image build by digest, staged runtime deployment,
  migration execution and readiness probe. The dev GitHub federated managed
  identity was deployed with scoped Reader, Container Apps, Jobs, ACR and
  identity-operator roles. GitHub federation and the workflow have not been
  executed from GitHub yet. No additional GitHub variable/secret is required.
- Dev startup now permits private Blob-persisted Data Protection keys without
  Key Vault wrapping only when `Deployment__Environment=dev`. A focused policy
  test and Bicep compilation are being checked. The production path remains
  Key Vault protected. This removes the missing Key Vault key from the dev
  deployment prerequisites; it remains a production prerequisite.
- Dev Speech custom domain is now configured on the existing resource as
  `https://branding-speech.cognitiveservices.azure.com/`; Azure read-back
  confirmed it succeeded. The earlier proposed new name is discarded. Dev
  remains blocked on SQL contained-user bootstrap. An idempotent
  `infra/dev-sql-users.sql` is prepared for an
  Entra SQL administrator to run through a private network path. No runtime
  has been deployed.
- After updating the dev JSON and Bicep example to the existing Speech domain,
  Bicep compilation and live runtime ARM validate/what-if passed again. The
  preview still predicts three runtime resources to create and no foundation
  changes; no resources were deployed by this preview.
- Verification in this turn: isolated backend SQL regression passed 1/1;
  isolated frontend capture regression passed 1/1; full frontend suite passed
  88/88; new Data Protection policy tests passed 5/5. The previously failing
  backend format gate reported 6,859 whitespace diagnostics in 59 C# files;
  the formatter changed 21 files and a subsequent format verification passed.
  Full local CI verification passed its backend segment: 134/134 real-SQL API
  tests, 58/58 provider tests, Debug build and OpenAPI comparison. The full
  script then stopped at Prettier: seven existing frontend files needed
  formatting. They were formatted; a direct rerun passed Prettier, TypeScript,
  88/88 frontend tests, production build and generated API type sync. The
  entire script was not rerun after this correction. Bicep compilation passed for
  subscription/workload and dev/prod examples. Live dev runtime ARM validate
  and what-if succeeded with placeholder image digests, predicting three
  runtime resources to create; no runtime resource was deployed.
- The observed local `npm ci` took about 24 minutes. CI, dev deployment and
  artifact-preparation verification jobs now allow 90 minutes and use the
  npm lockfile cache. Actual GitHub runner timing remains unverified.

- 2026-12-02: owner supplied the `branding-app` client and Key Vault secret
  names. Azure read-back matched the app/object IDs, single-tenant audience,
  and exact dev callback. Secret metadata confirmed it exists and is enabled;
  no value was read. Dev example/local Bicep parameters now include the
  tenant-specific authority, client ID and secret name; local compilation
  passed. The app registration has no optional ID-token claims configured, so
  the application's required `email_verified=true` claim remains a live
  sign-in verification gap. No runtime was deployed.
- 2026-12-02: the dev Key Vault now has public network access enabled with one
  IP allow rule, a manual change outside Bicep. Its template still declares
  private-only access. Review this drift before the next deployment, which
  would close the public route and remove that allow rule.

- Added subscription-scope `infra/subscription.bicep`, dev/prod example
  parameters, standard `dev`/`prod` names and staged deployment script. Local
  Bicep compilation and live Azure validation/what-if passed for dev foundation.
  The first foundation create failed at the Key Vault Data Protection key
  (`ForbiddenByConnection`). Automatic approval review rejected enabling the
  trusted Azure services bypass. A retry with that key deferred succeeded.
  Prod is compiled but not deployed at the owner's request.
- The dev foundation now contains SQL database, private Storage/queues, Key
  Vault, ACR, monitoring, VNet/private endpoints, Container Apps environment,
  and API/Worker/migration identities. The `data-protection` key is absent;
  the dev private-Blob exception permits runtime without it. Prod still
  requires a protected key ring.
- The optional provider-role stage targets existing `ai-foundry-branding`
  (cross-resource-group) and `branding-speech` accounts without modifying the
  accounts. Live Azure validate/what-if and create succeeded. Read-back showed
  two `Cognitive Services OpenAI User` and two `Cognitive Services Speech User`
  assignments for the API/Worker principals. The Key Vault still has
  `publicNetworkAccess=Disabled`, `defaultAction=Deny`, `bypass=None`; SQL and
  Storage public access are disabled; all four private endpoints succeeded.
- Dev runtime is not deployed. Remaining inputs are the OIDC verified-email
  claim test, private SQL contained users, immutable API/Worker image digests,
  and successful migration plus
  synthetic provider/auth smoke checks. Foundry account and Speech S0 are
  existing resources; `branding-speech` now has its custom subdomain.
- Azure owner supplied the existing `erio-dev-sql-admins` group object ID,
  `gpt-6.1-sol` deployment/version `2026-09-29`, and Speech S0 resource
  `branding-speech` in Sweden Central. The example dev parameters now include
  the SQL ID and model deployment name. Microsoft's current model catalog lists
  Chat Completions and structured outputs for this model, but the installed
  Azure.AI.OpenAI 2.1.0 adapter has not been exercised against it. The supplied
  Speech regional endpoint does not meet the adapter's required custom-domain
  endpoint for managed-identity authentication; the account's custom-domain
  endpoint was later confirmed and entered in the dev parameters.
- Azure owner supplied tenant/subscription IDs, `rg-aibranding`, Sweden Central,
  and existing `ai-foundry-branding` / `ai-foundery-aibranding-proj` in
  `rg-ai-foundery-aibranding`. The dev Bicep example now uses these known values
  and the Azure OpenAI **root** endpoint. The supplied `/openai/v1` URL is not
  accepted by the current `AzureOpenAIClient` adapter. Example Bicep parameters
  recompiled after this edit. The copy-to-`.local` `using` path and CLI deployment
  command in the infra runbook were corrected. No live Azure access was available.
- Still needed for hosted dev: Speech custom-domain endpoint and locales,
  OIDC choice/client details and verified-email behavior, a private SQL/Key Vault
  bootstrap path, immutable images and live RBAC/SQL grants. Cost/policy design
  is deferred at the owner's request.

- Authored `infra/main.bicep`, network/foundation/runtime modules and example dev
  parameters. Local `./scripts/validate-infra.ps1` compiled both successfully.
  The foundation includes private SQL/Blob/Queue/Key Vault networking, isolated
  identities, ACR, monitoring and ACA; runtime is gated behind `deployRuntime`.
- Added API/Worker Dockerfiles, API static-site serving, trusted proxy handling,
  private Blob/Key Vault protected cookie keys, API Azure Monitor export, and an explicit hosted migration
  CLI/manual Job. API Release build passed. No Docker engine was available to
  build or run images. No remote repository was changed.
- A fresh frontend build exposed one missing `SafeSourceLink` child; fixed it.
  Debug OpenAPI was regenerated into `contracts/openapi.json` and the typed web
  client; `npm.cmd --prefix web run api:check` and the web build then passed.
- API Release build and publish, Worker Release publish, scoped `dotnet format`
  check, Bicep/example-parameter compilation and packaged static-site HTTP checks
  passed. The packaged API returned HTML for `/` and a UI route and a JSON 404
  for an unknown `/api` route. An unconfigured `--migrate-hosted` command refused
  to run, as intended.
- The broad SQL API suite was started outside the sandbox against the existing
  project LocalDB, then stopped after multiple failures in saved application
  flows. It exposed stale migration-count assertions and several unexplained
  `500 requestFailed` responses in access/operations tests. The migration test
  assertions and deliberate legacy-token revocation expectation were corrected;
  the two targeted migration tests passed independently (one in the two-test run,
  then the other on rerun). The full SQL suite remains **not passing/not completed**.
  Investigate the 500s before hosted validation; no claim of application release
  health follows from the infra checks.
- `npm.cmd --prefix web test` was stopped after two failures in the saved capture
  auto-polling and private-grant UI tests; it did not reach a full-suite result.
  These failures are separate from the dev Bicep/API packaging verification.
- Before live dev deployment: select subscription/region/budget, OIDC provider,
  compatible model/Speech resources, private SQL bootstrap path, retention policy,
  approved feeds and immutable images. Run Azure what-if, grant SQL/provider roles,
  add the OIDC secret from a trusted network, then run the migration Job and
  authenticated synthetic smoke. Hosted checks remain unverified.

The older stop-state notes below describe the previous handoff and are preserved
as history; they do not describe the current infrastructure file inventory.

## STOPPED at the user's request

This section supersedes the older chronological progress below.

- Remaining agent acknowledged stopping; saved work is preserved and it reported
  no owned processes running. Lead stopped final verification command `228`.
  Browser helper ports had no listeners at the handoff check.
- **Not accepted as a complete release.** Earlier independent baseline: 75 SQL
  API, 56 frontend, 58 provider tests and five browser scenarios passed.
  Newer capture/generation/monitoring/operations integration is not certified by
  those counts; final regression/type/browser checks were interrupted.
- Backend saved migration `20261201105051_IntelligenceAndOperations` and reported
  13 focused SQL tests plus one metric rerun passing; no partial migration or
  observed compile blocker in its handback. Five formatting failures remained.
- Lead saved final generation/internal-memo/erasure UI/API work, removed temporary
  Capture DTO mirrors and fixed required transcription idempotency headers.
  Normal OpenAPI/client regeneration and final builds/tests are still required.
- Invitation authority-floor migration and new security regressions are saved;
  final executed mutable-email/both-order evidence and independent closure remain
  pending. Buffer's full application connection/handoff workflow is unfinished.
- **No Bicep files, no `infra/`, no Azure deployment.** Existing workflows are
  build/artifact preparation only. Bicep CLI availability is not IaC validation.
- The exact resources, existing configuration keys, required identifiers and next
  chat prompt are in [the manual Azure handoff](manual-azure-handoff.md).

**Next action:** resume in a fresh Lead Developer chat with that handoff, first
stabilizing the saved local implementation, then approved infrastructure work.

## Current state

Full-release scope is saved in [the brief](product-brief.md). The user explicitly
requires **SQL Server, not PostgreSQL**; provisional SQLite is also superseded.
The local first slice is a milestone, not release completion.

Completed:

- Initial inspection found only team/docs, with no application, CI, or Git
  repository. The application and build workflows are now implemented below;
  no Git initialization/commit, unrelated cleanup, or user-setting change occurred.
- Preserved the original six-agent setup and expanded it to seven with hidden
  Azure/DevOps Engineer. Updated role/shared instructions for the full release.
- Recorded stable .NET 10 SDKs, Node 22.15.0/npm 10.9.2, and Azure CLI 2.93.0.
  Docker and standalone Bicep were not found on PATH; no installation attempted.
- Original six-definition static checks passed before this expansion; current
  seven-definition PowerShell static validation also passed: exact fields, names,
  targets, picker/model-invocation settings, tool lists, and nonempty bodies.
  All 15 relative documentation links and handoff anchors resolved. SQL Server
  requirements were checked in the brief, shared rules, delivery state, README,
  and responsible agent definitions. These are not runtime schema/tool checks.

Activation and environment progress:

- All six specialists now appear in the native named delegation inventory.
  Product Owner, Architect, Security Reviewer, and Azure/DevOps Engineer were
  actually invoked and returned initial read-only reports. This supersedes the
  earlier cancelled calls; no generic workers were substituted.
- Product Owner returned first-slice and full-release acceptance gates. Architect
  and Security Reviewer specified role/private-data/workflow/concurrency boundaries.
  Architect and Azure/DevOps compared hosting and favored Container Apps plus Jobs
  with Azure SQL, subject to later authorized environment/cost decisions.
- Created an isolated `ERIOS-Development` LocalDB instance and connected with sqlcmd.
  SQL reported Express Edition 17.0.4025.3. The user's existing instance was not
  started or altered. Added stable .NET SDK pin and local artifact/secret ignores.

Active:

- Lead unblocked the contract foundation after the backend task spent more than
  ten minutes without a new action. The agent returned idle with no active tool
  blocker; its eight unfinished DTO files were removed as explicitly requested,
  rather than integrated as a second incompatible contract.
- The authoritative first-slice contract is now
  [the shared DTO project](../src/Erio.Contracts/EditorialContracts.cs) and
  [the HTTP contract](http-api.md). `dotnet build src\Erio.Contracts\Erio.Contracts.csproj
  --nologo --verbosity minimal` passed with zero warnings/errors.
- New bounded Backend Developer and Frontend Developer assignments are implementing
  the saved first-slice contract in disjoint application/web paths. Azure/DevOps
  Engineer is implementing local verification/start scripts, build/artifact CI,
  and operational/hosting docs, without provisioning or unapproved IaC generation.
- Lead implemented the independent provider library with deterministic and
  Foundry generation, structured-output validation, Speech fast transcription,
  scoped local/Azure audio storage, Azure Queue transport, and draft-only Buffer
  OAuth/transport, plus bounded curated feed ingestion with DNS/socket pinning.
  Provider tests progressed from 12 to 44 to 48 to 53 passing cases. Lead-owned projects
  also passed `dotnet format --verify-no-changes` with scoped includes. Live services and
  application integration are not verified. See [provider verification](providers.md).
- Backend first-slice API and migrations are implemented. Lead reviewed the actual
  source and independently ran `dotnet test tests\Erio.Api.Tests\Erio.Api.Tests.csproj
  --nologo --verbosity minimal --blame-hang-timeout 120s`: 18 passed, zero failed/
  skipped, real SQL Server. New-profile grant setup is still an integration gap,
  so this does not establish the entire first-slice browser acceptance gate.
- Backend is implementing the Access module: organizations/workspaces/members/
  verified invitations/OIDC onboarding/private grants and explicit new-profile
  editorial role assignment. It owns the test SQL CI override and EF migrations.
- Security Reviewer returned two confirmed pre-integration findings from an
  immutable tested snapshot: OIDC identity SQL collation could alias distinct
  case-sensitive subjects (Backend Access owner is fixing exact identity binding),
  and certain ambiguous Buffer responses lacked reconciliation classification
  (Lead fixed/retested three cases). Neither enabled integration is claimed live;
  both fixes require independent re-review before release acceptance.
- Azure/DevOps returned start/verification scripts, build/artifact workflows and
  runbooks. Parser/YAML/startup checks were reported, but CI has concrete formatter,
  test-connection and generated-client synchronization blockers being fixed.
  Confirmed CI configuration-name defaults were corrected; no custom repository
  variables are needed for the standard local build.
- No complete browser workflow, GitHub execution, cloud deployment, or live
  integration test is verified for the full release. Planning reports are not implementation acceptance.

Latest integrated evidence:

- Lead independently ran frontend `api:check`, `format:check`, 28 interaction tests
  and production build successfully.
- A frozen tested-source API and built UI ran against separate synthetic
  `Erio_BrowserSlice_20261130` SQL data. Real Chromium: initially 3 passed/1 mobile
  locator failed; Lead fixed responsive locator selection and sticky-header focus
  occlusion, then all 4 passed. Desktop/mobile screenshots were inspected.
- These browser checks prove the seeded editorial/export/edit/reapproval/revocation
  journey and direct role/tenant denials, not the new-profile grant setup or full
  release. Bounded API/UI helpers were stopped after verification.
- Backend reported 53 Access tests plus 18 original tests and deterministic
  OpenAPI generation, then saved scoped-grant corrections. The agent handles were
  later cleared without a final follow-up report; Lead recovered persisted files
  and independently ran **75/75 real-SQL API tests**, zero skipped/failed.
- Lead finished persisted Access UI integration: corrected required scoped-grant
  response schema, missing import/unused test import, accidentally nested test
  registration and an ambiguous ownership-row assertion. All **56 frontend tests**
  plus generated-type/format/type/build checks passed.
- All **5 real Chromium scenarios passed together**, now including a NEW profile
  provisioned for its owner, explicit per-executive Editor/Approver assignment,
  and the entire approval/export/edit/revocation journey. One earlier pending-GET
  assertion timed out; targeted and complete reruns passed. Exact API smoke passed
  14 assertions, including UTF-8 content hashes, replay, CSRF, private/tenant denial.
  Isolated API/UI helper processes were stopped afterward.
- Owner-controlled private-reference grants, team/invitations, organization/workspace
  creation and zero-workspace onboarding UI are implemented. OIDC exact identity
  migration, heterogeneous grant protections and deactivation are covered by SQL
  tests; actual external OIDC sign-in remains unverified.
- Independent Security Reviewer is assessing frozen Access source plus previous
  OIDC/Buffer fixes. It accepted the exact-identity and Buffer-ambiguity corrections
  on source/test inspection, but found that older pending invitations could undo
  later membership withdrawal. Lead fixed the constant-email path and verified
  five direct API assertions; review identified an additional mutable-email edge.
  Stable workspace issuance counters and membership invitation floors are being
  added with the sole migration owner. Ten targeted SQL cases are written but
  not yet executed against that final model; keep this finding open.
- Capture/durable SQL jobs/separate Worker implementation is assigned to Backend
  Developer. Lead added a consented, pause/resume browser recorder with four
  focused tests passing; API/intake integration is still in progress.
- Lead implemented bounded, separately authorized internal reference and private
  library-export endpoints plus correction/deletion/reference UI; integration
  and focused checks wait for the current API export. These do not imply public
  clearance or completed retention/physical-erasure behavior.
- The deterministic matching adapter now explains source/excerpt topic connections,
  flags unknown/stale dates, and rejects foreign executive inputs. Provider tests
  pass **58/58**; scheduled SQL ingestion/matching integration is still outstanding.

**Next executable action:** review and integrate returned Capture/Job/Worker module,
connect guided interview/recording/correction UI, address independent review findings,
then complete Intelligence/Editorial/Operations release modules. Keep the current
SQL-backed editorial journey runnable; no chat restart is required.

## Delivery milestones (acceptance pending)

1. **Plan/contracts/environment:** synthesize observable acceptance criteria,
   explicit role permissions, tenant/executive boundaries, revocation, workflow/
   concurrency/idempotency contracts, retention, OpenAPI ownership, and disjoint
   implementation assignments. Verify local SQL Server setup without substituting
   SQLite/in-memory semantics. Architect and Azure/DevOps Engineer record hosting
   comparisons/cost assumptions before provisioning.
2. **Runnable first slice:** sign-in -> profile/intake -> private insight -> specific
   excerpt clearance -> manual signal -> deterministic evidence-backed draft ->
   review/approval -> exact approved-text export. Verify edit invalidation,
   persistence, private/uncleared/wrong-workspace/executive exclusion, direct API
   permission bypass denial, stale approval, and concurrency. Add real README
   dependency/run/verification commands.
3. **Accounts and capture:** organizations/agency clients, multiple executives,
   OIDC/invitations/membership/roles/switching, audited actions, accessible text/voice
   interview/notes/upload, corrected transcripts/extraction, Speech/Foundry adapters.
4. **Knowledge and intelligence:** search/filter/correct/supersede/export/delete,
   authorized internal reference, revocation invalidation and earlier-transfer audit,
   safe curated monitoring/dedup/recovery/freshness, isolated explained matching,
   angle accept/dismiss/defer.
5. **Editorial release:** LinkedIn/X/newsletter/internal memo with distinct retrieval,
   typed/voice revisions, claim-level evidence and unresolved-check gating, versioned
   review states, idempotent/concurrent-safe copy/download/optional authorized Buffer
   draft handoff, queue, time/outcome metrics, pilot scorecard with unknowns blank.
6. **Azure/GitHub/operations:** parameterized dev/staging/prod Bicep for selected
   hosting, SQL database, Blob/queue, managed identities/RBAC, Key Vault,
   observability, Foundry/Speech config/bootstrap prerequisites; OIDC GitHub
   federation, PR checks and contract sync, previews/promotions/immutable artifacts,
   deliberate migrations, health/authenticated smoke checks, recovery/rollback/
   retention/cost runbooks.
7. **Acceptance/release:** Lead reviews actual diffs and runs builds/types/tests/
   browser checks plus available Bicep/workflow validation. Product Owner assesses
   criteria, Architect reviews meaningful departures, Security Reviewer independently
   assesses sensitive boundaries. Fix/recheck release blockers. Distinguish local
   verification from live provider, staging, and production outcomes.

## External blockers and authorization

- OIDC/provider registration, Azure subscription/region/model availability, Speech/
  Foundry credentials, and optional Buffer customer connection need configuration
  and authorized verification; do not assume any is available.
- Remote repository creation, pushing, paid resource provisioning, external
  deployment, real-content transfer, and live customer-account integration tests
  require authorization. No direct publishing.
- Continue independent local work after activation when live access is blocked.
  Never invent deployment/provider success or call scaffolding a complete release.
