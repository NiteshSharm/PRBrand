param baseName string
param environment string
param location string
param tags object
param environmentId string
param environmentDomain string
@secure()
param appInsightsConnectionString string
param registryServer string
param apiIdentityId string
param apiIdentityClientId string
param workerIdentityId string
param workerIdentityClientId string
param migrationIdentityId string
param migrationIdentityClientId string
param sqlServerFqdn string
param sqlDatabaseName string
param storageName string
@description('CIDR of the immediate Container Apps ingress proxy as observed by the API, not the delegated ACA VNet subnet.')
@minLength(9)
param proxyTrustedNetwork string
param keyVaultUri string
@minLength(1)
param apiImage string
@minLength(1)
param workerImage string
@minLength(1)
param oidcAuthority string
@minLength(1)
param oidcClientId string
@minLength(1)
param oidcClientSecretName string
param googleClientId string = ''
param googleClientSecretName string = ''
@minLength(1)
param modelEndpoint string
@minLength(1)
param modelDeployment string
@minLength(1)
param speechEndpoint string
param curatedHosts array
param workerSchedule string
param apiMinReplicas int
param apiMaxReplicas int
@allowed(['/health/live', '/health/readiness'])
param apiReadinessPath string = '/health/readiness'

var appName = 'ca-${baseName}-api-${environment}'
var appFqdn = '${appName}.${environmentDomain}'
var googleEnabled = !empty(googleClientId) && !empty(googleClientSecretName)
var googleEnv = googleEnabled ? [
  { name: 'Google__ClientId', value: googleClientId }
  { name: 'Google__ClientSecret', secretRef: 'google-client-secret' }
  { name: 'Google__RedirectUri', value: 'https://${appFqdn}/api/chief/google/callback' }
] : []
var common = [
  { name: 'DOTNET_ENVIRONMENT', value: 'Production' }
  { name: 'LocalDemo__Enabled', value: 'false' }
  { name: 'ErioHosted', value: 'true' }
  { name: 'Deployment__Environment', value: environment }
  { name: 'ConnectionStrings__Editorial', value: 'Server=tcp:${sqlServerFqdn},1433;Database=${sqlDatabaseName};Authentication=Active Directory Managed Identity;User Id=IDENTITY_CLIENT_ID;Encrypt=True;TrustServerCertificate=False;' }
  { name: 'Generation__Provider', value: 'azurefoundry' }
  { name: 'Capture__InterviewProvider', value: 'azurefoundry' }
  { name: 'Capture__Foundry__Endpoint', value: modelEndpoint }
  { name: 'Capture__Foundry__Deployment', value: modelDeployment }
  { name: 'Capture__SpeechProvider', value: 'azurespeech' }
  { name: 'Capture__Speech__Endpoint', value: speechEndpoint }
  { name: 'Capture__AudioStore', value: 'azureblob' }
  { name: 'Capture__Audio__Endpoint', value: 'https://${storageName}.blob.${az.environment().suffixes.storage}/' }
  { name: 'Capture__Audio__Container', value: 'audio' }
  { name: 'Capture__WorkQueue', value: 'azurequeue' }
  { name: 'Capture__Queue__Endpoint', value: 'https://${storageName}.queue.${az.environment().suffixes.storage}/' }
  { name: 'Capture__Queue__Name', value: 'erio-work' }
  { name: 'Capture__Queue__PoisonName', value: 'erio-poison' }
  { name: 'Intelligence__SourceMode', value: 'http' }
]
var feedHosts = [for (host, i) in curatedHosts: { name: 'Intelligence__CuratedHosts__${i}', value: host }]
var apiCommon = [for setting in common: {
  name: setting.name
  value: replace(setting.value, 'IDENTITY_CLIENT_ID', apiIdentityClientId)
}]
var workerCommon = [for setting in common: {
  name: setting.name
  value: replace(setting.value, 'IDENTITY_CLIENT_ID', workerIdentityClientId)
}]
var apiEnv = concat(apiCommon, feedHosts, googleEnv, [
  { name: 'Urls', value: 'http://0.0.0.0:8080' }
  { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
  { name: 'AllowedHosts', value: appFqdn }
  { name: 'Capture__ManagedIdentityClientId', value: apiIdentityClientId }
  { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsightsConnectionString }
  { name: 'DataProtection__ApplicationName', value: '${baseName}-${environment}' }
  { name: 'DataProtection__BlobUri', value: 'https://${storageName}.blob.${az.environment().suffixes.storage}/dpkeys/keys.xml' }
  { name: 'DataProtection__KeyVaultKeyId', value: '${keyVaultUri}keys/data-protection' }
  { name: 'DataProtection__AllowUnencryptedKeysForDevelopment', value: environment == 'dev' ? 'true' : 'false' }
  { name: 'Proxy__TrustedNetwork', value: proxyTrustedNetwork }
  { name: 'Oidc__Authority', value: oidcAuthority }
  { name: 'Oidc__ClientId', value: oidcClientId }
  { name: 'Oidc__ClientSecret', secretRef: 'oidc-client-secret' }
])
var workerEnv = concat(workerCommon, feedHosts, [
  { name: 'Capture__ManagedIdentityClientId', value: workerIdentityClientId }
])

resource app 'Microsoft.App/containerApps@2025-01-01' = {
  name: appName
  location: location
  tags: tags
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${apiIdentityId}': {} } }
  properties: {
    environmentId: environmentId
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: { external: true, targetPort: 8080, transport: 'auto', allowInsecure: false }
      registries: [{ server: registryServer, identity: apiIdentityId }]
      secrets: concat([{
        name: 'oidc-client-secret'
        keyVaultUrl: '${keyVaultUri}secrets/${oidcClientSecretName}'
        identity: apiIdentityId
      }], googleEnabled ? [{
        name: 'google-client-secret'
        keyVaultUrl: '${keyVaultUri}secrets/${googleClientSecretName}'
        identity: apiIdentityId
      }] : [])
    }
    template: {
      containers: [{
        name: 'api'
        image: apiImage
        env: apiEnv
        resources: { cpu: json('0.5'), memory: '1Gi' }
        probes: [
          { type: 'Liveness', httpGet: { path: '/health/live', port: 8080, httpHeaders: [{ name: 'Host', value: appFqdn }] }, initialDelaySeconds: 10, periodSeconds: 30 }
          { type: 'Readiness', httpGet: { path: apiReadinessPath, port: 8080, httpHeaders: [{ name: 'Host', value: appFqdn }] }, initialDelaySeconds: 10, periodSeconds: 30 }
        ]
      }]
      scale: { minReplicas: apiMinReplicas, maxReplicas: apiMaxReplicas }
    }
  }
}

