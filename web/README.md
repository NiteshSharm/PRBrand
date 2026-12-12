# Erio web

React, strict TypeScript, and Vite serve the goal-first Chief, Today, Projects,
and the existing Communications capability. Production UI calls same-origin
/api endpoints; synthetic data belongs in tests only.

## Local use

From the repository root, start the API and Vite together:

```powershell
npm.cmd --prefix web ci --no-audit --no-fund
.\scripts\start-local.ps1 -Migrate -Seed
```

Open http://127.0.0.1:5173. Vite proxies /api to the local API at
127.0.0.1:5180. Use the same host throughout a cookie session. The demo
personas and synthetic Speech tone work only in the local development gate.
The hosted app uses configured OIDC; a missing API produces an error screen,
not fabricated success data.

## Product and open work

See the [current product brief](../docs/product-brief.md) for the intended
journey and [work queue](../docs/backlog.md) for the remaining UI and agent
execution gaps. Voice currently produces editable transcription, not a
real-time spoken call.

## API and checks

The backend exports contracts/openapi.json. The generated frontend schema is
src/generated/api-types.ts; src/api.ts consumes it. After an API change:

```powershell
npm.cmd --prefix web run api:generate
npm.cmd --prefix web run api:check
npm.cmd --prefix web run typecheck
npm.cmd --prefix web run format:check
npm.cmd --prefix web test
npm.cmd --prefix web run build
```

For browser verification, run the real local API, Vite, and deterministic
Worker, then run:

```powershell
npm.cmd --prefix web run test:e2e -- --project=chromium
```

Playwright uses the local SQL-backed API, not route mocks. Unit tests use
fixtures. Neither proves live Speech, Foundry, Google, or hosted deployment.
Server authorization remains authoritative; hiding a UI control is not a
permission check.
