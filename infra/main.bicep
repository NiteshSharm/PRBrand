targetScope = 'resourceGroup'

@description('Short lowercase workload code used in resource names.')
@minLength(3)
@maxLength(8)
param workload string

@description('Deployment environment used in resource names and tags.')
@allowed(['dev', 'prod'])
param environment string

@description('Short Azure region code used in resource names, for example swc for Sweden Central.')
@minLength(2)
@maxLength(4)
param regionCode string

@description('Azure region selected after checking SQL, Container Apps, Speech and model availability.')
param location string = resourceGroup().location

@description('Existing Entra group that administers the dev SQL server. Use its object ID, not a user email.')
param sqlAdminObjectId string
param sqlAdminName string

@description('Non-overlapping address ranges for this environment.')
param vnetAddressPrefix string
param acaSubnetPrefix string
@description('Immediate Container Apps ingress proxy CIDR. Required when deploying the runtime; this can differ from the ACA VNet subnet.')
param proxyTrustedNetwork string = ''
param privateEndpointSubnetPrefix string
param sqlDatabaseSkuName string
param sqlServerless bool

@description('Opt in to ARM key creation and trusted Azure services Key Vault bypass. Requires separate security approval before use.')
param createDataProtectionKey bool = false

@description('Existing Foundry resource group and account that host the dev Azure OpenAI deployment.')
param foundryResourceGroupName string
param foundryResourceName string

@description('Existing Speech account and resource group used by this environment.')
param speechResourceGroupName string
param speechResourceName string = ''

@description('Create an isolated Speech S0 account with a custom subdomain and Entra-only authentication in this resource group.')
param createSpeech bool = false

@description('Assign API and Worker model/Speech inference roles to the existing provider accounts.')
param deployProviderRoles bool = false

@description('Container image references must be immutable digest references for a runtime deployment.')
param apiImage string = ''
param workerImage string = ''

@description('An existing OIDC authority and application registration. Required when deploying the runtime.')
param oidcAuthority string = ''
param oidcClientId string = ''
param oidcClientSecretName string = ''
@description('Optional Google OAuth web client ID for account-owned Drive connections.')
param googleClientId string = ''
@description('Key Vault secret name containing the Google OAuth web client secret.')
param googleClientSecretName string = ''

@description('Existing Azure OpenAI endpoint and deployment name. Required when deploying the runtime.')
param modelEndpoint string = ''
param modelDeployment string = ''
@description('Existing Speech custom-subdomain endpoint. Required when deploying the runtime.')
param speechEndpoint string = ''

@description('Approved public RSS hostnames, encoded as a JSON array in the runtime settings.')
param curatedHosts array = []

@description('Create the app and scheduled worker only after images, identity setup and SQL migration are ready.')
param deployRuntime bool = false

@description('Five-field UTC cron. The worker polls the authoritative SQL ledger and drains a finite batch.')
param workerSchedule string = '*/5 * * * *'
param apiMinReplicas int = 0
param apiMaxReplicas int = 2

var suffix = take(uniqueString(subscription().id, resourceGroup().id), 6)
var baseName = '${workload}-${regionCode}'
var storageName = 'st${replace(baseName, '-', '')}${suffix}${environment}'
var registryName = 'cr${replace(baseName, '-', '')}${suffix}${environment}'
var keyVaultName = 'kv-${workload}-${suffix}-${environment}'
var resolvedSpeechName = createSpeech ? 'spch-${baseName}-${suffix}-${environment}' : speechResourceName
var resolvedSpeechEndpoint = createSpeech ? 'https://${resolvedSpeechName}.cognitiveservices.azure.com/' : speechEndpoint
var tags = { application: 'erio', workload: workload, environment: environment, region: location, managedBy: 'bicep' }

module network './modules/network.bicep' = {
  name: 'network-${baseName}-${environment}'
  params: {
    baseName: baseName
    environment: environment
    location: location
    tags: tags
    vnetAddressPrefix: vnetAddressPrefix
    acaSubnetPrefix: acaSubnetPrefix
    privateEndpointSubnetPrefix: privateEndpointSubnetPrefix
  }
}

module foundation './modules/foundation.bicep' = {
  name: 'foundation-${baseName}-${environment}'
  params: {
    baseName: baseName
    environment: environment
    suffix: suffix
    storageName: storageName
    registryName: registryName
    keyVaultName: keyVaultName
    location: location
    tags: tags
    sqlAdminObjectId: sqlAdminObjectId
    sqlAdminName: sqlAdminName
    sqlDatabaseSkuName: sqlDatabaseSkuName
    sqlServerless: sqlServerless
    createDataProtectionKey: createDataProtectionKey
    privateEndpointSubnetId: network.outputs.privateEndpointSubnetId
    acaSubnetId: network.outputs.acaSubnetId
    vnetId: network.outputs.vnetId
  }
}

