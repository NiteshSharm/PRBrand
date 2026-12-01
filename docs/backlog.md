# Delivery log and release backlog

## Dev infrastructure update — 2026-12-01

- Authored `infra/main.bicep`, network/foundation/runtime modules and example dev
  parameters. Local `./scripts/validate-infra.ps1` compiled both successfully.
  The foundation includes private SQL/Blob/Queue/Key Vault networking, isolated
  identities, ACR, monitoring and ACA; runtime is gated behind `deployRuntime`.
- Added API/Worker Dockerfiles, API static-site serving, trusted proxy handling,
  private Blob/Key Vault protected cookie keys, and an explicit hosted migration
  CLI/manual Job. API Release build passed. No Docker engine was available to
  build or run images. No Azure resource or remote repository was changed.
- A fresh frontend build exposed one missing `SafeSourceLink` child; fixed it.
  Pending test/build outcomes and manual tenant steps belong to the current
  [dev infrastructure runbook](../infra/README.md).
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
