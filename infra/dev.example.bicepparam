using './subscription.bicep'

// Existing dev resource group and provider accounts supplied by the Azure owner.
param resourceGroupName = 'rg-aibranding'
param location = 'swedencentral'
param workload = 'aibrand'
param environment = 'dev'
param regionCode = 'swc'

param sqlAdminObjectId = 'bc89294b-de7d-4b03-8999-a499690057ed'
param sqlAdminName = 'erio-dev-sql-admins'

param vnetAddressPrefix = '10.90.0.0/16'
param acaSubnetPrefix = '10.90.0.0/23'
param proxyTrustedNetwork = '100.100.0.0/16'
param privateEndpointSubnetPrefix = '10.90.2.0/27'
param sqlDatabaseSkuName = 'GP_S_Gen5_1'
param sqlServerless = true
param createDataProtectionKey = false
param apiMinReplicas = 0
param apiMaxReplicas = 2

param foundryResourceGroupName = 'rg-ai-foundery-aibranding'
param foundryResourceName = 'ai-foundry-branding'
param speechResourceGroupName = 'rg-aibranding'
param speechResourceName = 'branding-speech'
param speechEndpoint = 'https://branding-speech.cognitiveservices.azure.com/'
param createSpeech = false

param modelEndpoint = 'https://ai-foundry-branding.openai.azure.com/'
param modelDeployment = 'gpt-6.1-sol'
param curatedHosts = ['www.haritikagroup.com', 'tejomay.haritikagroup.com']
param oidcAuthority = 'https://login.microsoftonline.com/d69cd215-cd24-4c0b-afd3-7f029755b0b9/v2.0'
param oidcClientId = '6296504f-7dbc-404c-a955-148d4139a040'
param oidcClientSecretName = 'branding-app-secret'

// Enable after identities exist and role-assignment rights are available.
param deployProviderRoles = false
// Enable only when images, OIDC, Speech custom domain, SQL users and secret exist.
param deployRuntime = false
