param(
    [Parameter(Mandatory)]
    [ValidateSet('dev', 'prod')]
    [string]$Environment,
    [Parameter(Mandatory)]
    [ValidateSet('foundation', 'roles', 'runtime')]
    [string]$Stage,
    [string]$ParameterFile,
    [switch]$AllowTrustedKeyVaultBypass,
    [switch]$Execute
)

$ErrorActionPreference = 'Stop'
$subscriptionId = '8d03b2a8-27a0-440c-af30-300d4dc54460'
$tenantId = 'd69cd215-cd24-4c0b-afd3-7f029755b0b9'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
        throw 'Azure CLI is required.'
    }
    if (-not $ParameterFile) { $ParameterFile = ".local/$Environment.bicepparam" }
    $resolvedFile = Resolve-Path -LiteralPath $ParameterFile -ErrorAction Stop

    $compiled = & az bicep build-params --file $resolvedFile.Path --stdout
    if ($LASTEXITCODE -ne 0) { throw "Could not compile $resolvedFile." }
    $outer = ($compiled | Out-String | ConvertFrom-Json)
    $values = ($outer.parametersJson | ConvertFrom-Json).parameters
    if ($values.environment.value -ne $Environment) {
        throw "The parameter file environment is not '$Environment'."
    }
    $location = [string]$values.location.value
    $resourceGroup = [string]$values.resourceGroupName.value
    if ($location -ne 'swedencentral') { throw 'This runbook currently targets swedencentral.' }
    if ($Environment -eq 'dev' -and $resourceGroup -ne 'rg-aibranding') {
        throw 'Dev must target the existing rg-aibranding resource group.'
    }
    if ($Environment -eq 'prod' -and $resourceGroup -eq 'rg-aibranding') {
        throw 'Prod must use a separate resource group.'
    }
    $adminId = [string]$values.sqlAdminObjectId.value
    $parsedId = [guid]::Empty
    if (-not [guid]::TryParse($adminId, [ref]$parsedId) -or $parsedId -eq [guid]::Empty) {
        throw 'Set sqlAdminObjectId to a real Entra group object ID.'
    }
    if ([string]$values.sqlAdminName.value -match '^REPLACE_') {
        throw 'Set sqlAdminName to the real Entra group name.'
    }

    $roles = $values.deployProviderRoles.value -eq $true
    $runtime = $values.deployRuntime.value -eq $true
    $createsKey = $values.createDataProtectionKey.value -eq $true
    if ($createsKey -and -not $AllowTrustedKeyVaultBypass) {
        throw 'Creating the Data Protection key enables trusted Azure services access to Key Vault. Review and pass -AllowTrustedKeyVaultBypass explicitly.'
    }
    if ($Stage -eq 'foundation' -and ($roles -or $runtime)) {
        throw 'Foundation requires deployProviderRoles=false and deployRuntime=false.'
    }
    if ($Stage -eq 'roles' -and (-not $roles -or $runtime)) {
        throw 'Roles requires deployProviderRoles=true and deployRuntime=false.'
    }
    if ($Stage -eq 'runtime' -and (-not $roles -or -not $runtime)) {
        throw 'Runtime requires deployProviderRoles=true and deployRuntime=true.'
    }
    if ($roles) {
        foreach ($name in @('foundryResourceGroupName', 'foundryResourceName', 'speechResourceGroupName')) {
            if (-not $values.$name.value -or [string]$values.$name.value -match '^REPLACE_') {
                throw "Set $name to the actual existing provider resource before assigning roles."
            }
        }
    }
    if ($runtime) {
        foreach ($name in @('apiImage', 'workerImage')) {
            if ([string]$values.$name.value -notmatch '@sha256:[0-9a-f]{64}$') {
                throw "Set $name to an immutable container image digest."
            }
        }
        foreach ($name in @('oidcAuthority', 'oidcClientId', 'oidcClientSecretName', 'modelDeployment')) {
            if (-not $values.$name.value -or [string]$values.$name.value -match '^REPLACE_') {
                throw "Set $name before deploying the runtime."
            }
        }
        if ([string]$values.modelEndpoint.value -notmatch '^https://[a-z0-9-]+\.openai\.azure\.com/$') {
            throw 'modelEndpoint must be the Azure OpenAI resource root URL.'
        }
        if ($values.createSpeech.value -ne $true -and
            [string]$values.speechEndpoint.value -notmatch '^https://[a-z0-9-]+\.cognitiveservices\.azure\.com/$') {
            throw 'Existing Speech requires its custom-subdomain root endpoint.'
        }
    }

    $accountJson = & az account show --output json
    if ($LASTEXITCODE -ne 0) {
        throw "Azure login is unavailable. Run az login --tenant $tenantId, then retry."
    }
    $account = $accountJson | Out-String | ConvertFrom-Json
    if ($account.id -ne $subscriptionId -or $account.tenantId -ne $tenantId) {
        throw "Select subscription $subscriptionId in tenant $tenantId before continuing."
    }
    & az account get-access-token --resource https://management.azure.com/ --query expiresOn --output tsv | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Azure login cannot obtain a management token. Run az login --tenant $tenantId, then retry."
    }

    $deploymentName = "infra-$Environment-$Stage-$(Get-Date -Format yyyyMMddHHmmss)"
    Write-Output "Validating $Environment $Stage in $resourceGroup ($location)."
    & az deployment sub validate --name $deploymentName --location $location --parameters $resolvedFile.Path
    if ($LASTEXITCODE -ne 0) { throw 'Azure deployment validation failed.' }
    & az deployment sub what-if --name $deploymentName --location $location --parameters $resolvedFile.Path
    if ($LASTEXITCODE -ne 0) { throw 'Azure what-if failed.' }
    if ($Execute) {
        & az deployment sub create --name $deploymentName --location $location --parameters $resolvedFile.Path
        if ($LASTEXITCODE -ne 0) { throw 'Azure deployment failed.' }
    } else {
        Write-Output 'Preview complete. Re-run with -Execute to deploy this stage.'
    }
} finally {
    Pop-Location
}
