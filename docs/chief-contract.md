# Chief of Staff contract — Milestone 1

Status: text, consented dictation, private document review, exact project
passage transfer, opt-in read-only Drive, Gmail and Calendar paths, editable
first-day due/priority/owner/decision flows, and explicit selected planning
inputs implemented locally, 2026-12-06. The founder website action and live
provider checks remain required before Milestone 1 acceptance.

## Account intake

- `POST /api/chief/conversations` accepts initial user text and explicit AI
  processing consent with an account-scoped `Idempotency-Key`. Replaying the same
  request returns the first conversation; reusing the key for different content
  fails. `GET /api/chief/conversations` and `/{id}` resume only the
  exact active owner account. An account with zero workspaces can use them.
- `POST /api/chief/conversations/{id}/turns` appends an immutable user turn with
  `expectedVersion` and `Idempotency-Key`. It records the turn before a bounded
  planner call. A failed planner leaves the turn and an explicit retryable state;
  it never fabricates a successful proposal. A corrective turn is appended,
  never an edit to old text.
- The planner asks for existing people, deadlines, bottlenecks, commitments,
  and delegation authority. Its response is a question or a bounded proposal
  with one or more project candidates, a first-day plan, and context items
  labelled `confirmed`, `inferred`, or `unknown`. A source reference may identify
  the user turn; no URL is fetched. Proposals are suggestions, not projects.
- `PUT /api/chief/conversations/{id}/proposal` writes a new proposal revision
  from explicit user corrections with expected conversation/proposal versions.
  It cannot grant permissions or mark inferred facts as sourced evidence.
- Planning sends only user turns and explicitly selected private passages and
  availability windows. No other workspace library, email, calendar, document,
  or typed website URL is read into an account-level conversation. Hosted planning
  requires consent and a configured Foundry
  adapter with strict structured output and semantic bounds. Local/CI uses an
  explicitly synthetic deterministic adapter. Hosted failure has no local
  fallback. Prompt/model version and aggregate status are recorded without
  logging private text.
- `POST /api/chief/dictation` and
  `/api/chief/conversations/{conversationId}/dictation` accept one consented audio
  file and a locale after account/conversation authorization and CSRF checks.
  They return text for correction in the existing intake field, without saving
  audio or a conversation turn. Only the subsequent text submission sends the
  reviewed words to the planner. Local tests use a synthetic Speech adapter;
  hosted Speech and microphone recognition remain unverified.
- `POST /api/chief/conversations/{id}/sources` accepts one bounded private
  document with an idempotency key after owner/CSRF checks before body buffering.
  `GET` list/detail stays owner-only; `DELETE` erases extracted SQL text and
  tombstones the source. UTF-8 TXT/Markdown, DOCX and text-bearing PDF are
  supported. Image/scanned PDF extraction reports 422 instead of invented
  context. The original binary is discarded. Source text does not enter planner
  input or any project without a later explicit, authorized passage selection.
- A URL in a founder turn is shown as a suggestion and stays inert. The owner
  may explicitly `POST /api/chief/conversations/{id}/websites` with consent and
  an idempotency key. Only an operator-approved HTTPS host can be fetched through
  the bounded curated reader; account/conversation authority is checked before
  the network read and again before storing a plain-text preview. A separate
  exact-version review accepts it as an owner-private `website` source or
  dismisses it. Acceptance alone does not send its text to the planner. The
  owner must select an exact source-hash-bound passage with plan-use consent;
  the planner receives that passage as `selectedExternalWebsite`, and the
  proposal labels it as external claims needing review. Commit still requires
  per-destination acknowledgement. Deleting the private source redacts the
  website record and invokes the same dependent-project invalidation as other
  selected sources. Worker marks interrupted fetches failed. Local/CI uses a
  synthetic site; the live site has not been exercised.
- `POST /api/chief/google/connect` starts a one-use, account-owned OAuth code
  flow for `drive.readonly`. The callback exchanges the code only for that
  account. `GET` and `DELETE /api/chief/google/connection` expose granted
  scopes and disconnect locally, with a separate provider-revocation result.
  `POST/GET/DELETE /api/chief/conversations/{id}/google/drive-selections` select,
  list, and remove one exact file ID at a time; import of a selected ID requires
  an idempotency key and creates a private source with Drive provenance. The
  connector does not traverse folders. Google metadata and download occur
  under an account lock with a ten-second total provider deadline so disconnect
  cannot complete while a selected-file read is still active. Live Google
  authorization and provider revocation remain unverified.
- `POST /api/chief/google/capabilities/{gmail|calendar}/connect` requests one
  separate read-only capability at a time; `GET /api/chief/google/connections`
  reports capability status. Gmail search returns bounded message IDs, preview
  reads selected headers only, and an explicitly consented import of one exact
  ID stores bounded inline plain text as a private source. HTML and attachments
  are excluded. Calendar free/busy requires an exact primary-calendar interval
  and per-range consent; it returns busy windows without event metadata. Both
  paths require the conversation owner and do not enter planner/project context
  automatically. The existing disconnect removes all local Google grants.
- `POST/GET/DELETE /api/chief/conversations/{id}/planning-passages` selects and
  revokes only an exact owner-chosen, source-hash-bound private substring with
  explicit plan-use consent. `POST/GET/DELETE .../availability-selections`
  selects either a founder-stated window or a specifically checked Calendar
  window. The Calendar selection requires fresh read consent, rechecks the
  exact range under the same account lock as its check record, and rejects busy
  results. A free/busy preview alone is inert. Check records retain busy/clear
  state, not raw event intervals; disconnect clears them and Worker clears
  expired state. Neither path establishes a standing scheduling guarantee.
