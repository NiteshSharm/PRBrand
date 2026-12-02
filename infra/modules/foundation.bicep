param baseName string
param environment string
param suffix string
param storageName string
param registryName string
param keyVaultName string
param location string
param tags object
param sqlAdminObjectId string
param sqlAdminName string
param sqlDatabaseSkuName string
param sqlServerless bool
param createDataProtectionKey bool
param privateEndpointSubnetId string
param acaSubnetId string
param vnetId string

var blobContributor = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'ba92f5b4-2d11-453d-a403-e96b0029c9fe')
var queueContributor = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '974c5e8b-45b9-4653-ba55-5f855dd0fb88')
var acrPull = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')
var vaultSecretsUser = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')
var vaultCryptoUser = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '12338af0-0e69-4776-bea7-57ae8d297424')

resource apiIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-${baseName}-api-${environment}'
  location: location
  tags: tags
}
resource workerIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-${baseName}-worker-${environment}'
  location: location
  tags: tags
}
resource migrationIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-${baseName}-migration-${environment}'
  location: location
  tags: tags
}

resource sql 'Microsoft.Sql/servers@2023-08-01' = {
  name: 'sql-${baseName}-${suffix}-${environment}'
  location: location
  tags: tags
  properties: {
    version: '12.0'
    publicNetworkAccess: 'Disabled'
    minimalTlsVersion: '1.2'
    administrators: {
      administratorType: 'ActiveDirectory'
      login: sqlAdminName
      sid: sqlAdminObjectId
      tenantId: tenant().tenantId
      azureADOnlyAuthentication: true
    }
  }
}
resource database 'Microsoft.Sql/servers/databases@2023-08-01' = {
  parent: sql
  name: 'sqldb-${baseName}-${environment}'
  location: location
  tags: tags
  sku: { name: sqlDatabaseSkuName }
  properties: union(
    { requestedBackupStorageRedundancy: 'Local' },
    sqlServerless ? { autoPauseDelay: 60, minCapacity: json('0.5') } : {}
  )
}

resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: storageName
  location: location
  tags: tags
  sku: { name: 'Standard_LRS' }
  kind: 'StorageV2'
  properties: {
    allowBlobPublicAccess: false
    allowSharedKeyAccess: false
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    publicNetworkAccess: 'Disabled'
    networkAcls: { defaultAction: 'Deny', bypass: 'None' }
  }
}
resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: storage
  name: 'default'
  properties: {
    deleteRetentionPolicy: { enabled: true, days: 7 }
    containerDeleteRetentionPolicy: { enabled: true, days: 7 }
  }
}
resource audio 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: 'audio'
  properties: { publicAccess: 'None' }
}
resource dpkeys 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: 'dpkeys'
  properties: { publicAccess: 'None' }
}
resource queueService 'Microsoft.Storage/storageAccounts/queueServices@2023-05-01' = {
  parent: storage
  name: 'default'
  properties: {}
}
resource workQueue 'Microsoft.Storage/storageAccounts/queueServices/queues@2023-05-01' = {
  parent: queueService
  name: 'erio-work'
  properties: {}
}
resource poisonQueue 'Microsoft.Storage/storageAccounts/queueServices/queues@2023-05-01' = {
  parent: queueService
  name: 'erio-poison'
  properties: {}
}

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: keyVaultName
  location: location
  tags: tags
  properties: {
    tenantId: tenant().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    enablePurgeProtection: true
    softDeleteRetentionInDays: 7
    publicNetworkAccess: 'Disabled'
    networkAcls: { defaultAction: 'Deny', bypass: createDataProtectionKey ? 'AzureServices' : 'None' }
  }
}
resource dpKey 'Microsoft.KeyVault/vaults/keys@2023-07-01' = if (createDataProtectionKey) {
  parent: vault
  name: 'data-protection'
  properties: {
    kty: 'RSA'
    keySize: 2048
    keyOps: ['wrapKey', 'unwrapKey']
  }
}
resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: registryName
  location: location
  tags: tags
  sku: { name: 'Basic' }
  properties: { adminUserEnabled: false }
}
resource logs 'Microsoft.OperationalInsights/workspaces@2022-10-01' = {
  name: 'log-${baseName}-01-${environment}'
  location: location
  tags: tags
  properties: { sku: { name: 'PerGB2018' }, retentionInDays: 30 }
}
resource insights 'Microsoft.Insights/components@2020-02-02' = {
  name: 'appi-${baseName}-01-${environment}'
  location: location
  kind: 'web'
  tags: tags
  properties: { Application_Type: 'web', WorkspaceResourceId: logs.id }
}
resource acaEnvironment 'Microsoft.App/managedEnvironments@2025-01-01' = {
  name: 'cae-${baseName}-01-${environment}'
  location: location
  tags: tags
  properties: {
    vnetConfiguration: { infrastructureSubnetId: acaSubnetId, internal: false }
    workloadProfiles: [{ name: 'Consumption', workloadProfileType: 'Consumption' }]
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logs.properties.customerId
        sharedKey: logs.listKeys().primarySharedKey
      }
    }
  }
}

