# First-slice frontend handoff — 2026-11-30

## Contract-alignment and formatting follow-up (current)

Bounded follow-up to Lead's returned backend semantics:

- Regenerated `src/generated/api-types.ts`. All first-slice request/response DTOs,
  logout's opaque result and the normalized error's base fields now consume the
  generated schemas/paths. Removed the unused handwritten generic envelope.
- Every claim check adopts the full returned DTO, including its **new immutable
  version ID** and any new claim IDs. A regression test performs two checks,
  submission, approval and export while asserting each command uses the latest
  returned row/content versions.
- Supported decisions require each selected eligible passage to contain the
  whitespace-normalized claim wording. Unrelated checked evidence is rejected;
  rationale and human review remain necessary. The real browser helper selects
  one matching/server-associated passage, never all evidence, and adopts each
  returned version before continuing.
- Corrected creation to **Admin-only**. This slice creates a self-owned profile;
  capabilities come only from the response. Executive-only new owners explicitly
  see the missing Editor/Approver-grant blocker. No Access module, grants, or
  implicit Admin private rights were invented. Admin E-scope denial is tested as
  404 in the proposed real-API browser scenario.
- Added real Prettier (`package.json` plus locked install), `format` and
  `format:check`. Web-local settings respect the repository's UTF-8/LF conventions.
  `.prettierignore` excludes generated types, lockfile, dependencies and artifacts.
  `api:check` now also compiles actual generated-type consumers with `tsc -b`,
  after regenerating in memory and checking the output for drift.

### Follow-up checks actually run

All commands ran from `C:\AIPRBuilder\web`; no backend was started or modified.

| Exact command                            | Observed outcome                                                                    |
| ---------------------------------------- | ----------------------------------------------------------------------------------- |
| `npm install`                            | Added the declared Prettier dependency and updated the lockfile; 0 vulnerabilities. |
| `npm run format`; `npm run format:check` | Passed; real formatter ran over owned handwritten files, not generated API types.   |
| `npm run api:generate`                   | Passed against the current Lead-owned OpenAPI.                                      |
| `npm run api:check`                      | Passed, including active API/UI/test type consumption via `tsc -b`.                 |
| `npm run typecheck`                      | Passed.                                                                             |
| `npm test`                               | **28 tests, 6 files passed** (59.81 s).                                             |
| `npm run build`                          | Passed; 37 modules, JS 298.81 kB / gzip 89.95 kB.                                   |
| `npm run test:e2e:list`                  | Passed; **4** real-API browser scenarios discovered.                                |
| `npm audit`                              | 0 vulnerabilities.                                                                  |

Two follow-up failures were fixed before the passing checks: Testing Library
`getByRole` does not accept Playwright's `exact` option, and a multiline passage
fixture needed a raw-text query normalizer. The initial follow-up test run was
27 passed / 1 failed; the complete rerun passed all 28.

**No new live browser run was performed in this follow-up**: backend startup is
reserved to Lead. Earlier browser command/results are preserved below and are not
relabelled as passing. After Lead keeps the synthetic API on port 5180 and port
5173 is available, run:

```powershell
npm run test:e2e -- --project=chromium
```

The four proposed real-API checks are: the seeded combined-role journey through
check-version chaining/exact export/edit/reapproval/revocation; assigned Editor
public/private and wrong-workspace denial; Admin 404 denial plus Executive-only
profile creation and its explicit editorial blocker; and mobile keyboard/active
scope visibility. New-profile-to-editor acceptance remains blocked on Lead's
later Access-module grants. No later backend-module completion is awaited here.
Lead-reported backend/provider test passes are independent evidence, not tests
invoked or claimed by this frontend assignment.

## Result and boundary