- Only active selected passages/windows enter planner input. Proposal input
  manifests bind the selected IDs, and a model can cite source text only as
  `selectedSource` with the exact selected passage ID/text. A source excerpt
  cannot be laundered into a founder-confirmed turn. Selection changes fence
  stale planning results and require a new proposal. Owner conversation reads
  serialize with revocation. Each mapped destination must acknowledge the exact
  set of selected passage and availability IDs before atomic commit. Project
  lineage allows later passage/window revocation, source deletion, or Calendar
  disconnect to conservatively redact dependent project content and block first
  work while preserving unrelated projects. This internal context is not
  Communications public clearance.

## Commit and projects

- `POST /api/chief/conversations/{id}/commit` takes the current proposal
  revision, expected conversation version, explicit corrections and a
  `workspaceId` for each candidate, plus `Idempotency-Key`. The planner never
  selects authoritative workspace IDs or grants. A user with no workspace can
  create an organization/workspace using the existing Access endpoints and
  resume the saved conversation before commit.
- One SQL transaction locks the active account and conversation, then distinct
  target workspace rows in sorted ID order. It rechecks active membership and
  Admin/project-create authority for every target, validates the exact proposal
  revision and mapping, and creates Goals, Projects, immutable first PlanVersions,
  first human Assignments, creator ProjectGrants,
  audits and a commit receipt. One invalid target inserts nothing. Replay binds
  actor, conversation, revision, mappings and content; it rechecks current
  authority before returning an existing receipt.
- `GET /api/workspaces/{workspaceId}/projects` and `/{projectId}` require active
  membership plus an unexpired, unrevoked explicit project grant. Initial grant
  belongs only to the creator. A grant carries concrete read/manage/execute
  capabilities, version and optional expiry; project title or team role grants
  nothing. No new project grant confers executive private/reference, Editor,
  Approver, public clearance or export rights.
- `POST /api/workspaces/{workspaceId}/projects/{projectId}/source-passages`
  copies only an exact 1–4000 UTF-16-unit substring selected from a still-active
  source in the project's source conversation. The request names the source,
  offset/length and current source SHA-256 plus `Idempotency-Key`. The server
  rechecks the owner, active membership and project read/manage grant under SQL
  locks before transfer. `GET` lists only active copies to current project
  readers. Deleting the private source tombstones and erases its copied text in
  the same transaction. This is internal project context, not public clearance.
- `POST /api/workspaces/{workspaceId}/projects/{projectId}/websites` is an
  explicit, consented read of one URL for one active project. The caller must
  have current project manage authority. The configured source mode must approve
  the exact host; the existing curated reader checks the destination and each
  redirect against internal-network access and bounds HTTP size/time. A typed
  intake URL alone never triggers this operation. The API stages an idempotent
  request, releases SQL before fetching, then rechecks project authority before
  storing plain-text extraction. One page is shown as `pendingReview` with
  publisher and review flags; a feed or unapproved result fails. A separate
  exact-version review accepts it as internal project context or dismisses it.
  `GET` is project-read scoped. `DELETE` requires manage authority, redacts
  stored URL/text and hides the source; a stale `fetching` row becomes visible
  as failed through Worker cleanup. Website claims remain unverified external
  claims. This action never grants Communications public clearance or sends
  the page to the Chief planner. Local/CI uses a synthetic website fixture;
  live site extraction has not been exercised.
- First assignment has an outcome, time limit, and status. Its
  candidate owner is either the founder or unassigned. An authorized executor
  may claim an unassigned action with an exact version and idempotency key before
  starting it. The M1 API may start and complete a **manual** assignment with
  a supplied result; it never claims autonomous agent execution.
- Milestone 2 person delegation uses `GET /{projectId}/delegation-candidates`
  and `POST /{projectId}/assignments` under the project route. Only a current
  manager sees active members of that same workspace and may offer a bounded
  task to one of them. The idempotent offer checks the project version and
  explicitly grants that person project read/execute; existing manage rights
  are preserved. `POST .../assignments/{assignmentId}/accept|decline|start|submit`
  rechecks the owner and grant. Only an offered task can be accepted or declined;
  a submitted result awaits `POST .../review` by a current project manager,
  bound to its exact version. A change request requires a note and allows the
  owner to start another attempt. The original manual `complete` route cannot
  bypass review for delegated work. Audits hold transition metadata, not content.
- `GET /{projectId}/grants` and `POST /{projectId}/grants/{accountId}/revoke`
  are manager-only. A manager cannot revoke their own grant through this path.
  Revocation is versioned, removes the teammate from Today, and marks their
  offered or active assignments blocked; later actions fail the grant check.
  Prior submitted or approved results remain visible to authorized managers.
  These routes do not implement agent runs or research execution.
- Candidate due dates distinguish model suggestion from explicit founder
  confirmation and carry a priority reason. An optional first-day decision has
  a question and 2–4 stable option IDs. Today exposes only currently authorized
  projects and resolves a decision against its current version with an
  idempotency key.
- `GET /api/today` aggregates only projects currently readable through active
  membership and project grants across workspaces. It returns scoped project
  identifiers, first actions, real assignment states, open decisions and
  blockers. It does not expose a cached item after access is removed.

## Required checks for this slice

Direct API/SQL tests: zero-workspace conversation, other-account/deactivated
account denial, consent and provider failure preserving text, corrected proposal
revision, unauthorized workspace mapping, one bad workspace causing full
rollback, stale/concurrent/duplicate commit, project grant expiry/revocation,
wrong-project and wrong-workspace access, Today filtering, and Communications
privacy/approval regression. Browser journey: text intake, correction, two
projects and manual first assignments, sign-out/return, Today, legacy
Communications access, errors and mobile keyboard flow. Voice and connectors
get their own acceptance checks before Milestone 1 is marked complete.
