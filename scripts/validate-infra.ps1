param([string]$OutputDirectory = '.local/bicep-build')
$ErrorActionPreference = 'Stop'
if (-not (Get-Command az -ErrorAction SilentlyContinue)) { throw 'Azure CLI is required for Bicep validation.' }
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
& az bicep build --file infra/main.bicep --outdir $OutputDirectory
if ($LASTEXITCODE -ne 0) { throw 'infra/main.bicep did not compile.' }
& az bicep build-params --file infra/dev.example.bicepparam --outdir $OutputDirectory
if ($LASTEXITCODE -ne 0) { throw 'infra/dev.example.bicepparam did not compile.' }
Write-Output 'Dev Bicep and example parameters compiled.'
