# Manual Azure preparation and paused implementation handoff

## Current dev-infrastructure update (2026-12-01)

The earlier stop-state inventory below is historical. A dev-only Bicep foundation,
optional Container Apps runtime, API/Worker Dockerfiles, shared protected cookie
keys, a manual migration job, and CI Bicep compilation have now been authored.
`./scripts/validate-infra.ps1` compiled the template and example parameters
locally. **Nothing has been deployed, no container was built, and no live provider
or OIDC path was verified.** Use [the current dev infrastructure runbook](../infra/README.md)
for the owner actions and parameters. The application release backlog remains open.

## Status at the user's stop request

Implementation was stopped at the user's explicit request. Saved work is preserved.
The remaining Backend Developer acknowledged stopping and reported no owned
processes running. Lead stopped the pending final verification command. The
project's browser helper ports were also checked and had no listeners.

**No Bicep has been implemented.** There is no `infra/` directory, `.bicep`, or
`.bicepparam` file. No Azure resource was provisioned, no application was deployed,
and no remote repository was created or pushed. The existing GitHub workflows
prepare builds/artifacts; they do not deploy to Azure.

Do not treat the current worktree as an accepted complete first release.

- Earlier independently verified baseline: 75 SQL-backed API tests, 56 frontend
  tests, 58 provider tests, five real Chromium scenarios, and the exact-version
  API smoke. That browser baseline includes a new profile and explicit scoped
  grants through capture, clearance, approval, export, edit and revocation.
- Newer saved work includes capture/interviews/transcription jobs, Worker,
  internal reference/library tools, durable generation/revisions/internal memos,
  source monitoring/matching, editorial queue and measurements. Final integrated
  validation was interrupted; earlier counts do not certify these later changes.
- Backend reported 13 focused monitoring/operations SQL tests and a subsequent
  single metric test passing. Lead observed an API build and offline metadata
  export with 79 operations, but not a final complete test pass.
- The final invitation-floor regression suite, capture/RCSI cases, private-memo/
  generation/erasure tests, latest frontend integration and expanded browser suite
  need to run to completion. The typed client needs normal regeneration from the
  final committed OpenAPI; its latest file was generated from a scratch export.
- Buffer OAuth/draft transport exists and has focused fake-HTTP tests; the complete
  customer connection, consent, transfer and reconciliation application workflow
  is not complete. Live OIDC, Speech, Foundry and Buffer remain unverified.
- Container/BFF packaging, trusted HTTPS proxy configuration, persistent protected
  cookie keys, production migration execution and controlled Azure deployment
  remain work, not capabilities supplied by creating resources.

## Resources to prepare manually

These are recommendations for the agreed preferred topology, not a quotation,
authorization to spend, or a claim that capacity exists. Start with one development
environment after choosing region/budget; isolate staging and production later.

| Area | Resource | Purpose / important constraint |
| --- | --- | --- |
| Model inference | Azure OpenAI-capable resource/model deployment managed through Microsoft Foundry | One GA chat model supporting strict JSON-schema structured output can serve interviews, extraction, drafting and revisions. Confirm the exact model/version, deployment type, region and quota before creating it. |
| Foundry organization | Foundry project if desired for managing the deployment | The app does not use a hosted Foundry agent or project endpoint. No embedding model, vector index, AI Search or agent deployment is currently required. |
| Speech | Azure Speech S0 with a custom resource subdomain | Production adapter uses fast transcription `2025-10-15`, inline audio, and Entra authentication. Confirm regional/API/language availability. |
| Application state | Azure SQL logical server and Azure SQL Database | SQL Server-compatible EF Core provider, not PostgreSQL. Choose serverless versus provisioned after latency/usage sizing. Use Entra runtime identities and a separate migration/bootstrap identity. |
| Audio and notifications | GPv2 Storage account, private audio Blob container, work queue and poison queue | No anonymous audio access. SQL remains the authoritative job/outbox ledger; queue messages contain identifiers only. |
| Secrets and key protection | Azure Key Vault | OIDC/provider secrets where unavoidable; protection of persistent Data Protection keys needs application wiring before hosted use. |
| Runtime identities | Separate managed identities for API, Worker and migration execution | Grant only required AI inference, Speech, Blob/Queue, Key Vault and SQL permissions. API/worker must not receive database schema-owner permissions. |
| Container artifacts | Azure Container Registry | Stores immutable API/web and Worker images once packaging is completed and verified. Do not enable a shared registry admin password as an application credential. |
| Web/API hosting | Azure Container Apps environment and one Container App | Intended to serve built React and ASP.NET Core on one HTTPS origin. Current packaging/proxy/static hosting needs completion. |
| Background processing | Scheduled Container Apps Job running `Erio.Worker --once` | Required for due-source scheduling, SQL polling and outbox reconciliation. An optional queue-triggered Job can reduce latency; do not rely on queue events alone while notifications originate in the Worker. |
| Observability | Log Analytics workspace and Application Insights | Application exporter/alerts and content-free telemetry still need integration/verification. Resource creation alone does not wire telemetry. |
| Networking | Approved VNet/private endpoints/private DNS as appropriate | Plan SQL/Storage/Key Vault connectivity and permitted public-feed/provider egress. Do not temporarily expose private data services to every Azure service or arbitrary public runner. |
| User identity | Entra External ID or another approved OIDC provider and confidential app registration | Must support agency/client accounts and trustworthy verified-recipient claims. Register the actual HTTPS callback. |

