# Dev Azure infrastructure

This is a **dev-only, two-stage** resource-group Bicep deployment. It has not been
run against Azure. `main.bicep` creates an isolated VNet and Container Apps
environment, private Azure SQL Database, private Blob/Queue Storage, private Key
Vault and Data Protection key, ACR, monitoring, and separate API/Worker/migration
identities. The optional runtime creates the API app, scheduled Worker Job, and
manual migration Job. It does not create a model, Speech resource, OIDC app, SQL
users, or Key Vault secret. An optional provider-roles stage grants the API and
Worker identities inference access on the existing Foundry and Speech accounts.
It does not publish content.

## Local validation

Run `./scripts/validate-infra.ps1`. It compiles the main template and example
parameters without Azure login. The CI workflow runs the same check. Docker was
not available in the authoring workspace, so the two Dockerfiles have not been
built or run as images. `Dockerfile.api` copies the built Vite site into the API's
`wwwroot`; `Dockerfile.worker` runs the finite Worker.

## Known Sweden Central dev configuration

The Azure owner supplied subscription `8d03b2a8-27a0-440c-af30-300d4dc54460`
(tenant `d69cd215-cd24-4c0b-afd3-7f029755b0b9`) and app resource group
`rg-aibranding`. The existing Foundry resource is `ai-foundry-branding` in
`rg-ai-foundery-aibranding`; its project is `ai-foundery-aibranding-proj`.
`dev.example.bicepparam` now uses `swedencentral` and the app-compatible Azure
OpenAI root endpoint `https://ai-foundry-branding.openai.azure.com/`. The supplied
`/openai/v1` URL is for another API style; this application's `AzureOpenAIClient`
rejects any non-root endpoint path. The Foundry project URL is not consumed by
the current model adapter. The owner deployed `gpt-6.1-sol` version `2026-09-29`
with deployment name `gpt-6.1-sol`. Microsoft's model documentation lists both
Chat Completions and structured outputs for this version; the Foundry portal's
Responses URL does not itself establish that the current SDK request succeeds.
This remains a live verification gap.

The SQL administrator is the existing Entra security group
`erio-dev-sql-admins` (`bc89294b-de7d-4b03-8999-a499690057ed`). The owner also
created Speech S0 resource `branding-speech` in `rg-aibranding`, Sweden Central.
Its supplied `https://swedencentral.api.cognitive.microsoft.com/` endpoint is
regional. The current Speech adapter requires the resource's custom-subdomain
endpoint (`https://<subdomain>.cognitiveservices.azure.com/`) for managed-identity
authentication. Generate/confirm that domain on the Speech resource, then set
`speechEndpoint` in the local parameter file. Do not infer the domain from the
resource name without checking the actual endpoint.

`deployProviderRoles` is off in the dev example for the initial foundation
deployment. Once the identities exist, set it to `true` to assign `Cognitive
Services OpenAI User` on `ai-foundry-branding` in
`rg-ai-foundery-aibranding` and `Cognitive Services Speech User` on
`branding-speech` in `rg-aibranding`, for both API and Worker. This modifies
only role assignments on the two existing provider accounts. The deploying
principal needs role-assignment permission in both resource groups. The runtime
must be deployed in a later operation after the role stage completes.

No live Azure resource has been inventoried. Existing names and access require
confirmation in the Azure portal before deployment. The Foundry Application
Insights resource is separate from the app Application Insights created here.

## Required choices from the Azure owner

1. Use the supplied dev subscription, `rg-aibranding`, `swedencentral` and
   `erio` prefix. Confirm the selected structured-output model is deployable
   on the existing Foundry resource and has available quota.
2. Confirm the supplied Entra SQL administrator group is in the subscription's
   tenant and includes the person who will administer the dev database from a trusted path into
   the VNet. The private SQL/Storage/Key Vault endpoints are inaccessible from a
   normal public laptop or GitHub-hosted runner.
3. Configure an OIDC confidential web application with verified-email behavior.
   Register `https://<expectedAppFqdn>/api/auth/callback`, where
   `expectedAppFqdn` is a foundation deployment output. Confirm the provider
   actually emits the validated `email_verified=true` claim needed for invitations.
4. Confirm the deployed `gpt-6.1-sol` Chat Completions path and structured-output
   request with a live synthetic probe after identity assignment. Confirm Speech
   fast transcription in the required locales and record its custom-domain root.
   The app uses the `*.openai.azure.com` endpoint, not a Foundry project URL.
5. Before enabling the runtime Worker, supply any approved RSS hostnames. The
   template's 7-day Blob soft-delete and 30-day Log Analytics retention are dev
   defaults, not a deletion SLA. Broader policy and cost decisions are deferred
   for this dev setup.

## Provisioning sequence (owner executed; billable)

