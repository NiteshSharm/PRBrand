targetScope = 'subscription'

@description('Resource group to create or update in the selected subscription.')
param resourceGroupName string

@description('Azure location for the resource group and workload resources.')
param location string

@description('Short workload code used in resource names.')
param workload string

@description('Environment to deploy. Dev and prod use separate resource groups and address ranges.')
@allowed(['dev', 'prod'])
param environment string

@description('Short region code for resource names.')
param regionCode string

param sqlAdminObjectId string
param sqlAdminName string
param vnetAddressPrefix string
param acaSubnetPrefix string
@description('Immediate Container Apps ingress proxy CIDR for runtime deployments. Determine from the deployed environment.')
param proxyTrustedNetwork string = ''
param privateEndpointSubnetPrefix string
param sqlDatabaseSkuName string
param sqlServerless bool
param createDataProtectionKey bool = false

@description('Existing Foundry resource; Bicep does not create or change this account.')
param foundryResourceGroupName string
param foundryResourceName string

@description('Speech resource group and name. Set createSpeech=true to create an isolated account in the workload resource group.')
param speechResourceGroupName string
param speechResourceName string = ''
param createSpeech bool = false
param deployProviderRoles bool = false

param apiImage string = ''
param workerImage string = ''
param oidcAuthority string = ''
param oidcClientId string = ''
param oidcClientSecretName string = ''
param googleClientId string = ''
param googleClientSecretName string = ''
param modelEndpoint string = ''
param modelDeployment string = ''
param speechEndpoint string = ''
param curatedHosts array = []
param deployRuntime bool = false
param workerSchedule string = '*/5 * * * *'
param apiMinReplicas int = 0
param apiMaxReplicas int = 2

// Incremental deployment creates the group when absent and keeps its existing
// resources when present. Do not set tags here; that would replace owner tags.
resource appResourceGroup 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: resourceGroupName
  location: location
}

module workloadResources './main.bicep' = {
  name: 'infra-${workload}-${regionCode}-${environment}'
  scope: appResourceGroup
  params: {
    workload: workload
    environment: environment
    regionCode: regionCode
    location: location
    sqlAdminObjectId: sqlAdminObjectId
    sqlAdminName: sqlAdminName
    vnetAddressPrefix: vnetAddressPrefix
    acaSubnetPrefix: acaSubnetPrefix
    proxyTrustedNetwork: proxyTrustedNetwork
    privateEndpointSubnetPrefix: privateEndpointSubnetPrefix
    sqlDatabaseSkuName: sqlDatabaseSkuName
    sqlServerless: sqlServerless
    createDataProtectionKey: createDataProtectionKey
    foundryResourceGroupName: foundryResourceGroupName
    foundryResourceName: foundryResourceName
    speechResourceGroupName: speechResourceGroupName
    speechResourceName: speechResourceName
    createSpeech: createSpeech
    deployProviderRoles: deployProviderRoles
    apiImage: apiImage
    workerImage: workerImage
    oidcAuthority: oidcAuthority
    oidcClientId: oidcClientId
    oidcClientSecretName: oidcClientSecretName
    googleClientId: googleClientId
    googleClientSecretName: googleClientSecretName
    modelEndpoint: modelEndpoint
    modelDeployment: modelDeployment
    speechEndpoint: speechEndpoint
    curatedHosts: curatedHosts
    deployRuntime: deployRuntime
    workerSchedule: workerSchedule
    apiMinReplicas: apiMinReplicas
    apiMaxReplicas: apiMaxReplicas
  }
}

output resourceGroupName string = appResourceGroup.name
output sqlServerFqdn string = workloadResources.outputs.sqlServerFqdn
output sqlDatabaseName string = workloadResources.outputs.sqlDatabaseName
output storageAccountName string = workloadResources.outputs.storageAccountName
output registryName string = workloadResources.outputs.registryName
output registryServer string = workloadResources.outputs.registryServer
output keyVaultName string = workloadResources.outputs.keyVaultName
output keyVaultUri string = workloadResources.outputs.keyVaultUri
output speechAccountName string = workloadResources.outputs.speechAccountName
output createdSpeechEndpoint string = workloadResources.outputs.speechEndpoint
output apiIdentityClientId string = workloadResources.outputs.apiIdentityClientId
output apiIdentityPrincipalId string = workloadResources.outputs.apiIdentityPrincipalId
output workerIdentityClientId string = workloadResources.outputs.workerIdentityClientId
output workerIdentityPrincipalId string = workloadResources.outputs.workerIdentityPrincipalId
output migrationIdentityClientId string = workloadResources.outputs.migrationIdentityClientId
output migrationIdentityPrincipalId string = workloadResources.outputs.migrationIdentityPrincipalId
output expectedAppFqdn string = workloadResources.outputs.expectedAppFqdn
output appFqdn string = workloadResources.outputs.appFqdn