resource job 'Microsoft.App/jobs@2025-01-01' = {
  name: 'caj-${baseName}-worker-${environment}'
  location: location
  tags: tags
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${workerIdentityId}': {} } }
  properties: {
    environmentId: environmentId
    configuration: {
      triggerType: 'Schedule'
      replicaTimeout: 3600
      replicaRetryLimit: 0
      scheduleTriggerConfig: { cronExpression: workerSchedule, parallelism: 1, replicaCompletionCount: 1 }
      registries: [{ server: registryServer, identity: workerIdentityId }]
    }
    template: {
      containers: [{
        name: 'worker'
        image: workerImage
        args: ['--once']
        env: workerEnv
        resources: { cpu: json('0.5'), memory: '1Gi' }
      }]
    }
  }
}

resource migrationJob 'Microsoft.App/jobs@2025-01-01' = {
  name: 'caj-${baseName}-migrate-${environment}'
  location: location
  tags: tags
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${migrationIdentityId}': {} } }
  properties: {
    environmentId: environmentId
    configuration: {
      triggerType: 'Manual'
      replicaTimeout: 900
      replicaRetryLimit: 0
      manualTriggerConfig: { parallelism: 1, replicaCompletionCount: 1 }
      registries: [{ server: registryServer, identity: migrationIdentityId }]
    }
    template: {
      containers: [{
        name: 'migrator'
        image: apiImage
        args: ['--migrate-hosted']
        env: [
          { name: 'DOTNET_ENVIRONMENT', value: 'Production' }
          { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
          { name: 'ErioHosted', value: 'true' }
          { name: 'LocalDemo__Enabled', value: 'false' }
          { name: 'Migration__Enabled', value: 'true' }
          { name: 'Capture__ManagedIdentityClientId', value: migrationIdentityClientId }
          { name: 'ConnectionStrings__Editorial', value: 'Server=tcp:${sqlServerFqdn},1433;Database=${sqlDatabaseName};Authentication=Active Directory Managed Identity;User Id=${migrationIdentityClientId};Encrypt=True;TrustServerCertificate=False;' }
        ]
        resources: { cpu: json('0.5'), memory: '1Gi' }
      }]
    }
  }
}

output appFqdn string = appFqdn
output jobName string = job.name
output migrationJobName string = migrationJob.name
