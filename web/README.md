# Erio editorial web — first local slice

React, strict TypeScript (`moduleResolution: bundler`), and Vite. Production code
uses only real same-origin `/api` endpoints. There are no production fixtures,
analytics, browser content stores, URL-fetching helpers, or direct publishing.

## Local use

Node **22.15 / npm 10** are sufficient. From this directory:

```powershell
npm ci
npm run dev
```

Open **http://127.0.0.1:5173**. Start the Lead-owned backend separately on
**http://127.0.0.1:5180**, following the repository setup instructions. Vite proxies
`/api` without rewriting the host; cookies and antiforgery remain same-origin.
Do not mix `localhost` and `127.0.0.1` during a cookie session.

An anonymous session supplies CSRF, local demo personas (only if enabled), and
provider configuration. Login and logout both refresh session/CSRF. No API means
an explicit error screen, not seeded UI data. Organization sign-in is shown only
when the server reports OIDC configured.

## Implemented journey

- Server-authorized workspaces/executives; capability-based editorial affordances.
- Guided private profile intake, private insight capture/search, precise
  keyboard-selectable UTF-16 excerpts, separate public context, explicit clearance,
  revocation, and clearance history. Editors use only the public-eligible list.
- Manual industry signal with source passage, attribution/date/topic and safe
  reference link. Material edits warn of dependent approval invalidation.
- LinkedIn, X, and newsletter briefs using only selected eligible evidence IDs;
  immutable draft versions, claim types, support decisions/evidence/rationale,
  review requests, change requests, and exact-version approval.
- Each claim check adopts the full returned DTO, including its **new immutable
  content version ID**. Further checks, submission, approval, and export use that
  current response, not the pre-check version. A Supported decision requires every
  selected eligible passage to contain the claim wording after whitespace
  normalization; the UI does not select all draft evidence or imply substring
  matching is independent verification.
- Editing visibly blocks approval/export until saved and freshly approved.
  Stale commands preserve unsaved text, require server reload, and offer an
  explicit comparison/rebase when the content version changed. Server invalidation
  clears locally held draft text. Scope/auth changes unmount prior content.
- Copy/download reauthorizes export on every explicit click, sends no text, and
  uses only `ExportDto.text`. Failed retries retain a UUID idempotency key for the
  same request/action. Receipt mismatches block transfer. Previous exports are
  warned about when the API reports them.

Internal memos are labelled unavailable in this public path, and cannot be
exported here even if an internal draft is returned. Voice, interviews, invitations,
monitoring, queue/scorecard, and optional Buffer are intentionally deferred.
Nothing claims deterministic fixtures verify live Azure transcription/generation.
Save each step to resume on the server. Unsaved content is memory-only and is
discarded when switching executive/workspace or leaving a page; a reload/close
warning is provided for text forms.

## Contract ownership / generated types

Lead owns `../docs/http-api.md` and `../src/Erio.Contracts/EditorialContracts.cs`.
The backend-produced `../contracts/openapi.json` supplies
`src/generated/api-types.ts`. Application DTOs in `src/api.ts` alias its schemas;
there is no parallel handwritten first-slice DTO model. No additive release routes
are implemented.

```powershell
npm run api:generate
npm run api:check
```

These `.mjs` commands use `openapi-typescript` (no native Node TypeScript) and
write/check only `web/src/generated/api-types.ts`. They fail explicitly if the
Lead/backend document is missing or has no usable paths/schemas. Run synchronization,
type, and build checks after the Lead-owned document changes.
`api:check` regenerates the schema in memory, checks the generated file for drift,
and runs `tsc -b` against its actual API-client/UI consumers. It does not merely
compare an unused output file. Lead can regenerate again after Access adds routes;
the first-slice UI does not call those later routes.

Remaining source-document gaps, raised to Lead:

- Generated int32 fields accept `number | string`, while the agreed HTTP wire
  contract is integer-only. Commands reject non-integer revisions/offsets instead
  of silently coercing them or sending strings.
- Generic generated response envelopes permit null data, unlike the usable
  success payloads described by the HTTP contract. The transport rejects null
  success data explicitly, rather than filling it with samples or empty lists.

Lead confirmed that **profile creation is Admin-only** in the current backend.
The first-slice UI creates a profile owned by the signed-in Admin account;
selecting another owner needs the later Access module. Creation grants the owner
**Executive only**, not Editor or Approver. The UI uses only the returned
capabilities and explicitly shows the blocked new-profile editorial journey.
It does not synthesize grants or treat profile persistence as a complete workflow.
This is a Lead integration blocker pending the Access module.

Admin membership alone provides no access to an existing executive's private
content. Inaccessible E routes can return **404**, whereas an assigned Editor's
missing private capability returns **403**. Neither is converted to an empty
successful result. Human evidence decisions are offered to explicit draft/approve
capabilities; the server validates permissions, support and transitions.
HTTP 401/403/404/409 and validation errors are shown without optimistic success.

## Checks

```powershell
npm run typecheck
npm test
npm run build
npm run format:check
npm run test:e2e:list
npm run test:e2e
npm audit
```

`npm run format` runs real Prettier over the owned web tree; `format:check` verifies
it without writing. Settings respect the repository's UTF-8/LF `.editorconfig`.
Generated API types, lockfile, dependencies and build/test artifacts are excluded
by `web/.prettierignore`. The API generator alone formats its generated output.

Vitest/Testing Library use synthetic fixtures **only in tests**. Playwright uses
the real API and the agreed `DemoIds`, no route mocks. Its config starts/stops a
local Vite helper (or reuses the configured local server); the backend must already
be running with synthetic demo auth enabled and persistence ready. Browser
executables are not installed automatically. The browser journey is not live
provider validation. Run it only against the synthetic local environment.

After Lead starts the backend (local profile `http://localhost:5180`, reachable
via the existing `127.0.0.1:5180` Vite proxy target), the browser command is:

```powershell
npm run test:e2e -- --project=chromium
```

The four specs cover the seeded combined-role journey through edit/reapproval and
revocation, Editor public/private boundaries, Admin 404 scope denial and
Executive-only profile-creation blocker, and mobile keyboard/scope visibility.
Claim checks select a matching passage, await and adopt the new immutable DTO
after **each** response, and assert subsequent commands bind its version ID.
The Admin spec deliberately verifies the missing-grant blocker; it does not claim
new-profile-to-editor acceptance.

`npm run build` runs `tsc -b` before Vite. Tests and E2E code are also strict-type
checked. No root configuration, backend, docs, or workflows are owned here.