Implemented the text-first editorial journey under `web/` only: anonymous
session/CSRF, explicit demo persona sign-in and token refresh, logout/token refresh,
authorized workspace/executive switching, guided profile creation/update, private
insight capture/search, precise UTF-16 excerpt selection, public context, explicit
clearance/revocation/history, separate public-eligible evidence, manual supported
signals/material edits, public-format drafting, immutable version editing,
claim/evidence/rationale review, review/change requests, exact-version approval,
and deliberately authorized exact-text copy/download.

Production requests are real `/api` calls. Mocks are restricted to unit/interaction
tests; the Playwright suite has no route mocks. No backend, root configuration,
root documentation, shared contract, or workflow was edited. No delegation or
detached service was started. Later-release modules remain deferred.

## Initial handoff checks (previous run)

All npm commands below ran from `C:\AIPRBuilder\web`.

| Exact command                                  | Observed outcome                                                                                                                                                     |
| ---------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `node --version`; `npm --version`              | Node 22.15.0 / npm 10.9.2.                                                                                                                                           |
| `npm install` (current manifest)               | Passed after declaring the compatible advisory-fixed Vitest version. Lockfile present.                                                                               |
| `npm run api:generate`                         | Passed against the populated Lead-owned document, including the subsequently added login schema.                                                                     |
| `npm run api:check`                            | Passed on final run. All application DTOs alias generated schemas.                                                                                                   |
| `npm run typecheck`                            | Passed on final run. Strict application, interaction-test, tooling and E2E types.                                                                                    |
| `npm run build`                                | Passed on final run; `tsc -b` then Vite; 37 modules. JS 296.97 kB / gzip 89.39 kB.                                                                                   |
| `npm test`                                     | **24 tests, 6 files passed** on final run (43.78 s).                                                                                                                 |
| `npm audit`                                    | **0 vulnerabilities** on final run.                                                                                                                                  |
| `npm run test:e2e:list`                        | Passed; 3 real-API Chromium tests discovered.                                                                                                                        |
| `npm run test:e2e` — first attempt             | 3 launch failures: Chromium executable missing. No journey acceptance.                                                                                               |
| `npx playwright install chromium --only-shell` | Passed, only after the observed missing-executable failure. Installed required headless shell and its FFmpeg dependency.                                             |
| `npm run test:e2e` — retry                     | 3 failed. Port 5173 conflict/connection loss; login displayed the API-unavailable error, following tests saw connection refused. No successful full browser journey. |

Real backend probes used
`Invoke-WebRequest -Uri http://127.0.0.1:5180/api/session -UseBasicParsing -TimeoutSec 5`.
Earlier probes could not connect; one later probe returned HTTP 200. After the
interrupted browser attempt, `Get-NetTCPConnection -LocalPort 5173,5180 -State Listen`
returned no listeners. No Lead-owned process was stopped or restarted.

### Earlier failures resolved, not omitted

- Initial Vitest 3 installation audited with 3 advisory findings. Manifest changed
  to a fixed version compatible with the observed Node runtime; final audit is 0.
- `npm install` and `npm install --package-lock-only --ignore-scripts` while
  attempting Vitest 4.1.12 failed with npm 10's `edgesOut` null-graph error.
  Declaring/installing Vitest 5.1.2 succeeded; no forced audit fix or npm upgrade.
- Initial typechecks found an obsolete Vitest `minWorkers` option, then an E2E
  API-response/browser-response type mismatch. Both corrected; final checks pass.
- Expanded interaction tests under concurrent tooling load initially timed out
  with cascading assertions. Tests now use one worker, bounded 15 s timeout, and
  timer-free synthetic typing; the complete 24-test suite passed twice.
- OpenAPI initially was absent, then an empty placeholder; its first generated
  empty file was discarded. Generated schema aliases replaced temporary DTOs once
  the populated document became available. A stale-generation check also caught
  the parallel addition of the login schema; regeneration/final check passed.

## What the tests establish

