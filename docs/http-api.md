# First-slice HTTP contract

Owner: Lead Developer. Backend consumes the DTOs in
[Erio.Contracts](../src/Erio.Contracts/EditorialContracts.cs). Backend will own the
generated ASP.NET OpenAPI document; Frontend will consume generated types. Do not
silently change this contract while parallel implementation is in progress.

## Conventions

- Same-origin cookie authentication; OIDC authorization code with PKCE when configured.
  Vite proxies `/api` to the local API, so there is no cross-origin cookie workaround.
- `GET /api/session` is anonymous and returns session/config plus an antiforgery
  request token. Unsafe requests require `X-CSRF-TOKEN` plus the same-origin cookie.
  Refresh session/token after signing in or out.
- Success JSON is `{ "data": T }`, including lists (`T[]`). RFC Problem Details
  errors include `status`, `title`, `detail`, `code`, and `traceId`. Validation
  errors can include `errors`. No exception, SQL, provider-payload or private-content
  details in public errors.
- GUIDs are strings, dates are ISO-8601 UTC. Property names and enum values are
  camelCase, except `ContentFormat` is exactly `linkedin`, `x`, `newsletter`,
  or `internalMemo`.
- Mutable DTO `version` is an integer concurrency revision incremented on every
  consequential mutation. Commands include `expectedVersion`; stale is `409`
  with `code: "staleVersion"`. Draft `currentVersionId`/`currentVersionNumber`
  identify immutable content separately from the mutable concurrency revision.
- Scoped resources use `W = /api/workspaces/{workspaceId}` and
  `E = W/executives/{executiveId}`. Scope is authorized before retrieval.
  Return `404` for inaccessible scopes/resources, `403` for missing capabilities
  in an accessible scope, and `401` without authentication.
- Private and draft responses use `Cache-Control: no-store`. Pagination/limits are
  bounded on the server. No source URL is fetched just because it was submitted.
- Export requires `Idempotency-Key` (a UUID). Reusing a key with a different request
  conflicts. Replay must recheck current approval, evidence, and permissions.

## Routes and DTOs

Each response type below is wrapped in `ApiResponse<T>`. All DTO names refer to
[the shared records](../src/Erio.Contracts/EditorialContracts.cs).

| Method and path | Request | Response |
| --- | --- | --- |
| GET `/api/session` | none | `SessionDto` |
| POST `/api/auth/demo` | `DemoLoginRequest` | `AccountDto` |
| GET `/api/auth/login` | fixed same-origin return only | OIDC challenge, or explicit not configured |
| POST `/api/auth/logout` | none | `{ signedOut: true }` |
| GET `/api/workspaces` | none | `WorkspaceDto[]` |
| GET `W/executives` | none | `ExecutiveDto[]` |
| POST `W/executives` | `CreateExecutiveRequest` | `ExecutiveDto` |
| PUT `E` | `UpdateExecutiveRequest` | `ExecutiveDto` |
| GET `E/insights` | optional search/topic/status filters | `InsightDto[]`, private capability required |
| POST `E/insights` | `CreateInsightRequest` | `InsightDto` |
| PUT `E/insights/{id}` | `CorrectInsightRequest` | `InsightDto`, invalidates dependent clearances/approvals |
| POST `E/insights/{id}/delete` | `VersionRequest` | `{ deleted: true }` |
| GET `E/excerpts` | none | `ExcerptDto[]`, private capability required |
| POST `E/excerpts` | `CreateExcerptRequest` | `ExcerptDto`, initially private |
| GET `E/excerpts/eligible` | none | `PublicExcerptDto[]`, currently cleared only |
| POST `E/excerpts/{id}/clear` | `ClearanceRequest` | `ExcerptDto` |
| POST `E/excerpts/{id}/revoke` | `ClearanceRequest` | `ExcerptDto`, immediately invalidates dependencies |
| GET `E/excerpts/{id}/history` | none | `ClearanceEventDto[]`, private capability required |
| GET `E/signals` | none | `SignalDto[]` |
| POST `E/signals` | `CreateSignalRequest` | `SignalDto` |
| PUT `E/signals/{id}` | `UpdateSignalRequest` | `SignalDto`, invalidates dependencies |
| GET `E/drafts` | none | `DraftDto[]` |
| POST `E/drafts` | `CreateDraftRequest` | `DraftDto` |
| GET `E/drafts/{id}` | none | `DraftDto` |
| PUT `E/drafts/{id}` | `EditDraftRequest` | `DraftDto`, new immutable content version |
| GET `E/drafts/{id}/versions` | none | `DraftVersionSummaryDto[]`, metadata only |
| POST `E/drafts/{id}/claims/check` | `ResolveClaimRequest` | `DraftDto` |
| POST `E/drafts/{id}/submit` | `DraftCommandRequest` | `DraftDto` |
| POST `E/drafts/{id}/request-changes` | `DraftCommandRequest` | `DraftDto` |
| POST `E/drafts/{id}/approve` | `DraftCommandRequest` | `DraftDto` |
| POST `E/drafts/{id}/export` | `ExportRequest` | `ExportDto` |
| GET `W/audit` | none | `AuditEventDto[]`, admin capability |

