param([string]$Root = (Split-Path -Parent $PSScriptRoot))

$ErrorActionPreference = 'Stop'
$sdkVersion = (Get-Content -LiteralPath (Join-Path $Root 'global.json') -Raw | ConvertFrom-Json).sdk.version
if ($sdkVersion -notmatch '^\d+\.\d+\.\d+$') { throw 'global.json must pin a stable SDK version.' }

foreach ($dockerfile in @('Dockerfile.api', 'Dockerfile.worker')) {
    $stages = @(Get-Content -LiteralPath (Join-Path $Root $dockerfile) |
        Where-Object { $_ -match '^FROM mcr\.microsoft\.com/dotnet/sdk:' })
    if ($stages.Count -ne 1 -or $stages[0] -cne "FROM mcr.microsoft.com/dotnet/sdk:$sdkVersion AS build") {
        throw "$dockerfile must build with the global.json SDK version $sdkVersion."
    }
}
Write-Output "Docker build SDKs match global.json ($sdkVersion)."