module speech './modules/speech.bicep' = if (createSpeech) {
  name: 'speech-${baseName}-${environment}'
  params: {
    accountName: resolvedSpeechName
    location: location
    tags: tags
  }
}

module foundryRoles './modules/cognitive-roles.bicep' = if (deployProviderRoles) {
  name: 'foundry-roles-${baseName}-${environment}'
  scope: resourceGroup(foundryResourceGroupName)
  params: {
    accountName: foundryResourceName
    roleDefinitionGuid: '5e0bd9bd-7b93-4f28-af87-19fc36ad61bd' // Cognitive Services OpenAI User
    principalIds: [foundation.outputs.apiIdentityPrincipalId, foundation.outputs.workerIdentityPrincipalId]
  }
}

module speechRoles './modules/cognitive-roles.bicep' = if (deployProviderRoles) {
  name: 'speech-roles-${baseName}-${environment}'
  scope: resourceGroup(speechResourceGroupName)
  params: {
    accountName: resolvedSpeechName
    roleDefinitionGuid: 'f2dc8367-1007-4938-bd23-fe263f013447' // Cognitive Services Speech User
    principalIds: [foundation.outputs.apiIdentityPrincipalId, foundation.outputs.workerIdentityPrincipalId]
  }
}

module runtime './modules/runtime.bicep' = if (deployRuntime) {
  name: 'runtime-${baseName}-${environment}'
  params: {
    baseName: baseName
    environment: environment
    location: location
    tags: tags
    environmentId: foundation.outputs.environmentId
    environmentDomain: foundation.outputs.environmentDomain
    appInsightsConnectionString: foundation.outputs.appInsightsConnectionString
    registryServer: foundation.outputs.registryServer
    apiIdentityId: foundation.outputs.apiIdentityId
    apiIdentityClientId: foundation.outputs.apiIdentityClientId
    workerIdentityId: foundation.outputs.workerIdentityId
    workerIdentityClientId: foundation.outputs.workerIdentityClientId
    migrationIdentityId: foundation.outputs.migrationIdentityId
    migrationIdentityClientId: foundation.outputs.migrationIdentityClientId
    sqlServerFqdn: foundation.outputs.sqlServerFqdn
    sqlDatabaseName: foundation.outputs.sqlDatabaseName
    storageName: storageName
    proxyTrustedNetwork: proxyTrustedNetwork
    keyVaultUri: foundation.outputs.keyVaultUri
    apiImage: apiImage
    workerImage: workerImage
    oidcAuthority: oidcAuthority
    oidcClientId: oidcClientId
    oidcClientSecretName: oidcClientSecretName
    googleClientId: googleClientId
    googleClientSecretName: googleClientSecretName
    modelEndpoint: modelEndpoint
    modelDeployment: modelDeployment
    speechEndpoint: resolvedSpeechEndpoint
    curatedHosts: curatedHosts
    workerSchedule: workerSchedule
    apiMinReplicas: apiMinReplicas
    apiMaxReplicas: apiMaxReplicas
  }
}

output sqlServerFqdn string = foundation.outputs.sqlServerFqdn
output sqlDatabaseName string = foundation.outputs.sqlDatabaseName
output storageAccountName string = storageName
output registryName string = registryName
output keyVaultName string = keyVaultName
output speechAccountName string = resolvedSpeechName
output speechEndpoint string = resolvedSpeechEndpoint
output registryServer string = foundation.outputs.registryServer
output keyVaultUri string = foundation.outputs.keyVaultUri
output apiIdentityClientId string = foundation.outputs.apiIdentityClientId
output apiIdentityPrincipalId string = foundation.outputs.apiIdentityPrincipalId
output workerIdentityClientId string = foundation.outputs.workerIdentityClientId
output workerIdentityPrincipalId string = foundation.outputs.workerIdentityPrincipalId
output migrationIdentityClientId string = foundation.outputs.migrationIdentityClientId
output migrationIdentityPrincipalId string = foundation.outputs.migrationIdentityPrincipalId
output appFqdn string = deployRuntime ? runtime!.outputs.appFqdn : ''
output expectedAppFqdn string = 'ca-${baseName}-api-${environment}.${foundation.outputs.environmentDomain}'
