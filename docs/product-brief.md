# Executive Reputation & Intelligence OS

## Authority and outcome

This records the user's expanded full-release brief of 2026-11-30 and subsequent
explicit correction: **SQL Server instead of PostgreSQL**. It supersedes the
earlier local-only release scope and provisional SQLite choice. The original
read-only attachment has not been edited.

Build a multi-tenant workspace for private B2B executives and their communications
teams. The primary buyer is a communications lead, executive ghostwriter, or
boutique PR agency. Executives contribute firsthand insights; editors turn relevant
industry developments and cleared material into credible communications with
traceable evidence, human approval, and deliberate handoff.

Hypothesis: teams pay to reduce editorial effort while preserving authentic
executive thinking. Optimize for effort, authenticity, and traceability. Pilot
targets and observed results are separate; unknown results remain blank. No
customer results have been observed.

## First-release capabilities

### A. Workspaces, accounts, and roles

- Organizations, isolated workspaces, agencies managing multiple clients, and
  multiple executive profiles per workspace.
- Standard OIDC sign-in supporting client and agency accounts, membership
  management, invitations, and workspace switching. Document registration/config.
- Explicit workspace admin, executive, editor, and approver capabilities enforced
  by the backend, including direct API calls.
- Display active workspace and executive identity throughout editorial work.
- Audit membership, permissions, clearance, approval, export, and integrations.

### B. Executive onboarding and voice capture

- Guided intake and turn-by-turn browser voice interview covering audience,
  positioning, viewpoints, useful stories, and topics requiring review.
- Pause/resume/review, short recorded voice notes, audio upload, and an equivalent
  text/transcript path. Show processing status and recoverable retry.
- Azure Speech production transcription and Azure AI Foundry follow-ups/structured
  extraction behind provider interfaces with deterministic local/CI implementations.
- Correct transcripts and review generated profiles/extracted insights before
  they enter the working library. Default all new material to private.

### C. Executive knowledge library

- Excerpts with speaker, context, date, provenance, topic, visibility, and clearance
  history. Track current versus superseded positions.
- Search/filter/correct/export/delete and separately authorized internal reference
  answers linked to permitted excerpts, for example podcast preparation.
- Authorized explicit public clearance of a specific excerpt and clearance revocation.
  Public retrieval is limited to currently cleared material from the selected
  workspace and executive.
- Revocation immediately invalidates dependent drafts/approvals and blocks new
  exports/handoffs. Audit earlier transfers and warn external copies may still exist.
- Separate internal/public retrieval and authorization. Raw recordings/transcripts
  and private excerpts stay outside public draft inputs, publication exports,
  and routine logs.

### D. Industry monitoring and editorial opportunities

- Manual sources and scheduled curated RSS/verified-source ingestion; configurable
  quality, topics, and frequency.
- Normalize/deduplicate signals, preserve URL/publisher/publication date where
  available, show freshness and ingestion failures.
- Match signals to cleared positions/stories; explain relevance, intended
  stakeholder, and verification questions. Accept/dismiss/defer angles.
- Treat fetched content as untrusted. Prevent internal-network access, validate
  destinations and redirects, and bound payloads, retries, and timeouts.
- Share public ingestion where appropriate, never tenant-specific matching/results.

### E. Evidence-backed drafting

- LinkedIn first, plus X, newsletter, and internal memo formats through the review
  workflow. Internal memos use internal retrieval and cannot enter public handoff.
- Select angle/audience/tone/material/format; typed or transcribed voice revision
  requests create substantive draft versions.
- Claim-level external fact/opinion/anecdote distinctions, supporting public sources
  and cleared excerpts, flags for unsupported/stale/contradictory evidence. A URL
  alone is not proof of claim support.
- Production Azure AI Foundry generation behind an interface; deterministic local/CI
  providers; server-validated structured output; model/prompt version and aggregate
  usage tracking without sensitive prompt logs.

### F. Review, approval, and handoff

- Draft, in review, changes requested, approved, and invalidated states.
- Approver sees exact version, evidence, and unresolved issues. Required unresolved
  evidence checks block approval. Content or material evidence changes require
  fresh sign-off.
- Export/handoff checks current approval and evidence eligibility atomically enough
  to resist concurrent edits, retries, and repeated requests.
- Copy/download approved text. Optional Buffer draft integration uses the customer's
  authorized connection and selected destination; verify current official provider
  capabilities/authentication before implementation. Manual handoff works independently.