`Start`/`Length` are UTF-16 offsets, shared by .NET and browser strings. An excerpt
is derived server-side from the exact selected insight revision and substring.
The client cannot replace it with text that was not reviewed/cleared.

## Role and evidence policy

- Admin: membership management/audit, not implicit editorial or private rights.
- Executive: own profile/private library/exact-excerpt clearance and revocation.
- Editor: assigned-executive public evidence/signals/drafts/revision/review submission/export.
- Approver: assigned-executive review/change requests/exact-version approval.
- Explicit combined roles are supported. Internal private reference requires a
  separate owner-granted permission. Organization membership is not workspace access.
- Public draft context contains only the selected eligible excerpts and signal
  passages, never the private parent insight/transcript or private profile fields.
- Signal URL alone does not establish support. Required claims start unreviewed;
  human support decisions record selected evidence and rationale. Unsupported,
  stale, contradictory, or unresolved required checks block approval.
- Edit or material evidence mutation invalidates approval. Revocation/deletion/
  correction immediately invalidates dependencies. Invalidated draft responses
  mask text/claims/evidence containing now-ineligible material rather than leaking
  it via history or cached responses.
- Use a SQL transaction/workspace guard consistently across grants, knowledge,
  draft state, approval, export and idempotent replay. Export returns only stored
  approved current text/hash, never client text or merely a previous approval.
- Internal memos require separate private retrieval and cannot use public export
  or external handoff. Their dedicated authorized internal path is a later
  contract extension, not an exception to public export validation.

## Synthetic fixtures

Exact identifiers are in `DemoIds` in the shared records.

| Fixture | Name and explicit grants |
| --- | --- |
| Organization | Meridian Communications (synthetic) |
| Workspace | Northstar Systems (synthetic) |
| OtherWorkspace | Harbor Analytics (synthetic), isolated |
| Executive | Avery Morgan, primary workspace; owned by Owner |
| OtherExecutive | Jordan Ellis, same workspace; not assigned to Editor/Approver |
| ForeignExecutive | Casey Chen, other workspace |
| Owner | Avery Morgan: executive+editor+approver, own executive only |
| Editor | Sam Rivera: editor, primary executive only |
| Approver | Quinn Taylor: approver, primary executive only |
| Admin | Alex Brooks: admin only, primary workspace |
| Outsider | Casey Chen: other workspace only |

The demo list is anonymous only when the explicit local Development auth gate
passes. No identity/role header is accepted. Demo mode is unavailable hosted,
never a fallback for broken or missing OIDC.

## Extensions

The full release remains in [the brief](product-brief.md). Add typed routes for
accounts/invitations, interviews/audio/jobs/providers, internal knowledge access,
curated sources/matching, handoff, queue, and scorecard as bounded modules after the
first slice. Backend must surface unconfigured providers explicitly and must not
claim synthetic arbitrary-audio output is transcription.

The additive release DTOs are in
[ReleaseContracts](../src/Erio.Contracts/ReleaseContracts.cs). They do not change
the first-slice records. These additional endpoints are agreed implementation
targets, not a claim that routes are already implemented:

