using './subscription.bicep'

// Proposed isolated production resource group. Confirm the Foundry names after
// the owner creates its separate -prod account. No runtime is enabled here.
param resourceGroupName = 'rg-aibranding-prod'
param location = 'swedencentral'
param workload = 'aibrand'
param environment = 'prod'
param regionCode = 'swc'

// Supply a separate prod SQL administrator group before any prod deployment.
param sqlAdminObjectId = 'bc89294b-de7d-4b03-8999-a499690057ed'
param sqlAdminName = 'erio-dev-sql-admins'

param vnetAddressPrefix = '10.91.0.0/16'
param acaSubnetPrefix = '10.91.0.0/23'
param privateEndpointSubnetPrefix = '10.91.2.0/27'
param sqlDatabaseSkuName = 'GP_Gen5_2'
param sqlServerless = false
param createDataProtectionKey = false
param apiMinReplicas = 1
param apiMaxReplicas = 3

// The Foundry account is intentionally owner-created and referenced.
param foundryResourceGroupName = 'rg-ai-foundery-aibranding-prod'
param foundryResourceName = 'ai-foundry-branding-prod'

// Bicep creates prod Speech S0 with a custom subdomain and Entra-only auth.
param speechResourceGroupName = 'rg-aibranding-prod'
param createSpeech = true

param deployProviderRoles = false
param deployRuntime = false
