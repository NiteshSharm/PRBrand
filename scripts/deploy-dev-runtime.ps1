param(
    [Parameter(Mandatory)][ValidatePattern('^craibrandswclfligcdev\.azurecr\.io/erio-api@sha256:[0-9a-f]{64}$')][string]$ApiImage,
    [Parameter(Mandatory)][ValidatePattern('^craibrandswclfligcdev\.azurecr\.io/erio-worker@sha256:[0-9a-f]{64}$')][string]$WorkerImage,
    [switch]$Execute
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$config = Get-Content -LiteralPath (Join-Path $root 'infra/dev.pipeline.json') -Raw | ConvertFrom-Json
if (-not [string]::IsNullOrWhiteSpace($config.googleClientId) -and
    [string]::IsNullOrWhiteSpace($config.googleClientSecretName)) {
    throw 'Set googleClientSecretName in infra/dev.pipeline.json when enabling the Google OAuth client.'
}
$parameterFile = Join-Path $root '.local/dev-runtime.parameters.json'
$null = New-Item -ItemType Directory -Path (Split-Path -Parent $parameterFile) -Force

function Read-AzValue {
    param([string[]]$Arguments, [string]$Label)
    $result = & az @Arguments --output tsv --only-show-errors
    if ($LASTEXITCODE -ne 0) { throw "Could not read $Label from Azure." }
    return ($result | Out-String).Trim()
}

try {
    $account = & az account show --output json --only-show-errors | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or $account.id -ne $config.subscriptionId -or $account.tenantId -ne $config.tenantId) {
        throw 'Azure login must target the dev pipeline subscription and tenant in infra/dev.pipeline.json.'
    }

    $group = $config.resourceGroup
    $environment = & az containerapp env show -g $group -n $config.containerAppsEnvironment --output json --only-show-errors | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or -not $environment.id -or -not $environment.properties.defaultDomain) {
        throw 'The dev Container Apps environment is unavailable.'
    }
    $speechDomain = Read-AzValue @('cognitiveservices', 'account', 'show', '-g', $group,
        '-n', $config.speechResource, '--query', 'properties.customSubDomainName') 'Speech custom domain'
    if ($speechDomain -ne $config.speechCustomDomain) {
        if ($Execute) { throw "Speech needs the expected custom domain $($config.speechCustomDomain) before runtime deployment." }
        Write-Warning "Speech custom domain differs from $($config.speechCustomDomain). Preview uses the configured value, but deployment remains blocked."
    }
    $apiIdentity = & az identity show -g $group -n $config.apiIdentity --output json --only-show-errors | ConvertFrom-Json
    $workerIdentity = & az identity show -g $group -n $config.workerIdentity --output json --only-show-errors | ConvertFrom-Json
    $migrationIdentity = & az identity show -g $group -n $config.migrationIdentity --output json --only-show-errors | ConvertFrom-Json
    if (-not $apiIdentity.id -or -not $workerIdentity.id -or -not $migrationIdentity.id) {
        throw 'One or more dev runtime managed identities are unavailable.'
    }
    $sqlFqdn = Read-AzValue @('sql', 'server', 'show', '-g', $group, '-n', $config.sqlServer,
        '--query', 'fullyQualifiedDomainName') 'SQL server FQDN'
    $vaultUri = Read-AzValue @('keyvault', 'show', '-g', $group, '-n', $config.keyVault,
        '--query', 'properties.vaultUri') 'Key Vault URI'
    $registryServer = Read-AzValue @('acr', 'show', '-g', $group, '-n', $config.registry,
        '--query', 'loginServer') 'ACR login server'
    if ($registryServer -ne $config.registryServer) { throw 'ACR login server differs from the checked-in dev config.' }

    # This value is captured only in the ignored temporary parameter file. It
    # must not be printed, sent to GitHub outputs, or stored in the repository.
    $insightsId = "/subscriptions/$($config.subscriptionId)/resourceGroups/$group/providers/Microsoft.Insights/components/$($config.appInsights)"
    $insightsConnection = Read-AzValue @('resource', 'show', '--ids', $insightsId,
        '--query', 'properties.ConnectionString') 'Application Insights connection string'
    if (-not $insightsConnection) { throw 'Application Insights connection string is unavailable.' }

    $values = [ordered]@{
        baseName = 'aibrand-swc'
        environment = 'dev'
        location = $config.location
        tags = @{ application = 'erio'; workload = 'aibrand'; environment = 'dev'; region = $config.location; managedBy = 'bicep' }
        environmentId = $environment.id
        environmentDomain = $environment.properties.defaultDomain
        appInsightsConnectionString = $insightsConnection
        registryServer = $registryServer
        apiIdentityId = $apiIdentity.id
        apiIdentityClientId = $apiIdentity.clientId
        workerIdentityId = $workerIdentity.id
        workerIdentityClientId = $workerIdentity.clientId
        migrationIdentityId = $migrationIdentity.id
        migrationIdentityClientId = $migrationIdentity.clientId
        sqlServerFqdn = $sqlFqdn
        sqlDatabaseName = $config.sqlDatabase
        storageName = $config.storageAccount
        proxyTrustedNetwork = $config.proxyTrustedNetwork
        keyVaultUri = $vaultUri
        apiImage = $ApiImage
        workerImage = $WorkerImage
        oidcAuthority = $config.oidcAuthority
        oidcClientId = $config.oidcClientId
        oidcClientSecretName = $config.oidcClientSecretName
        googleClientId = $config.googleClientId
        googleClientSecretName = $config.googleClientSecretName
        modelEndpoint = $config.modelEndpoint
        modelDeployment = $config.modelDeployment
        speechEndpoint = "https://$($config.speechCustomDomain).cognitiveservices.azure.com/"
        curatedHosts = @($config.curatedHosts)
        # A rare bootstrap schedule prevents the Worker from racing the first migration.
        workerSchedule = '0 0 1 1 *'
        # Keep the API scaled to zero until the schema migration succeeds.
        apiMinReplicas = 0
        apiMaxReplicas = [int]$config.apiMaxReplicas
        # The schema does not exist until the migration Job has completed.
        apiReadinessPath = '/health/live'
    }
    $parameters = [ordered]@{}
    foreach ($name in $values.Keys) { $parameters[$name] = @{ value = $values[$name] } }
    [ordered]@{
        '$schema' = 'https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#'
        contentVersion = '1.0.0.0'
        parameters = $parameters
    } | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $parameterFile -Encoding utf8

    $deploymentName = "runtime-bootstrap-aibrand-swc-dev-$(Get-Date -Format yyyyMMddHHmmss)"
    $template = Join-Path $root 'infra/modules/runtime.bicep'
    $parameterArgument = "@$parameterFile"
    & az deployment group validate -g $group -n $deploymentName --template-file $template `
        --parameters $parameterArgument --query '{state:properties.provisioningState,error:properties.error}' `
        --output json --only-show-errors
    if ($LASTEXITCODE -ne 0) { throw 'Dev runtime Azure validation failed.' }
    & az deployment group what-if -g $group -n $deploymentName --template-file $template `
        --parameters $parameterArgument --result-format ResourceIdOnly --output json --only-show-errors
    if ($LASTEXITCODE -ne 0) { throw 'Dev runtime what-if failed.' }
    if (-not $Execute) { Write-Output 'Bootstrap preview complete. Re-run with -Execute to deploy, migrate and scale the API.'; return }

    & az deployment group create -g $group -n $deploymentName --template-file $template `
        --parameters $parameterArgument --query '{state:properties.provisioningState,error:properties.error}' `
        --output json --only-show-errors
    if ($LASTEXITCODE -ne 0) { throw 'Dev runtime deployment failed.' }

    $migrationJob = 'caj-aibrand-swc-migrate-dev'
    $execution = & az containerapp job start -g $group -n $migrationJob --output json --only-show-errors | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or -not $execution.name) { throw 'Could not start the dev migration job.' }
    $migrationPassed = $false
    for ($attempt = 0; $attempt -lt 40; $attempt++) {
        $status = Read-AzValue @('containerapp', 'job', 'execution', 'show', '-g', $group,
            '-n', $migrationJob, '--job-execution-name', $execution.name, '--query', 'properties.status') 'migration execution status'
        if ($status -eq 'Succeeded') { $migrationPassed = $true; break }
        if ($status -eq 'Failed') { throw "Dev migration job $($execution.name) failed." }
        Start-Sleep -Seconds 15
    }
    if (-not $migrationPassed) { throw "Dev migration job $($execution.name) did not finish in ten minutes." }

    $parameters.apiMinReplicas.value = [int]$config.apiMinReplicas
    $parameters.apiReadinessPath.value = '/health/readiness'
    $parameters.workerSchedule.value = $config.workerSchedule
    [ordered]@{
        '$schema' = 'https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#'
        contentVersion = '1.0.0.0'
        parameters = $parameters
    } | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $parameterFile -Encoding utf8
    $deploymentName = "runtime-ready-aibrand-swc-dev-$(Get-Date -Format yyyyMMddHHmmss)"
    & az deployment group validate -g $group -n $deploymentName --template-file $template `
        --parameters $parameterArgument --query '{state:properties.provisioningState,error:properties.error}' `
        --output json --only-show-errors
    if ($LASTEXITCODE -ne 0) { throw 'Dev runtime scaling validation failed.' }
    & az deployment group what-if -g $group -n $deploymentName --template-file $template `
        --parameters $parameterArgument --result-format ResourceIdOnly --output json --only-show-errors
    if ($LASTEXITCODE -ne 0) { throw 'Dev runtime scaling what-if failed.' }
    & az deployment group create -g $group -n $deploymentName --template-file $template `
        --parameters $parameterArgument --query '{state:properties.provisioningState,error:properties.error}' `
        --output json --only-show-errors
    if ($LASTEXITCODE -ne 0) { throw 'Dev runtime scaling deployment failed.' }

    $appUrl = "https://ca-aibrand-swc-api-dev.$($environment.properties.defaultDomain)"
    $ready = $false
    for ($attempt = 0; $attempt -lt 24; $attempt++) {
        try {
            $health = Invoke-RestMethod -Uri "$appUrl/health/readiness" -TimeoutSec 10
            if ($health.status -eq 'ready' -and $health.sql -eq 'ready') { $ready = $true; break }
        } catch {
            # A failed response is expected while the revision starts or SQL migrations settle.
        }
        Start-Sleep -Seconds 10
    }
    if (-not $ready) { throw "Dev API readiness did not succeed at $appUrl/health/readiness." }
    $sessionReady = $false
    for ($attempt = 0; $attempt -lt 12; $attempt++) {
        try {
            $session = Invoke-RestMethod -Uri "$appUrl/api/session" -TimeoutSec 10
            if (-not [string]::IsNullOrWhiteSpace($session.data.csrfToken)) { $sessionReady = $true; break }
        } catch {
            # A new revision may still be starting; the session check must pass before reporting success.
        }
        Start-Sleep -Seconds 5
    }
    if (-not $sessionReady) { throw "Dev API session and antiforgery token did not succeed at $appUrl/api/session." }
    $page = Invoke-WebRequest -Uri $appUrl -TimeoutSec 15
    if ($page.StatusCode -ne 200 -or $page.Content -notmatch 'id="root"') {
        throw "Dev web application did not serve its root page at $appUrl."
    }
    Write-Output "Dev runtime and migration succeeded; SQL readiness, session and the web root passed at $appUrl."
}
finally {
    if (Test-Path -LiteralPath $parameterFile -PathType Leaf) {
        Remove-Item -LiteralPath $parameterFile -Force
    }
}