App Service/Functions, AKS, Cosmos DB and PostgreSQL are not required by this
preferred Container Apps/Jobs/SQL topology.

### Critical Foundry endpoint distinction

The current adapter is `AzureOpenAIClient`, not a generic Foundry Agent client.
It requires:

```text
https://<resource>.openai.azure.com/
```

and the **deployment name**, not merely the catalog model name.

A project URL such as `https://<resource>.services.ai.azure.com/api/projects/...`
is not a substitute. If your selected Foundry resource only offers a different
inference surface, the next chat must deliberately adapt and test the client or
use a compatible Azure OpenAI endpoint. Model processing residency can differ
between regional, data-zone and global deployments; choose this explicitly.

## Configuration names already present

Use Container Apps settings/Key Vault references for runtime values. Do not paste
client secrets, access tokens, storage keys or credentials into chat or source.
These names are implemented configuration inputs, not evidence that hosted
deployment is complete.

| Setting | Required value |
| --- | --- |
| `ConnectionStrings__Editorial` | Azure SQL connection string using the API/Worker's managed identity; encryption enabled and certificate validation on. |
| `Generation__Provider` | `azurefoundry` for production drafting. |
| `Capture__InterviewProvider` | `azurefoundry`. |
| `Capture__Foundry__Endpoint` | Compatible Azure OpenAI resource endpoint above. |
| `Capture__Foundry__Deployment` | Exact chat deployment name supporting structured outputs. |
| `Capture__SpeechProvider` | `azurespeech`. |
| `Capture__Speech__Endpoint` | `https://<speech-resource>.cognitiveservices.azure.com/`. |
| `Capture__AudioStore` | `azureblob`. |
| `Capture__Audio__Endpoint` | `https://<storage-account>.blob.core.windows.net/`. |
| `Capture__Audio__Container` | Existing private audio container name. |
| `Capture__WorkQueue` | `azurequeue`. |
| `Capture__Queue__Endpoint` | `https://<storage-account>.queue.core.windows.net/`. |
| `Capture__Queue__Name` | Existing work queue name. |
| `Capture__Queue__PoisonName` | Different existing poison queue name. |
| `Capture__ManagedIdentityClientId` | That process's user-assigned managed identity client ID, if used. Set separately for API and Worker. |
| `Intelligence__SourceMode` | `http`. |
| `Intelligence__CuratedHosts__0`, `__1`, ... | Approved public feed hostnames, not arbitrary URLs or wildcard/internal hosts. |
| `Oidc__Authority` | Approved provider's HTTPS authority/issuer configuration. |
| `Oidc__ClientId` | Registered web/BFF application client ID. |
| `Oidc__ClientSecret` | Secure secret reference when required by the provider, never a source value. |
| `LocalDemo__Enabled` | `false` in every hosted environment. |

Register OIDC callback:

```text
https://<approved-app-host>/api/auth/callback
```

The invitation implementation requires a trustworthy validated
`email_verified=true` claim. Confirm the chosen identity provider's actual claims;
do not manufacture verification from a client email or assume every Entra
configuration supplies that claim automatically.

Production listening address/AllowedHosts, trusted forwarded headers, HTTPS
redirect/cookie behavior, persistent protected Data Protection storage and
deployment health settings must be completed and tested in the next chat.
Do not deploy the local loopback/demo settings.

## Details needed for the next chat

Provide non-secret identifiers or Key Vault secret names/references:

1. Confirm Azure tenant/subscription, environment, resource-group name, preferred
   region, permitted residency/deployment type, naming prefix and monthly budget.
2. Foundry/Azure OpenAI resource ID and compatible endpoint, deployment name,
   actual model/version, deployment type and available token quota.
3. Speech resource ID, custom endpoint, region and transcription locale(s).
4. SQL server FQDN, database name, Entra administrator/bootstrap ownership, and
   whether private-only networking is required. No database password in chat.
5. Storage account resource ID, Blob/Queue endpoints, audio container and queue names.
6. API/Worker/migrator managed identity resource IDs, client IDs and principal IDs,
   plus Key Vault URI and relevant secret-reference names.
7. OIDC provider/tenant, authority, client ID, verified-email claim behavior,
   intended users, public app domain and callback registration.
8. Retention/deletion requirements for audio, transcripts, derived data, Blob soft
   delete/versions and SQL backups; recovery objectives and approved operators.
9. GitHub repository owner/name, desired protected environments/branches and
   authorization for federation/deployment setup. No remote/push is assumed.
10. Optional Buffer later: registered OAuth client ID, callback, secret reference,
    and customer-authorized organization/channel scope. Do not supply a live token.

## Resume instruction

```text
Read AGENTS.md, docs/product-brief.md, docs/backlog.md, docs/decisions.md and
docs/manual-azure-handoff.md. The previous user deliberately stopped implementation.
Do not claim the release is complete or that Bicep/deployment exists.

First stabilize the saved work: finish OpenAPI/generated-client synchronization,
build/type/format checks, SQL invitation-floor/capture/generation/erasure tests,
and the complete browser journeys. Address incomplete frontend/private-memo/
voice-revision/Buffer integration explicitly. Preserve all user changes.

Then prepare Bicep and controlled Azure/GitHub deployment against the user's
confirmed resource plan, with explicit infrastructure-generation/provisioning
approvals. No live customer content or publishing; no deployment without authority.
Report local, staging and production verification separately.
```
