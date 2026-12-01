targetScope = 'resourceGroup'

@description('Short lowercase project prefix. This deployment is for one isolated dev environment.')
@minLength(3)
@maxLength(7)
param prefix string

@description('Azure region selected after checking SQL, Container Apps, Speech and model availability.')
param location string = resourceGroup().location

@description('Existing Entra group that administers the dev SQL server. Use its object ID, not a user email.')
param sqlAdminObjectId string
param sqlAdminName string

@description('Container image references must be immutable digest references for a runtime deployment.')
param apiImage string = ''
param workerImage string = ''

@description('An existing OIDC authority and application registration. Required when deploying the runtime.')
param oidcAuthority string = ''
param oidcClientId string = ''
param oidcClientSecretName string = ''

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

var suffix = take(uniqueString(subscription().id, resourceGroup().id), 8)
var baseName = '${prefix}-dev-${suffix}'
var storageName = take(replace('${prefix}dev${suffix}', '-', ''), 24)
var tags = { application: 'erio', environment: 'dev', managedBy: 'bicep' }

module network './modules/network.bicep' = {
  name: 'erio-dev-network'
  params: { baseName: baseName, location: location, tags: tags }
}

module foundation './modules/foundation.bicep' = {
  name: 'erio-dev-foundation'
  params: {
    baseName: baseName
    storageName: storageName
    location: location
    tags: tags
    sqlAdminObjectId: sqlAdminObjectId
    sqlAdminName: sqlAdminName
    privateEndpointSubnetId: network.outputs.privateEndpointSubnetId
    acaSubnetId: network.outputs.acaSubnetId
    vnetId: network.outputs.vnetId
  }
}

module runtime './modules/runtime.bicep' = if (deployRuntime) {
  name: 'erio-dev-runtime'
  params: {
    baseName: baseName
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
    keyVaultUri: foundation.outputs.keyVaultUri
    apiImage: apiImage
    workerImage: workerImage
    oidcAuthority: oidcAuthority
    oidcClientId: oidcClientId
    oidcClientSecretName: oidcClientSecretName
    modelEndpoint: modelEndpoint
    modelDeployment: modelDeployment
    speechEndpoint: speechEndpoint
    curatedHosts: curatedHosts
    workerSchedule: workerSchedule
  }
}

output sqlServerFqdn string = foundation.outputs.sqlServerFqdn
output sqlDatabaseName string = foundation.outputs.sqlDatabaseName
output storageAccountName string = storageName
output registryServer string = foundation.outputs.registryServer
output keyVaultUri string = foundation.outputs.keyVaultUri
output apiIdentityClientId string = foundation.outputs.apiIdentityClientId
output workerIdentityClientId string = foundation.outputs.workerIdentityClientId
output migrationIdentityClientId string = foundation.outputs.migrationIdentityClientId
output migrationIdentityPrincipalId string = foundation.outputs.migrationIdentityPrincipalId
output appFqdn string = deployRuntime ? runtime!.outputs.appFqdn : ''
output expectedAppFqdn string = '${baseName}-api.${foundation.outputs.environmentDomain}'
