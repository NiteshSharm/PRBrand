using './main.bicep'

// Sweden Central dev values supplied by the Azure owner on 2026-12-01.
// Subscription: 8d03b2a8-27a0-440c-af30-300d4dc54460
// Resource group: rg-aibranding (selected by the deployment command)
// When copying to .local/dev.bicepparam, change the using path above to
// '../infra/main.bicep' so it still resolves from the copied file.
param prefix = 'erio'
param location = 'swedencentral'
// Existing Entra security group supplied by the Azure owner.
param sqlAdminObjectId = 'bc89294b-de7d-4b03-8999-a499690057ed'
param sqlAdminName = 'erio-dev-sql-admins'

param foundryResourceGroupName = 'rg-ai-foundery-aibranding'
param foundryResourceName = 'ai-foundry-branding'
param speechResourceName = 'branding-speech'
// Set true after the foundation identities exist and role-assignment rights are confirmed.
param deployProviderRoles = false

// The app's AzureOpenAIClient requires the resource root, not /openai/v1.
// The Foundry project URL is not the model endpoint used by this app.
param modelEndpoint = 'https://ai-foundry-branding.openai.azure.com/'
// Existing Foundry model deployment: gpt-6.1-sol, version 2026-09-29.
param modelDeployment = 'gpt-6.1-sol'

// Speech resource branding-speech exists, but its supplied regional endpoint
// is not valid for this app's Entra-authenticated Speech adapter. Enter the
// custom-subdomain endpoint only after confirming it in Keys and Endpoint.

// Keep false until identities, provider roles, OIDC, images and migration are ready.
param deployRuntime = false