| Method and path | Request | Response |
| --- | --- | --- |
| GET `/api/organizations` | none | `OrganizationDto[]` |
| POST `/api/organizations` | `CreateOrganizationRequest` | `OrganizationDto` |
| POST `/api/workspaces` | `CreateWorkspaceRequest` | `WorkspaceDto`, admin-only initial grant |
| GET `W/members` | none | `MemberDto[]`, admin |
| PUT `W/members/{accountId}` | `UpdateMemberRequest` | `MemberDto`, admin |
| GET `W/invitations` | none | `InvitationDto[]`, admin |
| POST `W/invitations` | `CreateInvitationRequest` | `CreatedInvitationDto`, token returned once |
| POST `W/invitations/{id}/revoke` | `VersionRequest` | `InvitationDto` |
| POST `/api/invitations/accept` | `AcceptInvitationRequest` | `WorkspaceDto`, verified recipient only |
| GET `E/private-access` | none | `PrivateAccessDto[]`, executive owner |
| PUT `E/private-access` | `SetPrivateAccessRequest` | `PrivateAccessDto`, executive owner |
| POST `E/internal/query` | `InternalQueryRequest` | `InternalAnswerDto` |
| POST `E/internal/generation-jobs` | `CreateInternalDraftRequest` plus `Idempotency-Key` | `202 JobDto`, private retrieval and editorial grant |
| POST `E/internal/drafts/{id}/export` | `ExportRequest` | `ExportDto`, internal-only artifact |
| GET `E/interviews` | none | `InterviewDto[]`, private capability |
| POST `E/interviews` | `CreateInterviewRequest` | `InterviewDto` |
| POST `E/interviews/{id}/turns` | `InterviewTurnRequest` | `InterviewDto` |
| POST `E/interviews/{id}/state` | `InterviewStateRequest` | `InterviewDto` |
| POST `E/interviews/{id}/accept` | `AcceptInterviewRequest` | `InsightDto`, new private material |
| GET `E/recordings` | none | `RecordingDto[]`, private capability |
| POST `E/recordings` | multipart `file`, `consentToProcessing=true` | `RecordingDto` |
| POST `E/recordings/{id}/transcribe` | `VersionRequest` | `JobDto` |
| PUT `E/recordings/{id}/transcript` | `CorrectTranscriptRequest` | `RecordingDto` |
| POST `E/recordings/{id}/accept` | `AcceptRecordingRequest` | `InsightDto`, new private material |
| POST `E/recordings/{id}/delete` | `VersionRequest` | `{ deleted: true }` |
| POST `E/generation-jobs` | `CreateDraftRequest` plus `Idempotency-Key` | `202 JobDto`, selected provider, no silent fallback |
| POST `E/drafts/{id}/revision-jobs` | `ReviseDraftRequest` plus `Idempotency-Key` | `202 JobDto`, exact base version |
| GET `E/jobs` | none | `JobDto[]`, capability-filtered metadata |
| GET `E/jobs/{id}` | none | `JobDto`, including nullable resultVersionId |
| POST `E/jobs/{id}/retry` | `VersionRequest` plus `Idempotency-Key` | `JobDto`, no blind unknown-outcome retry |
| GET `E/sources` | none | `SourceDto[]` |
| POST `E/sources` | `CreateSourceRequest` | `SourceDto`, initially disabled |
| PUT `E/sources/{id}` | `UpdateSourceRequest` | `SourceDto`, cannot self-approve a hostname |
| POST `E/sources/{id}/run` | `VersionRequest` plus `Idempotency-Key` | `JobDto` |
| GET `E/opportunities` | none | `OpportunityDto[]`, eligible references only |
| POST `E/opportunities/match` | none | `OpportunityDto[]` |
| POST `E/opportunities/{id}/action` | `OpportunityActionRequest` | `OpportunityDto` |
| POST `E/opportunities/{id}/generation-jobs` | `OpportunityDraftRequest` plus `Idempotency-Key` | `202 JobDto` |
| GET `E/queue` | none | `EditorialQueueDto` |
| GET `E/metrics` | none | `MetricsDto` |
| POST `E/active-time` | `ActiveTimeRequest` | `{ recorded: true }` |
| GET `E/scorecard` | none | `PilotMetricDto[]` |
| PUT `E/scorecard/{key}` | `UpdatePilotMetricRequest` | `PilotMetricDto` |
| GET `W/integrations/buffer` | none | `BufferConnectionDto`, admin/editor scope |
| POST `W/integrations/buffer/authorize` | none | `BufferAuthorizationDto`, admin and configured OAuth |
| GET `/api/integrations/buffer/callback` | provider protocol callback, validated state | same-origin result redirect |
| POST `W/integrations/buffer/disconnect` | `VersionRequest` | `BufferConnectionDto`, admin |
| POST `E/drafts/{id}/handoff` | `TransferRequest` plus `Idempotency-Key` | `TransferDto` |
| GET `E/transfers` | none | `TransferDto[]` |
| POST `E/transfers/{id}/reconcile` | `ReconcileTransferRequest` | `TransferDto`, authorized manual reconciliation |

