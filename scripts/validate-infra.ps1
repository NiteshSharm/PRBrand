param([string]$OutputDirectory = '.local/bicep-build')
$ErrorActionPreference = 'Stop'
if (-not (Get-Command az -ErrorAction SilentlyContinue)) { throw 'Azure CLI is required for Bicep validation.' }
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
foreach ($template in @('infra/subscription.bicep', 'infra/main.bicep')) {
    & az bicep build --file $template --outdir $OutputDirectory
    if ($LASTEXITCODE -ne 0) { throw "$template did not compile." }
}
foreach ($parameters in @('infra/dev.example.bicepparam', 'infra/prod.example.bicepparam')) {
    & az bicep build-params --file $parameters --outdir $OutputDirectory
    if ($LASTEXITCODE -ne 0) { throw "$parameters did not compile." }
}
Write-Output 'Subscription and workload Bicep plus dev/prod example parameters compiled.'
