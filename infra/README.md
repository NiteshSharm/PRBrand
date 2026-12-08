# Azure infrastructure: dev and prod

`subscription.bicep` is the deployment entry point. It creates the selected
resource group if absent, then deploys `main.bicep` into it. Azure Resource
Manager incremental deployments reconcile resources with the declared state;
they do not perform a check-then-create operation. Always inspect **what-if**
before applying changes to existing resources. The template does not delete
resources or use complete deployment mode.

## GitHub dev deployment

`infra/dev.pipeline.json` contains the nonsecret dev resource names and Azure
identity IDs. After pushing these files to the default branch, run **Actions >
Deploy dev > Run workflow** on that branch. The workflow uses the GitHub
environment named `dev` and the federated identity
`id-aibrand-swc-deploy-dev`. It runs the real-SQL and frontend verification
gate, builds immutable API and Worker images in the existing ACR, validates
and previews the runtime Bicep, deploys with the API at zero replicas, runs
the SQL migration Job while the Worker is on a once-yearly bootstrap schedule,
then enables the normal Worker schedule, scales the API and checks SQL readiness
and the served web root. It also checks `/api/session` returns an antiforgery
token, which the web app needs before it can load the workspace.

No additional GitHub Actions variable or secret is required for Azure login.
The OIDC client secret remains in Key Vault as `branding-app-secret`; its value
is not stored in GitHub or this JSON file. The GitHub environment must be
named exactly `dev` because the Azure federated credential is bound to
`repo:NiteshSharm@14062718/PRBrand@1479233108:environment:dev`. The first
GitHub login exposed this immutable subject; the previous name-only credential
did not match and has been replaced. A later GitHub dev run successfully
signed in and reached the image builds and runtime deployment.

Before the first run, the owner must:

1. Connect to the private SQL endpoint as a member of `erio-dev-sql-admins`
   and run `infra/dev-sql-users.sql` against `sqldb-aibrand-swc-dev`. Check
   its final role rows. SQL contained-user creation is not performed by the
   GitHub identity.

Azure read-back on 2026-12-02 confirmed that the existing `branding-speech`
account has custom subdomain `branding-speech`, endpoint
`https://branding-speech.cognitiveservices.azure.com/`, and provisioning state
`Succeeded`. The dev pipeline uses this endpoint and does not create another
Speech service.

The existing enabled `branding-app-secret` and the Entra registration's dev
callback were already read back. After the workflow succeeds, sign in with a
synthetic account and check the actual OIDC token behavior. Invitation flows
require a validated `email_verified=true` claim and remain unverified.

The dev API deliberately stores its Data Protection key ring in the private
`dpkeys` blob container without Key Vault wrapping. This is enabled only when
`Deployment__Environment=dev`; any other environment that requests this
setting fails startup. The prepared prod path still requires the Key Vault
`data-protection` key. Do not copy the dev exception to prod.

## Optional dev Google context connections

The Chief of Staff Drive, Gmail, and Calendar connectors are opt-in. The checked-in
`infra/dev.pipeline.json` keeps `googleClientId` empty, so the existing dev
deployment does not reference a missing Google secret. No additional GitHub
Actions variable or secret is needed. When ready to exercise it in dev:

1. In a separate Google Cloud project, enable the Drive, Gmail, and Calendar
   APIs and configure the OAuth consent screen with the intended dev test
   users. Create a **Web application** OAuth client. Gmail read access uses a
   restricted scope; keep live trials to approved test users and synthetic
   content while public verification is outstanding.
2. Register this exact authorized redirect URI:
   `https://ca-aibrand-swc-api-dev.happycliff-bf2a2ec3.swedencentral.azurecontainerapps.io/api/chief/google/callback`.
   It must match the backend callback route and the public dev host.
3. Store the Google client secret in the existing dev Key Vault as
   `erio-google-oauth-client-secret-dev`. Keep the value out of GitHub, JSON,
   and chat. The API managed identity already has Key Vault secret access.
4. Put the **client ID only** in `infra/dev.pipeline.json` as `googleClientId`.
   The Bicep runtime then injects the client ID, Key Vault secret reference and
   derived redirect URI into the API Container App. The Worker does not receive
   these credentials.

