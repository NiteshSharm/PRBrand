using './main.bicep'

// Copy to an ignored local file before use. These are illustrative values only.
param prefix = 'erio'
param location = 'westeurope'
param sqlAdminObjectId = '00000000-0000-0000-0000-000000000000'
param sqlAdminName = 'erio-dev-sql-admins'

// Keep false until identities, provider roles, OIDC, images and migration are ready.
param deployRuntime = false
