# Pivot map — Milestone 0

This map describes the checked-in application on 2026-12-05. It is not a claim
that the new Chief of Staff journey or the current dev deployment works.

| Area | Existing evidence | Treatment |
| --- | --- | --- |
| Public entry and sign-in | `web/src/App.tsx` and `web/index.html` describe an editorial desk; `Program.cs` serves the React fallback at the existing root URL. | Adapt copy and primary journey at `/`; preserve the URL, OIDC, and local-only demo sign-in. |
| Navigation and profile | `App.tsx` has nine editorial sections, defaults to Profile Overview, and requires a selected executive for most work. | Add Chief of Staff, Today, and Projects before executive selection; move existing sections under Communications without deleting access. |
| Identity and tenants | Account, Organization, Workspace, Membership, Executive, and scoped grants live in SQL; `WorkspaceGate` enforces existing workspace/executive authority. | Retain IDs and records. Add project/resource grants; a team title never grants access. |
| Capture and prompts | `CaptureService` has five fixed branding questions; interview/recording data, correction, consent, Speech, and Foundry adapters exist. | Retain old interviews as Communications data. Add a distinct goal intake conversation and reuse consent/voice plumbing. |
| Knowledge and evidence | Private insights, clearable excerpts, signals, curated sources, and matching are executive scoped. | Retain provenance and revocation. Extend context to projects and authorize each imported source separately. |
| Editorial work | Draft versions, claims, approvals, exports, internal memos, and Buffer draft handoff have dedicated guarded paths. | Retain routes and data. Enter them through project Communications later; do not copy weaker approval logic. |
| Jobs | SQL job ledger, worker, speech transcription, generation, and source ingestion exist; jobs require an executive ID. | Retain editorial jobs. Add project work runs with their own scope, owner, limit, result, cancellation and authorization checks. |
| Integrations | OIDC, Speech, Foundry, Blob/queue, curated HTTPS sources, and optional Buffer exist. | Retain; add read-only Gmail, Calendar, selected Drive, and document intake in bounded increments. Live connector behavior is unknown. |
| Tests | API SQL, provider, frontend, and Chromium editorial journeys exist. | Retain regression suite. Add direct API/project boundary and first-day journey tests. Current baseline counts are in `docs/backlog.md`. |
| Docs and delivery | `docs/product-brief.md`, `README.md`, `infra/`, and `.github/workflows/` are branding-first; dev Bicep and a manual pipeline exist. | Make the pivot canonical while retaining resource names, public endpoint, migration history, and dev delivery path. Additive migrations only. |

## Retire and defer

Retire the branding-first landing copy and default editorial navigation **when**
Chief of Staff, Projects, Today, and the Communications compatibility entry have
passed the new browser journey. Do not remove editorial routes, tables, jobs,
tests, or migration history. Defer the old editorial pilot scorecard as a
product-wide success measure; keep it visible within Communications until a
project-level metric contract replaces it. Optional Buffer and existing
executive monitoring remain available under their current grants.

## First implementation slice

1. A signed-in founder can start text intake without an executive profile.
2. The Chief of Staff asks for missing context and proposes two separate,
   reviewable projects with a first-day plan. Inferences and unknowns are marked.
3. The founder corrects the proposal and commits the two projects and one
   bounded assignment in each. Today shows their real persisted states after
   sign-out and return.
4. Existing authorized Communications records remain reachable. Wrong-workspace,
   wrong-project, stale-version, and unauthorized execution requests fail in the
   API, not just in the UI.

Voice intake, document uploads and read-only connections remain Milestone 1
requirements after this text slice. Milestones 2–5 remain open.