The connector code and Bicep have only local/synthetic verification; no Google
authorization or dev deployment has been run for these features. Each
capability is connected separately in the app. A Drive connection does not
authorize Gmail or Calendar reads, and the app requests no email or calendar
content on its own.
See Google's [API enablement](https://developers.google.com/workspace/guides/enable-apis)
and [web server OAuth setup](https://developers.google.com/identity/protocols/oauth2/web-server),
plus the [Gmail scope classification](https://developers.google.com/workspace/gmail/api/auth/scopes).

## Environment parameters and names

Choose `environment = 'dev'` or `'prod'` in the parameter file. Both use Sweden
Central (`swedencentral`, name code `swc`) and workload code `aibrand`.

| Environment | Resource group | Speech | Foundry |
| --- | --- | --- | --- |
| dev | Existing `rg-aibranding` | References existing `branding-speech` | References existing `ai-foundry-branding` in `rg-ai-foundery-aibranding` |
| prod | New `rg-aibranding-prod` | Creates separate Speech S0 with a custom subdomain | References a separate `-prod` Foundry account that the owner will create |

New resources follow Azure's type prefix, workload, region, instance and
environment pattern: for example `vnet-aibrand-swc-01-dev`,
`cae-aibrand-swc-01-prod`, and `id-aibrand-swc-api-prod`. Prod names end in
`-prod` wherever Azure permits hyphens. Globally unique names include a stable
six-character suffix derived from the subscription and resource group:
`staibrandswc<suffix>dev`, `craibrandswc<suffix>prod`,
`sql-aibrand-swc-<suffix>-prod`, and `kv-aibrand-<suffix>-prod`. Storage and
Registry allow no hyphens, so their names end in `prod` without one. The Key
Vault format fits Azure's 24-character limit. The existing dev resource
group, Foundry account and Speech account retain their owner-selected names.

Dev and prod have separate VNets (`10.90.0.0/16` and `10.91.0.0/16`). The
Container Apps subnet and private-endpoint subnet are explicit parameters.
`proxyTrustedNetwork` is a separate runtime parameter for the immediate
Container Apps ingress proxy. In the live dev container, TCP connections to
port 8080 arrived from `100.100.0.22` and `100.100.0.45`, outside the
`10.90.0.0/23` delegated subnet. Dev therefore uses `100.100.0.0/16` in
`dev.pipeline.json` and the example parameter file. Confirm the observed
proxy range for each new environment before enabling its runtime; Azure does
not publish this address range as a fixed Container Apps contract.
Check these ranges against any network you intend to peer or reach by VPN.
Dev uses a serverless SQL database; the manual example permits API
scale-to-zero, while the GitHub workflow scales to one replica after migration.
The prepared prod
parameters use provisioned `GP_Gen5_2` SQL and one minimum API replica; no prod
deployment is planned now.

The foundation creates Azure SQL, private Blob and Queue Storage, private Key
Vault, ACR, Log Analytics, Application Insights, an
external-ingress Container Apps environment, private DNS/endpoints, and
separate API, Worker and migration managed identities. Prod also creates its
own Speech resource. Dev Speech and both Foundry accounts are referenced as
existing resources; Bicep does not recreate or reconfigure them.

The Data Protection key has a separate `createDataProtectionKey` switch,
defaulting to false. Creating a Key Vault key through ARM requires the vault's
trusted Azure services bypass, even when public network access is disabled.
That is a security-boundary change requiring explicit approval. With the
switch true, Bicep enables the bypass and creates `data-protection`; the
deployment script also requires `-AllowTrustedKeyVaultBypass`. With the switch
false, keep `bypass: None` and create the key later from an authorized private
network path before deploying the runtime. No key material belongs in a
parameter file.

The prod Speech account has a custom subdomain, S0 tier, local-key auth disabled
and a public endpoint protected by Entra authentication/RBAC. Microsoft's
Speech private-endpoint guidance warns that bearer-token calls can fail when
network access is restricted; the current app uses a managed-identity bearer
token. This networking choice needs a live synthetic transcription check before
the app runtime is accepted. No private customer content is needed for it.

## Deployment stages

1. **Foundation:** Copy `dev.example.bicepparam` or
   `prod.example.bicepparam` to an ignored `.local/<environment>.bicepparam`
   file and change its first line to `using '../infra/subscription.bicep'`.
   Confirm the resource group, network ranges and SQL administrator group.
   Leave `createDataProtectionKey = false` unless the trusted-services bypass
   has been approved.
   Prod references the owner's future `ai-foundry-branding-prod` in
   `rg-ai-foundery-aibranding-prod` and uses the same SQL administrator group
   supplied for dev. Leave `deployProviderRoles` and `deployRuntime` false. The
   subscription template creates the resource group if necessary.
2. **Provider roles:** After the foundation identities exist, set
   `deployProviderRoles = true`, run a new what-if and deploy. This creates
   `Cognitive Services OpenAI User` assignments for API/Worker on the
   environment's Foundry account, and `Cognitive Services Speech User`
   assignments on its Speech account. The deploying principal needs nested
   deployment and role-assignment rights in both provider resource groups.
   Prod Foundry must exist with its actual group/name entered first.
3. **Runtime:** For non-dev, confirm the `data-protection` RSA key exists in
   Key Vault. Dev uses the private-Blob exception above. Create SQL contained
   users for API, Worker and migrator from a
   private network path. Give API/Worker `db_datareader` and `db_datawriter`,
   and migrator `db_owner`. Store an OIDC client secret in Key Vault through a
   private path. Build and push API/Worker images to ACR and use immutable
   `@sha256:` image references. Enter OIDC authority/client ID/secret name,
   model endpoint/deployment, Speech custom-domain endpoint, images and any
   approved feed hosts. Set `deployRuntime = true`, run what-if and deploy.
   The runtime creates an API Container App, scheduled Worker Job and manual
   migration Job. Run the migration Job once, inspect its exit, then check API
   readiness, OIDC sign-in and synthetic capture/generation. Hosted demo auth
   remains disabled.

The current runtime module creates the API and Worker with the migration Job.
API readiness can fail until the migration Job completes; do not treat a
successful ARM deployment as application readiness. Dev Speech's regional URL
`https://swedencentral.api.cognitive.microsoft.com/` is not accepted by the
app adapter: supply its confirmed custom-domain root. The current model adapter
uses `https://ai-foundry-branding.openai.azure.com/` for the dev deployment
`gpt-6.1-sol`; the Foundry Responses URL is not the adapter's endpoint.

## Commands

From `C:\AIPRBuilder` in PowerShell, after logging into the supplied tenant,
run the staged script. It requires `-Environment` and `-Stage`, checks the
subscription and parameters, then runs Azure validate and what-if. `-Execute`
runs create after those checks:

```powershell
./scripts/validate-infra.ps1
./scripts/deploy-infra.ps1 -Environment dev -Stage foundation
./scripts/deploy-infra.ps1 -Environment dev -Stage foundation -Execute
```

After changing the local flags, repeat with `-Stage roles` and then
`-Stage runtime`. The prod parameter file and `-Environment prod` are prepared,
but the owner requested no prod deployment yet. The Bicep parameter file's
`using` declaration supplies the template; do not also pass `--template-file`.
`subscription.bicep` requires subscription
scope deployment permission and the main module requires rights in its target
resource group. The foundation also assigns Azure RBAC roles, so the deploying
principal needs role-assignment rights there.

The SQL, Storage and Key Vault endpoints are private. A normal public laptop or
GitHub-hosted runner cannot perform SQL user creation or Key Vault secret
entry through them. Plan a VPN, Bastion-connected VM or private runner before
runtime activation. The OIDC provider must issue a validated
`email_verified=true` claim for invitations. Do not put secret values in Bicep,
GitHub variables, logs or chat.

## Verification status

`./scripts/validate-infra.ps1` compiles the subscription and workload Bicep
files and both example parameter files without Azure login. Compilation does
not verify subscription permissions, provider availability, naming collisions,
deployment success or application health. Record each live stage separately;
an ARM deployment success does not verify the application.

On 2026-12-01, dev foundation and provider-role Azure deployments succeeded.
Read-back confirmed SQL and Storage public access disabled, all four private
endpoints provisioned, the Container Apps environment succeeded, and both
API/Worker inference roles present on Foundry and Speech. The Key Vault remains
private with `bypass: None`; the Data Protection key was deferred after an ARM
`ForbiddenByConnection` failure. The Foundry deployment `gpt-6.1-sol`
version `2026-09-29` was read back as succeeded. A later dev API revision and
migration job were observed, but `/api/session` failed in that run. Subsequent
founder screenshots show the signed-in Chief UI and API error responses; they
do not establish the deployed commit, complete onboarding, Worker execution or
live provider success. Prod has not been deployed.

## Current dev handoff

The dev curated-host parameter lists `www.haritikagroup.com` and
`tejomay.haritikagroup.com` as exact approved hosts for reviewable webpage
ingestion. It is configuration in this repository, not proof of a successful
hosted fetch. No new GitHub environment variable is needed for this change.

1. The existing `branding-speech` resource now has the custom domain
   `branding-speech.cognitiveservices.azure.com`. Keep that endpoint in dev
   parameters; the regional endpoint is not used by the managed-identity
   adapter.
2. The GitHub dev workflow uses the private-Blob Data Protection exception;
   no Key Vault encryption key is needed for this dev rollout. For a future
   protected-key rollout, create an RSA key named `data-protection` through a
   private path or explicitly approve the trusted-services bypass and key
   stage. The bypass remains in effect after deployment.
3. Dev OIDC parameters now use the tenant-specific v2 authority, the
   `branding-app` client ID, and the `branding-app-secret` Key Vault reference.
   Azure read-back confirmed the app's single-tenant registration and exact
   callback `https://ca-aibrand-swc-api-dev.happycliff-bf2a2ec3.swedencentral.azurecontainerapps.io/api/auth/callback`.
   The secret exists and is enabled in the dev vault; its value was not read.
   The app has no configured optional ID-token claims. Its current onboarding
   code accepts a verified email only when the token contains exactly
   `email_verified=true`; an actual sign-in must confirm that claim before
   invitation flows can be accepted.
4. Arrange a private connection to the VNet and, as a member of
   `erio-dev-sql-admins`, create contained users for
   `id-aibrand-swc-api-dev`, `id-aibrand-swc-worker-dev` and
   `id-aibrand-swc-migration-dev` in `sqldb-aibrand-swc-dev`. Grant API and
   Worker `db_datareader`/`db_datawriter`, and migrator `db_owner`.
5. After reviewing the Key Vault drift noted below, run the manually dispatched
   `Deploy dev` workflow on the trusted default branch. It builds API and Worker
   images in `craibrandswclfligcdev.azurecr.io`, deploys immutable `@sha256:`
   references, runs the migration Job and probes SQL readiness, `/api/session`
   and the web root. Then separately verify signed-in Chief onboarding, Worker
   execution and synthetic Speech/Foundry behavior; the workflow probes alone
   do not establish those outcomes.

No secret values should be placed in the repository or chat.

On 2026-12-02, Azure read-back showed the dev Key Vault's public network access
had been changed outside this Bicep deployment to `Enabled`, with `Deny` as the
default action, `bypass: None`, and one public `/32` IP allow rule. The current
Bicep still declares `publicNetworkAccess: Disabled` and no IP allow rules.
**Do not run the next deployment until that difference is reviewed:** the next
incremental run would restore the Bicep private setting and remove the manual
IP allow rule. This may be desirable after bootstrap but must be deliberate.

References: [Azure naming convention](https://learn.microsoft.com/en-us/azure/cloud-adoption-framework/ready/azure-best-practices/naming-and-tagging),
[subscription-scope Bicep](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/deploy-to-subscription),
[Speech Entra authentication and custom domains](https://learn.microsoft.com/en-us/azure/ai-services/speech-service/how-to-configure-azure-ad-auth),
[Key Vault network security](https://learn.microsoft.com/en-us/azure/key-vault/general/network-security),
[Azure SQL Entra contained users](https://learn.microsoft.com/en-us/azure/azure-sql/database/authentication-aad-configure),
[Speech private-endpoint guidance](https://learn.microsoft.com/en-us/azure/ai-services/speech-service/speech-services-private-link),
and [Container Apps jobs](https://learn.microsoft.com/en-us/azure/container-apps/jobs).
