# Hosting architecture

The repository's Bicep and GitHub workflow target separate dev and prod
environments. Only dev is in the current delivery focus. Read
[infra/README.md](../infra/README.md) and the actual parameter files before
changing or deploying resources; this page is an architecture summary, not a
record of past deployments.

## Current topology

- One Azure Container App serves the built React app and ASP.NET Core API on
  the same HTTPS origin. Cookie/OIDC and antiforgery remain same-origin.
- A separate Worker image runs as a scheduled Container Apps Job. SQL is the
  durable job, attempt, idempotency, and reconciliation ledger. Queue messages
  carry identifiers, not private content.
- Azure SQL holds application data. Private Storage holds audio, results where
  needed, queue messages, and the dev Data Protection key ring. The runtime
  uses separate API, Worker, and migration identities.
- Key Vault holds unavoidable secrets. Foundry and Speech use the configured
  account endpoints and scoped identity access. Application Insights and Log
  Analytics receive content-free operational telemetry.
- The dev Foundry and Speech accounts are referenced as existing resources.
  Prod parameters reference a separate Foundry account and create separate
  Speech; prod deployment is outside the present scope.

The app and Worker must recheck current project grants and source versions
before tool use and result commit. Bicep provisioning alone does not establish
OIDC, SQL migration, live model/Speech behavior, or a working founder journey.

## Deployment boundaries

- Preserve existing resource names, public URLs, SQL migrations, and
  Communications records. Use incremental Bicep with what-if review.
- Use immutable image digests, deliberate migration Job execution, API/Worker
  health checks, and authenticated synthetic end-to-end checks for dev.
- Hosted environments must reject demo authentication and local synthetic
  provider fallback. Keep separate SQL, storage, identities, provider
  credentials, and Data Protection keys per environment.
- Private SQL/Storage/Key Vault connectivity requires an approved network
  path for migrations and operator setup. A public GitHub runner does not
  automatically have such a path.
- Do not push, provision, deploy, invoke live customer integrations, or send
  real content without the user's explicit authorization.

## Verification to perform

Compile Bicep with scripts/validate-infra.ps1; run what-if before any
authorized apply. After a dev deployment, inspect the migration Job, API
readiness, session/CSRF, OIDC, Worker scheduling and late-job recovery, then
exercise the full founder journey and live provider calls with synthetic
content. Report local, hosted dev, and live-provider results separately.
Actual service availability, quotas, retention, and spend must be checked
for the selected environment before claims are made.
