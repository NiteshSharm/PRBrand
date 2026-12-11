# Azure infrastructure

Bicep and GitHub Actions target dev now and keep separate prod parameters for
later. The source of current nonsecret dev values is
[dev.pipeline.json](dev.pipeline.json). Do not use this document as evidence
that the latest commit has been deployed.

subscription.bicep creates the resource group when needed and deploys
main.bicep incrementally. Review what-if before an authorized apply. The
templates do not use complete mode.

## Dev configuration

| Setting | Current value |
| --- | --- |
| Tenant / subscription | d69cd215-cd24-4c0b-afd3-7f029755b0b9 / 8d03b2a8-27a0-440c-af30-300d4dc54460 |
| Resource group / region | rg-aibranding / Sweden Central |
| Foundry account | ai-foundry-branding in rg-ai-foundery-aibranding |
| Model adapter | https://ai-foundry-branding.openai.azure.com/ ; deployment gpt-6.1-sol |
| Speech adapter | https://branding-speech.cognitiveservices.azure.com/ |
| SQL database | sqldb-aibrand-swc-dev |
| Registry | craibrandswclfligcdev.azurecr.io |
| GitHub environment | dev |
| OIDC app | branding-app; Key Vault secret name branding-app-secret |

The Foundry project URL and Responses URL are not interchangeable with the
configured account endpoint. Dev references the existing Foundry and Speech
resources; it does not recreate them. The Speech custom domain stays as
configured. The current dev source host list is in dev.pipeline.json.
A user-entered URL is not fetched merely because it appears in a goal.

New resources follow type-workload-region-instance-environment names where
Azure permits hyphens. Globally unique Storage and Registry names use the
stable suffix in the Bicep parameters. Prod is isolated and uses a -prod
postfix or prod suffix where a service forbids hyphens. Do not deploy prod
as part of the current dev work.

## GitHub dev deployment

The workflow .github/workflows/deploy-dev.yml reads dev.pipeline.json for
nonsecret names and IDs. It uses the dev environment and OIDC federation;
there is no additional GitHub variable required for these JSON values.
The federated credential must match the GitHub environment subject, issuer,
and audience exactly. Secret values remain in Key Vault, not JSON, GitHub
variables, or chat.

The workflow verifies locally, builds immutable API and Worker images in
ACR, validates/previews Bicep, deploys runtime, runs the SQL migration Job,
then checks API/session/web readiness. Those probes do not establish an
authenticated founder journey or live provider behavior.

Before an authorized workflow run:

1. Confirm the current dev Bicep what-if, especially Key Vault network access
   and any out-of-band IP allow rule. The template's declared private setting
   may remove a manually added public rule.
2. From an approved private network path, a member of erio-dev-sql-admins
   runs [dev-sql-users.sql](dev-sql-users.sql) against
   sqldb-aibrand-swc-dev and inspects its final role rows. API and Worker use
   narrowly scoped contained users; the migration identity owns DDL.
3. Confirm the branding-app OIDC callback and enabled
   branding-app-secret in the dev vault. Actual sign-in must confirm the
   required verified-email claim before invitation acceptance.
4. Confirm the configured model deployment, Speech endpoint, provider roles,
   image access, and Worker schedule for the current branch.
5. Run the workflow from the trusted default branch only after the user
   authorizes the deployment. Then exercise the full synthetic signed-in
   Chief journey and live provider calls separately.

Dev stores its Data Protection key ring in private Blob without Key Vault
wrapping under the dev-only runtime gate. Other environments fail startup
with that exception; their protected-key setup is separate.

## Optional Google context

The checked-in googleClientId is empty. Drive, Gmail, and Calendar are
optional, separately consented read-only connections. To enable them in dev,
configure a Google Web OAuth client, the exact dev callback
https://ca-aibrand-swc-api-dev.happycliff-bf2a2ec3.swedencentral.azurecontainerapps.io/api/chief/google/callback,
and the enabled Google APIs/scopes. Put only the client ID in
dev.pipeline.json; store the secret as
erio-google-oauth-client-secret-dev in the dev Key Vault. No GitHub secret is
needed. Test with approved synthetic accounts before claiming a live
connection.

## Manual Bicep stages

Run local compilation first:

~~~powershell
.\scripts\validate-infra.ps1
~~~

Copy dev.example.bicepparam into an ignored .local parameter file and
confirm the resource group, network ranges, SQL administrator, provider
references, and runtime switches. The staged script validates and previews;
-Execute applies after an authorized review:

~~~powershell
.\scripts\deploy-infra.ps1 -Environment dev -Stage foundation
.\scripts\deploy-infra.ps1 -Environment dev -Stage roles
.\scripts\deploy-infra.ps1 -Environment dev -Stage runtime
~~~

Foundation, provider roles, and runtime are separate because provider
identities and private SQL access need preparation between stages. Runtime
uses immutable image digests. Run migration deliberately before treating API
readiness as application readiness. The example prod parameters are a
template only; confirm the separate prod Foundry account and all environment
values before any future prod action.

## Verification boundary

Bicep compilation, ARM success, migration success, session/CSRF health,
OIDC sign-in, Worker execution, and complete mission outcomes are distinct
checks. Record each result from the actual run. Do not infer one from
another. See [operations](../docs/operations.md) for local and recovery
procedures. Do not push, provision, deploy, or call live customer services
without explicit user authorization.