Interview state actions: `pause`, `resume`, `complete`. Completion generates
reviewable suggestions, not accepted library material; acceptance uses the
user-corrected transcript and is single-use. Source quality is 1-5; frequency is
15-10080 minutes. Only configured curated hosts or the explicitly selected local
fixture provider are approved. Opportunity actions are `accept`, `dismiss`, or
`defer` (future `deferredUntil` required). Private grants do not confer editorial
roles. Grant/role removal invalidates approvals relying on that permission.

Buffer is an optional configured adapter, never a fallback for manual export.
Any local simulator must say `mode: "deterministic"` and never imply remote delivery.
Live configuration uses a fixed official endpoint and customer-authorized
server-held credentials. Only draft creation is allowed. Reconciliation resolutions
are `confirmedSucceeded` (external ID required) or `confirmedNotCreated`; unknown
outcomes cannot be automatically re-sent. Replays always recheck current eligibility.

Scorecard metrics keep manual targets/observations separate from computed event
metrics, and unknown observations remain null. `MetricsDto.synthetic` explicitly
labels local fixture activity; it is not pilot/customer evidence.

## Release contract refinements

Architect reviewed these additive refinements after the first tested slice:

- Members return `active` and actual `scopedGrants` with executive ID, roles, and
  read-only private-reference metadata. Union `roles`/`executiveIds` remain
  compatibility summaries, not authorization. Scoped updates use top-level roles
  for Admin only and empty executiveIds; mixed representations fail validation.
  Null scopedGrants selects the legacy uniform operation, which must reject
  heterogeneous existing assignments with `409 scopedGrantsRequired`.
- An empty scoped list clears delegated editorial assignments, not ownership or
  owner-controlled private-reference grants. Explicit `active: false` deactivates
  membership; ordinary role edits cannot transfer executive ownership. Last-admin
  and immediate signoff-invalidation rules still apply. Owner-only private grant
  candidates are exposed through `GET E/private-access/candidates` as AccountDto[].
- New generation/revision/opportunity UI uses durable jobs for both deterministic
  and production providers. Keep synchronous `POST E/drafts` only in explicitly
  selected deterministic mode; otherwise return `409 asyncGenerationRequired`.
  Async creation returns Location plus the JobDto envelope. SQL is authoritative.
- Model calls run outside workspace transactions. Persist request/dependencies/
  actor/base version/provider versions atomically, claim a fenced lease, authorize
  dispatch, call the provider, then recheck permissions, all context dependencies,
  tombstones, base version and lease before committing one immutable result.
- Claim checks may include `supports` arrays of exact evidence ID/revision and
  UTF-16 substring spans/text. For paraphrases, the claim need not be contained
  verbatim; each supporting passage must be. Record reviewer/time server-side.
  Passage validation proves provenance, not semantic entailment; the human reviewer
  remains accountable. Legacy literal checks can synthesize spans. Supported
  decisions cannot override revoked/stale/contradictory eligibility blockers.
- Publication dates must remain nullable through the eventual ingestion schema;
  Atom updated time is not publication time. The current manual-signal request
  still requires a date until its coordinated persistence/DTO migration.
- Erio.Ports is SDK-free. Application/Worker depend on ports, while API/Worker
  composition selects the concrete Erio.Providers adapters.
- Authorized erasure uses a narrow scoped purge repository without disabling the
  normal immutability guard. Purge historical text/claim/evidence/instruction and
  persisted job payloads; retain non-content IDs, hashes and tombstones. Late job
  completions cannot resurrect deleted material. Physical backup/provider erasure
  depends on the configured retention policy.

These are frozen implementation targets; a contract addition is not proof that
the new behavior has been implemented or verified.