Focused mocked-transport interactions cover session/token refresh, no private
requests/forms for editors, admin not being editorial authority, scope-denial
masking, backend-unavailable and validation errors, exact UTF-16 offsets/revision,
clearance/revocation/history, public-only draft inputs, unavailable internal memo,
safe source links/text rendering, unresolved required claims, selected evidence
and rationale, exact-version approval, edits requiring fresh approval, stale text
preservation/explicit rebase, denied export masking revoked content, earlier-copy
warnings, UUID reuse on failed export retries, and exact server-text-only copy.
Pending transfers are blocked after navigation/unmount or unsaved edits.

These are frontend interaction tests, **not server authorization or integrated
SQL acceptance**. The real browser spec additionally exercises direct
wrong-workspace/executive/private denial and stale/revoked export checks, but those
browser assertions were not successfully reached in this run.

## Contract assumptions / follow-up

- All DTOs now consume `src/generated/api-types.ts`; no temporary DTO block remains.
  Lead owns the source OpenAPI/records. Regenerate/check after source changes.
- OpenAPI int32 fields currently allow `number | string`; the HTTP agreement is
  integer-only. Commands reject non-integer revisions/offsets rather than silently
  coercing or emitting string revisions. Lead should align the producer schema.
- Generated generic response envelopes permit null. The transport explicitly
  rejects null success payloads, consistent with usable non-null HTTP responses.
- There is no create-profile capability flag. The follow-up now uses Lead's
  confirmed Admin-only creation policy; the signed-in account supplies owner ID.
  Creation does not imply Editor/Approver grants. Server authorization remains
  mandatory; full new-profile editorial onboarding is blocked pending Access.
- Draft/approve capabilities expose human claim decisions; the server decides
  permission and transitions. Internal memos have no public export path in this UI.
- Unsaved form text is memory-only; save to the server before switching page/scope.
  Server invalidation intentionally discards held draft text rather than preserving
  now-ineligible material. Export sends no text and never transfers a cached draft.

**Requested next action:** hold a synthetic backend on `127.0.0.1:5180` for the
duration of `npm run test:e2e`, with port 5173 available or a stable matching Vite
server. Review real desktop/mobile visuals and keyboard behavior, complete the
real API journey and denial assertions, and reconcile the schema/policy notes.
No live Azure Speech/Foundry, OIDC, Buffer, deployment, restart-persistence, or
full-release acceptance is claimed.

## Changed-file inventory (all under `web/`)

- `.gitignore`, `README.md`, `VERIFICATION.md`, `index.html`
- `.prettierrc.json`, `.prettierignore`
- `package.json`, `package-lock.json`
- `tsconfig.json`, `tsconfig.app.json`, `tsconfig.node.json`
- `vite.config.ts`, `playwright.config.ts`
- `scripts/generate-api.mjs`
- `src/main.tsx`, `src/App.tsx`, `src/Profile.tsx`, `src/Library.tsx`,
  `src/Signals.tsx`, `src/DraftDesk.tsx`, `src/DraftDetail.tsx`
- `src/api.ts`, `src/generated/api-types.ts`, `src/hooks.ts`, `src/ui.tsx`,
  `src/styles.css`
- `src/api.test.ts`, `src/App.test.tsx`, `src/Library.test.tsx`,
  `src/Signals.test.tsx`, `src/DraftDesk.test.tsx`, `src/DraftDetail.test.tsx`
- `src/test/setup.ts`, `src/test/fixtures.ts`, `src/test/server.ts`
- `e2e/editorial-journey.spec.ts`

Dependency/build/cache/test artifacts are ignored by `web/.gitignore`; they are not
source deliverables.

Behavioral follow-up files: `src/api.ts`, `src/App.tsx`, `src/Profile.tsx`,
`src/DraftDetail.tsx`, `src/App.test.tsx`, `src/DraftDetail.test.tsx`,
`src/Signals.test.tsx`, `src/test/fixtures.ts`,
`e2e/editorial-journey.spec.ts`, and the two web-local reports. Manifest/lockfile and
Prettier files provide the CI formatting checks; generated types were regenerated.
Other handwritten web files in the inventory received formatting-only changes.