- Explicit user action before external transfer. No direct publishing. No real-post
  transfer or live customer integration exercise without authorization.

### G. Operations and pilot measurement

- Editorial queue for opportunities, awaiting review, approved drafts, and failed jobs.
- Capture-to-approval elapsed time, versions/draft, approval/handoff outcomes, and
  separately entered active editorial time.
- Scorecard for editorial effort, weekly executive participation, draft acceptance,
  evidence coverage, and renewal, with targets separate from observed values.
- Keyboard-accessible desktop/mobile interface, especially recording/evidence/approval,
  with loading, empty, validation, and failure states.

## Engineering and release requirements

- React, strict TypeScript, Vite; OpenAPI contracts and typed frontend requests
  synchronized in CI.
- Supported .NET LTS/ASP.NET Core modular monolith and separate worker where needed.
- SQL Server with EF Core's SQL Server provider, deployment-safe repeatable
  migrations, constraints, explicit transitions, and optimistic concurrency.
  SQL Server replaces the attachment's database choice; Azure SQL topology remains
  an architecture/hosting decision, not an authorized provisioning action.
- Azure Blob Storage for audio and a durable Azure queue for asynchronous work;
  document equivalent local dependencies via Compose or another supported setup.
- Synthetic seeds and deterministic demo; demo authentication unavailable when hosted.
- Durable tenant-scoped jobs, bounded retries, duplicate detection, visible failures,
  and reconciliation before retry after an ambiguous external outcome.
- Authenticated membership scopes queries/retrieval/blobs/jobs/caches/credentials.
  Least-privilege roles and identities, server-side secrets, no private-content logs.
- Implement/document retention and deletion across recordings, transcripts, derived
  records, indexes, and backups; verify service behavior before making claims.
- Versioned Bicep in infra/ and GitHub Actions in .github/workflows/. Architect and
  Azure/DevOps Engineer compare App Service/Container Apps and Functions/Container
  Apps Jobs before choosing hosting; compare idle cost, execution model, complexity,
  and pilot volume. Cost estimates remain assumptions.
- Parameterized dev/staging/prod isolation; modules for hosting, SQL database,
  storage/queue, identity, secrets, observability, and Foundry/Speech configuration
  or documented authorized bootstrap prerequisites. Record regional/model dependencies.
- Managed identities, least-privilege Azure roles, Key Vault where needed, and
  GitHub workload identity federation; no credentials in source.
- PR builds, type/format/tests, contract synchronization, Bicep validation, deployment
  previews, controlled promotions, immutable artifact reuse, deliberate migrations,
  app/worker health checks, and authenticated smoke tests where configured.
- Runbooks for OIDC/bootstrap/local/hosted setup, rollback, migration compatibility,
  failed-job recovery, retention/backups, and cost controls. Correlate requests/jobs
  and aggregate model/integration failures without executive content.

## Execution order and acceptance

1. Verify the seven-agent team with real named delegation. Consult Product Owner,
   Architect, and Security Reviewer; record contracts and bounded ownership.
2. Deliver a runnable sign-in -> profile -> private insight -> excerpt clearance ->
   manual signal -> deterministic evidence-linked draft -> approval -> exact
   approved-text export journey. Editing invalidates approval. Verify unauthorized,
   wrong-workspace/executive, private-input, and stale approval rejection plus
   persistence across restart.
3. Continue the remaining A-G workflows; the first slice is not release completion.
4. Complete Bicep, Actions, telemetry, config, and runbooks. Run live service tests
   only with an authorized environment and credentials.
5. Run usability/product/architecture/security acceptance; fix and recheck blockers.

Before declaring the release complete, demonstrate README-driven synthetic setup,
frontend/backend builds, automated and browser end-to-end tests, available
Bicep/workflow validation, revocation/concurrent/idempotent transfer safety,
deduplicating/recoverable scheduled ingestion, source/match inspection, and a
voice-to-corrected-transcript-to-insight path. Clearly mark live provider paths
unverified when access is missing; a fixture is not live-provider verification.

Obtain authorization before remote repository creation, pushing, paid provisioning,
external deployment, real content transfer, or live customer-account integration
tests. Continue independent local work when live access is blocked. Report local,
staging, and production verification separately; never claim an unrun deployment.

This is the preserved user scope, not a completed specialist plan or acceptance
report. Consultations, contracts, implementation, and runtime verification remain
subject to the activation gate and actual returned evidence.
