targetScope = 'resourceGroup'

@description('GitHub repository with immutable owner and repository IDs, as presented in the OIDC subject.')
param repositorySubject string = 'NiteshSharm@14062718/PRBrand@1479233108'

@description('GitHub environment bound to the federated token.')
param githubEnvironment string = 'dev'

param location string = resourceGroup().location

resource deployIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-aibrand-swc-deploy-dev'
  location: location
  tags: { application: 'erio', environment: 'dev', managedBy: 'bicep' }
}

resource githubCredential 'Microsoft.ManagedIdentity/userAssignedIdentities/federatedIdentityCredentials@2023-01-31' = {
  parent: deployIdentity
  name: 'github-dev-immutable'
  properties: {
    issuer: 'https://token.actions.githubusercontent.com'
    subject: 'repo:${repositorySubject}:environment:${githubEnvironment}'
    audiences: ['api://AzureADTokenExchange']
  }
}

// The GitHub workflow deploys only the runtime module. It cannot change the
// foundation, provider roles, SQL, Key Vault or another resource group.
resource groupReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(resourceGroup().id, deployIdentity.id, 'reader')
  scope: resourceGroup()
  properties: {
    principalId: deployIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'acdd72a7-3385-48ef-bd42-f606fba81ae7')
  }
}

resource containerAppsContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(resourceGroup().id, deployIdentity.id, 'container-apps-contributor')
  scope: resourceGroup()
  properties: {
    principalId: deployIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '358470bc-b998-42bd-ab17-a7e34c199c0f')
  }
}

resource containerAppsJobsContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(resourceGroup().id, deployIdentity.id, 'container-apps-jobs-contributor')
  scope: resourceGroup()
  properties: {
    principalId: deployIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4e3d2b60-56ae-4dc6-a233-09c8e5a82e68')
  }
}

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' existing = {
  name: 'craibrandswclfligcdev'
}

resource registryTasks 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, deployIdentity.id, 'registry-tasks')
  scope: registry
  properties: {
    principalId: deployIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'fb382eab-e894-4461-af04-94435c366c3f')
  }
}

resource registryPush 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, deployIdentity.id, 'registry-push')
  scope: registry
  properties: {
    principalId: deployIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '8311e382-0749-4cb8-b61a-304f252e45ec')
  }
}

var runtimeIdentityNames = [
  'id-aibrand-swc-api-dev'
  'id-aibrand-swc-worker-dev'
  'id-aibrand-swc-migration-dev'
]
resource runtimeIdentities 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' existing = [for name in runtimeIdentityNames: {
  name: name
}]

resource identityOperators 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for (name, index) in runtimeIdentityNames: {
  name: guid(runtimeIdentities[index].id, deployIdentity.id, 'operator')
  scope: runtimeIdentities[index]
  properties: {
    principalId: deployIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'f1a07417-d97a-45cb-824c-7a7467783830')
  }
}]

output clientId string = deployIdentity.properties.clientId
output principalId string = deployIdentity.properties.principalId
output subject string = githubCredential.properties.subject
