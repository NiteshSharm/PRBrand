# Erio web

React, strict TypeScript, and Vite serve the goal-first Chief, Today, Projects,
and the existing Communications capability. Production UI calls same-origin
/api endpoints; synthetic data belongs in tests only.

## Local use

From the repository root, start the API and Vite together:

~~~powershell
npm.cmd --prefix web ci --no-audit --no-fund
.\scripts\start-local.ps1 -Migrate -Seed
~~~

Open http://127.0.0.1:5173. Vite proxies /api to the local API at
127.0.0.1:5180. Use the same host throughout a cookie session. The demo
personas and synthetic Speech tone work only in the local development gate.
The hosted app uses configured OIDC; a missing API produces an error screen,
not fabricated success data.

## Current experience

Chief accepts text or editable speech transcription, asks for context, and
presents a reviewable project proposal. Today and Projects show authorized SQL
work. Project details include human delegation, reviewed websites, bounded
summary scans, and opt-in watches. Communications preserves its own private
capture, excerpt clearance, evidence, approval, and export journey.

The UI still needs a compact Today dashboard and a genuine agent run with a
reviewable artifact. Voice transcription is not a real-time call. See the
[current product brief](../docs/product-brief.md) and
[current work queue](../docs/backlog.md).

## API and checks

The backend exports contracts/openapi.json. The generated frontend schema is
src/generated/api-types.ts; src/api.ts consumes it. After an API change:

~~~powershell
npm.cmd --prefix web run api:generate
npm.cmd --prefix web run api:check
npm.cmd --prefix web run typecheck
npm.cmd --prefix web run format:check
npm.cmd --prefix web test
npm.cmd --prefix web run build
~~~

For browser verification, run the real local API, Vite, and deterministic
Worker, then run:

~~~powershell
npm.cmd --prefix web run test:e2e -- --project=chromium
~~~

Playwright uses the local SQL-backed API, not route mocks. Unit tests use
fixtures. Neither proves live Speech, Foundry, Google, or hosted deployment.
Server authorization remains authoritative; hiding a UI control is not a
permission check.
