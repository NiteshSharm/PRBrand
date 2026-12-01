# Dev Azure infrastructure

This is a **dev-only, two-stage** resource-group Bicep deployment. It has not been
run against Azure. `main.bicep` creates an isolated VNet and Container Apps
environment, private Azure SQL Database, private Blob/Queue Storage, private Key
Vault and Data Protection key, ACR, monitoring, and separate API/Worker/migration
identities. The optional runtime creates the API app, scheduled Worker Job, and
manual migration Job. It does not create a model, Speech resource, OIDC app, SQL
users, or Key Vault secret. It does not publish content.

## Local validation

Run `./scripts/validate-infra.ps1`. It compiles the main template and example
parameters without Azure login. The CI workflow runs the same check. Docker was
not available in the authoring workspace, so the two Dockerfiles have not been
built or run as images. `Dockerfile.api` copies the built Vite site into the API's
`wwwroot`; `Dockerfile.worker` runs the finite Worker.

## Required choices from the Azure owner

1. Select subscription, one dev resource group, region, short naming prefix,
   budget ceiling, data residency and permitted model deployment type. Check
   regional availability and quota for Container Apps, Azure SQL, Speech and the
   chosen structured-output Azure OpenAI model. The sample `westeurope` value is
   illustrative.
2. Provide an Entra group object ID/name for the SQL server administrator. The
   group must be able to administer the new dev database from a trusted path into
   the VNet. The private SQL/Storage/Key Vault endpoints are inaccessible from a
   normal public laptop or GitHub-hosted runner.
3. Configure an OIDC confidential web application with verified-email behavior.
   Register `https://<expectedAppFqdn>/api/auth/callback`, where
   `expectedAppFqdn` is a foundation deployment output. Confirm the provider
   actually emits the validated `email_verified=true` claim needed for invitations.
4. Create an Azure OpenAI-compatible deployment that supports strict JSON-schema
   output, and a Speech resource supporting the app's fast-transcription API and
   required locales. Record endpoint, deployment name, version and quota. The app
   uses the `*.openai.azure.com` endpoint, not a Foundry project URL.
5. Decide the approved RSS hostnames and retention periods for audio, derived
   records, SQL backups and logs. The template's 7-day Blob soft-delete and
   30-day Log Analytics retention are dev defaults to review, not a deletion SLA.

## Provisioning sequence (owner executed; billable)

1. Copy `dev.example.bicepparam` to an ignored local parameter file, replace the
   example SQL group/region, and keep `deployRuntime = false`. Choose a resource
   group. Register the required resource providers if the subscription has not
   already done so (`Microsoft.App`, `Microsoft.ContainerRegistry`,
   `Microsoft.CognitiveServices`, `Microsoft.Insights`, `Microsoft.KeyVault`,
   `Microsoft.ManagedIdentity`, `Microsoft.Network`,
   `Microsoft.OperationalInsights`, `Microsoft.Sql`, `Microsoft.Storage`).
2. From the selected subscription, run a group deployment **what-if** with
   `infra/main.bicep` and that parameter file. Review cost, region, names and
   changes. Create the resource group and deploy the foundation only when
   authorized. The deployment outputs identify the private services and identities.
3. Through an approved private network path, connect as the SQL Entra admin and
   create separate contained database users for API, Worker and migrator. Give API
   and Worker only `db_datareader` and `db_datawriter`; give the migration identity
   `db_owner` for deliberate schema changes. Confirm these grants in the actual
   database. Azure RBAC assignments alone do not grant SQL data-plane access.
4. Grant API and Worker `Cognitive Services OpenAI User` on the selected Azure
   OpenAI resource and `Cognitive Services Speech User` on Speech. These existing
   resources can live outside the dev resource group, so their RBAC is deliberately
   not inferred from a URL. Check model and Speech network access from the VNet.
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

Example command shape (replace the resource group and local parameter file):

```powershell
az deployment group what-if --resource-group <dev-rg> --template-file infra/main.bicep --parameters .local/dev.bicepparam
az deployment group create --resource-group <dev-rg> --template-file infra/main.bicep --parameters .local/dev.bicepparam
az containerapp job start --resource-group <dev-rg> --name <migration-job-name>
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