resource apiBlob 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(audio.id, apiIdentity.id, 'blob')
  scope: audio
  properties: { principalId: apiIdentity.properties.principalId, principalType: 'ServicePrincipal', roleDefinitionId: blobContributor }
}
resource workerBlob 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(audio.id, workerIdentity.id, 'blob')
  scope: audio
  properties: { principalId: workerIdentity.properties.principalId, principalType: 'ServicePrincipal', roleDefinitionId: blobContributor }
}
resource apiDpBlob 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(dpkeys.id, apiIdentity.id, 'blob')
  scope: dpkeys
  properties: { principalId: apiIdentity.properties.principalId, principalType: 'ServicePrincipal', roleDefinitionId: blobContributor }
}
resource apiQueue 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storage.id, apiIdentity.id, 'queue')
  scope: storage
  properties: { principalId: apiIdentity.properties.principalId, principalType: 'ServicePrincipal', roleDefinitionId: queueContributor }
}
resource workerQueue 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storage.id, workerIdentity.id, 'queue')
  scope: storage
  properties: { principalId: workerIdentity.properties.principalId, principalType: 'ServicePrincipal', roleDefinitionId: queueContributor }
}
resource apiAcr 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, apiIdentity.id, 'pull')
  scope: registry
  properties: { principalId: apiIdentity.properties.principalId, principalType: 'ServicePrincipal', roleDefinitionId: acrPull }
}
resource workerAcr 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, workerIdentity.id, 'pull')
  scope: registry
  properties: { principalId: workerIdentity.properties.principalId, principalType: 'ServicePrincipal', roleDefinitionId: acrPull }
}
resource migrationAcr 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, migrationIdentity.id, 'pull')
  scope: registry
  properties: { principalId: migrationIdentity.properties.principalId, principalType: 'ServicePrincipal', roleDefinitionId: acrPull }
}
resource apiVault 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, apiIdentity.id, 'secrets')
  scope: vault
  properties: { principalId: apiIdentity.properties.principalId, principalType: 'ServicePrincipal', roleDefinitionId: vaultSecretsUser }
}
resource apiVaultCrypto 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, apiIdentity.id, 'crypto')
  scope: vault
  properties: { principalId: apiIdentity.properties.principalId, principalType: 'ServicePrincipal', roleDefinitionId: vaultCryptoUser }
}

var zoneNames = [
  'privatelink.${substring(az.environment().suffixes.sqlServerHostname, 1)}'
  'privatelink.blob.${az.environment().suffixes.storage}'
  'privatelink.queue.${az.environment().suffixes.storage}'
  'privatelink.vaultcore.azure.net'
]
resource zones 'Microsoft.Network/privateDnsZones@2024-06-01' = [for name in zoneNames: {
  name: name
  location: 'global'
  tags: tags
}]
resource links 'Microsoft.Network/privateDnsZones/virtualNetworkLinks@2024-06-01' = [for (name, i) in zoneNames: {
  parent: zones[i]
  name: '${baseName}-link-${environment}'
  location: 'global'
  properties: { registrationEnabled: false, virtualNetwork: { id: vnetId } }
}]
var endpointTargets = [
  { name: 'sql', id: sql.id, group: 'sqlServer' }
  { name: 'blob', id: storage.id, group: 'blob' }
  { name: 'queue', id: storage.id, group: 'queue' }
  { name: 'vault', id: vault.id, group: 'vault' }
]
resource endpoints 'Microsoft.Network/privateEndpoints@2024-05-01' = [for target in endpointTargets: {
  name: 'pe-${baseName}-${target.name}-${environment}'
  location: location
  tags: tags
  properties: {
    subnet: { id: privateEndpointSubnetId }
    privateLinkServiceConnections: [{
      name: target.name
      properties: { privateLinkServiceId: target.id, groupIds: [target.group] }
    }]
  }
}]
resource zoneGroups 'Microsoft.Network/privateEndpoints/privateDnsZoneGroups@2024-05-01' = [for (target, i) in endpointTargets: {
  parent: endpoints[i]
  name: 'default'
  properties: {
    privateDnsZoneConfigs: [{ name: target.name, properties: { privateDnsZoneId: zones[i].id } }]
  }
}]

output logWorkspaceId string = logs.id
output logWorkspaceCustomerId string = logs.properties.customerId
output environmentId string = acaEnvironment.id
output environmentDomain string = acaEnvironment.properties.defaultDomain
output appInsightsConnectionString string = insights.properties.ConnectionString
output registryId string = registry.id
output registryServer string = registry.properties.loginServer
output apiIdentityId string = apiIdentity.id
output apiIdentityClientId string = apiIdentity.properties.clientId
output apiIdentityPrincipalId string = apiIdentity.properties.principalId
output workerIdentityId string = workerIdentity.id
output workerIdentityClientId string = workerIdentity.properties.clientId
output workerIdentityPrincipalId string = workerIdentity.properties.principalId
output migrationIdentityClientId string = migrationIdentity.properties.clientId
output migrationIdentityId string = migrationIdentity.id
output migrationIdentityPrincipalId string = migrationIdentity.properties.principalId
output sqlServerFqdn string = sql.properties.fullyQualifiedDomainName
output sqlDatabaseName string = database.name
output keyVaultUri string = vault.properties.vaultUri