1. Copy `infra/dev.example.bicepparam` to `.local/dev.bicepparam`. In the copy,
   change the first line to `using '../infra/main.bicep'`, because `using` is
   relative to the parameter file. Replace the example SQL group object ID, and
   keep `deployRuntime = false`. Register the required resource providers if the subscription has not
   already done so (`Microsoft.App`, `Microsoft.ContainerRegistry`,
   `Microsoft.CognitiveServices`, `Microsoft.Insights`, `Microsoft.KeyVault`,
   `Microsoft.ManagedIdentity`, `Microsoft.Network`,
   `Microsoft.OperationalInsights`, `Microsoft.Sql`, `Microsoft.Storage`).
2. Confirm `rg-aibranding` exists in the supplied subscription (create it in
   `swedencentral` if absent). Run a group deployment **what-if** with the
   parameter file, which already points to `infra/main.bicep`. Review region,
   names and changes. Deploy the foundation only when
   authorized. The deployment outputs identify the private services and identities.
3. Through an approved private network path, connect as the SQL Entra admin and
   create separate contained database users for API, Worker and migrator. Give API
   and Worker only `db_datareader` and `db_datawriter`; give the migration identity
   `db_owner` for deliberate schema changes. Confirm these grants in the actual
   database. Azure RBAC assignments alone do not grant SQL data-plane access.
4. Set `deployProviderRoles = true`, run a second what-if and deployment to grant
   API and Worker `Cognitive Services OpenAI User` on the existing Foundry resource
   and `Cognitive Services Speech User` on Speech. Both account names and resource
   groups are explicit parameters, not inferred from endpoint URLs. Check model
   and Speech network access from the VNet. The existing provider accounts are
   referenced, not recreated.
5. Through the private Key Vault path, store the OIDC client secret under the
   chosen name. Do not place it in Bicep parameters, GitHub variables, logs, or
   chat. The API identity has Key Vault secret-read and crypto permissions;
   the Worker and migrator do not.
6. Build both Dockerfiles against the exact reviewed source commit, push to the
   new ACR and record their immutable `@sha256:` image references. This step
   requires an authorized build identity with `AcrPush`; ACR admin credentials
   are disabled. The repository currently has no Git remote or deploy workflow.
7. Fill runtime parameters (images, OIDC, model, Speech, curated hosts) and set
   `deployRuntime = true`. Run another what-if and deploy after review. The API
   scales to zero in dev; the Worker runs on a five-minute **UTC** cron by default.
   Run the manual migration Job once, inspect its exit status, then verify the
   API `/health/readiness`, OIDC sign-in and a synthetic capture/generation path.
   Never seed demo identities in hosted dev.

Example command shape after the local parameter file is edited:

```powershell
az login --tenant d69cd215-cd24-4c0b-afd3-7f029755b0b9
az account set --subscription 8d03b2a8-27a0-440c-af30-300d4dc54460
az deployment group what-if --resource-group rg-aibranding --parameters .local/dev.bicepparam
az deployment group create --resource-group rg-aibranding --parameters .local/dev.bicepparam
az containerapp job start --resource-group rg-aibranding --name <migration-job-name>
```

## Boundaries and checks

- The API and Worker use separate managed identities. The migration job is manual
  and uses a third identity. Runtime connection strings use Entra managed identity,
  encryption and certificate validation. Private DNS zones are linked to the ACA
  VNet. SQL, Storage and Key Vault public network access is disabled.
- The API uses the same HTTPS origin for UI and cookie/OIDC. It trusts forwarded
  protocol headers only from the configured ACA subnet. Verify the actual proxy
  source range and OIDC callback during the first live dev smoke. The API stores
  its Data Protection key ring in a private Blob container and wraps it with a
  Key Vault key; preserve both across image updates.
- The API exports ASP.NET telemetry and the content-free `Erio.CaptureJobs` meter
  to Application Insights when configured; ACA container logs go to Log Analytics.
  The Worker currently relies on its console logs and ACA log forwarding; a
  Worker metrics exporter and alert rules remain release work.
- Model/Speech RBAC, network routing, image pulls, migration, SQL grants,
  provider requests and authentication have **not** been live tested. Bicep
  compilation alone does not establish a successful Azure deployment.
- No GitHub federation or automated deployment is configured because the
  repository owner/name, protected environment and authorization are unknown.
  CI only compiles Bicep. No production or staging resources are described here.

References: [Container Apps scheduled jobs](https://learn.microsoft.com/en-us/azure/container-apps/jobs),
[Azure SQL Entra-only authentication](https://learn.microsoft.com/en-us/azure/azure-sql/database/authentication-azure-ad-only-authentication),
[managed-identity SQL users](https://learn.microsoft.com/en-us/azure/azure-sql/database/azure-sql-passwordless-migration),
and [ASP.NET Core Data Protection with Blob and Key Vault](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-10.0).
