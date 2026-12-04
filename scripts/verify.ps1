#requires -Version 5.1
<#
.SYNOPSIS
Build/test verification only; optionally prepare a non-deployable Release bundle.
.DESCRIPTION
Uses the confirmed local/CI configuration names by default. Existing parameter
and environment overrides remain optional. See docs/operations.md. No cloud login
or deployment.
#>
[CmdletBinding()]
param(
    [string]$WebDirectory = $(if ($env:ERIO_WEB_DIRECTORY) { $env:ERIO_WEB_DIRECTORY } else { 'web' }),
    [ValidatePattern('^ERIOS-[A-Za-z0-9-]+$')]
    [string]$LocalDbInstance = 'ERIOS-Development',
    [string]$TestConnectionEnvironmentVariable = $(if ($env:ERIO_TEST_SQL_VARIABLE) { $env:ERIO_TEST_SQL_VARIABLE } else { 'ERIO_TEST_SQL_CONNECTION' }),
    [string]$DemoEnvironmentVariable = $(if ($env:ERIO_DEMO_VARIABLE) { $env:ERIO_DEMO_VARIABLE } else { 'LocalDemo__Enabled' }),
    [string]$OpenApiCheckScript = $(if ($env:ERIO_OPENAPI_CHECK_SCRIPT) { $env:ERIO_OPENAPI_CHECK_SCRIPT } else { 'api:check' }),
    [switch]$CreateLocalDb,
    [switch]$PrepareArtifacts
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = Split-Path -Parent $PSScriptRoot
$exitCode = 0
$createdLocalDb = $false
$localDb = $null
$savedEnvironment = @{}
$locationPushed = $false

function Invoke-Checked {
    param([string]$Executable, [string[]]$Arguments, [string]$Label)
    Write-Host "`n== $Label =="
    & $Executable @Arguments
    $code = $LASTEXITCODE
    if ($code -ne 0) {
        $failure = New-Object System.Exception("$Label failed (exit $code).")
        $failure.Data['ExitCode'] = $code
        throw $failure
    }
}

function Get-CheckedOutput {
    param([string]$Executable, [string[]]$Arguments)
    $lines = @(& $Executable @Arguments)
    $code = $LASTEXITCODE
    if ($code -ne 0) {
        $failure = New-Object System.Exception("$Executable failed (exit $code).")
        $failure.Data['ExitCode'] = $code
        throw $failure
    }
    return ($lines -join "`n").Trim()
}

function Set-TemporaryEnvironment {
    param([string]$Name, [AllowNull()][string]$Value)
    if (-not $savedEnvironment.ContainsKey($Name)) {
        $savedEnvironment[$Name] = [Environment]::GetEnvironmentVariable($Name, 'Process')
    }
    [Environment]::SetEnvironmentVariable($Name, $Value, 'Process')
}

function Assert-ConfigurationVariable {
    param([string]$Name, [string]$InputName)
    $reserved = @('PATH', 'PATHEXT', 'COMSPEC', 'SYSTEMROOT', 'TEMP', 'TMP',
        'ASPNETCORE_ENVIRONMENT', 'DOTNET_ENVIRONMENT', 'ASPNETCORE_URLS', 'CI')
    if ([string]::IsNullOrWhiteSpace($Name) -or $Name -notmatch '^[A-Za-z_][A-Za-z0-9_]*$' -or
        $reserved -contains $Name) {
        throw "$InputName must name the actual backend-owned environment variable. See docs/operations.md; no configuration key is guessed."
    }
}

function Find-LocalDb {
    $command = Get-Command SqlLocalDB.exe -ErrorAction SilentlyContinue
    if ($null -ne $command) { return $command.Source }
    $candidates = @(Get-ChildItem -Path "$env:ProgramFiles\Microsoft SQL Server\*\Tools\Binn\SqlLocalDB.exe" -File -ErrorAction SilentlyContinue |
        Sort-Object { [int]$_.Directory.Parent.Parent.Name } -Descending)
    if ($candidates.Count -eq 0) {
        throw 'SQL Server Express LocalDB is missing. Install an approved LocalDB development dependency; this script does not install SQL or use SQLite/in-memory substitutes.'
    }
    return $candidates[0].FullName
}

function Assert-TestResults {
    param([string]$Path, [string]$Label)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "$Label produced no TRX at $Path. A zero-test run is not verification."
    }
    [xml]$result = Get-Content -LiteralPath $Path -Raw
    $counters = $result.TestRun.ResultSummary.Counters
    if ([int]$counters.total -le 0 -or [int]$counters.executed -le 0 -or
        [int]$counters.passed -ne [int]$counters.total) {
        throw "$Label must execute and pass every selected test, with no skipped/inconclusive tests. Inspect $Path."
    }
    Write-Host "$Label passed: $($counters.passed) executed tests."
}

function Export-OfflineOpenApi {
    param([string]$Assembly, [string]$Destination, [string]$Label)
    # Program's implemented --export-openapi writes ../../contracts/openapi.json
    # relative to its content root. Sandbox that root; never rewrite owned contracts.
    $contentRoot = Join-Path $Destination 'src\Erio.Api'
    $null = New-Item -ItemType Directory -Path $contentRoot -Force
    $previousRoot = [Environment]::GetEnvironmentVariable('ASPNETCORE_CONTENTROOT', 'Process')
    Push-Location $contentRoot
    try {
        [Environment]::SetEnvironmentVariable('ASPNETCORE_CONTENTROOT', $contentRoot, 'Process')
        Invoke-Checked $dotnet @($Assembly, '--export-openapi') $Label | Out-Host
    }
    finally {
        [Environment]::SetEnvironmentVariable('ASPNETCORE_CONTENTROOT', $previousRoot, 'Process')
        Pop-Location
    }
    $document = Join-Path $Destination 'contracts\openapi.json'
    if (-not (Test-Path -LiteralPath $document -PathType Leaf)) {
        throw "$Label did not produce the expected scratch OpenAPI document. Ask backend to confirm its exporter; no contract is overwritten."
    }
    return $document
}

try {
    if ($env:OS -ne 'Windows_NT') {
        throw 'This verification entry point needs Windows and real SQL Server LocalDB. CI uses windows-latest.'
    }
    foreach ($marker in [Environment]::GetEnvironmentVariables().Keys) {
        if ($marker -match '^(WEBSITE|CONTAINER_APP|FUNCTIONS|KUBERNETES)' -or
            $marker -eq 'DOTNET_RUNNING_IN_CONTAINER') {
            throw "Hosted marker $marker is present. Synthetic/demo verification is local/ephemeral CI only."
        }
    }

    Push-Location $root
    $locationPushed = $true
    $webPath = [IO.Path]::GetFullPath((Join-Path $root $WebDirectory))
    if (-not $webPath.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'WebDirectory must be inside this workspace.'
    }
    $solution = Join-Path $root 'Erio.slnx'
    $apiProject = Join-Path $root 'src\Erio.Api\Erio.Api.csproj'
    $testProjects = @(
        (Join-Path $root 'tests\Erio.Api.Tests\Erio.Api.Tests.csproj'),
        (Join-Path $root 'tests\Erio.Providers.Tests\Erio.Providers.Tests.csproj')
    )
    $projects = @(
        (Join-Path $root 'src\Erio.Contracts\Erio.Contracts.csproj'),
        (Join-Path $root 'src\Erio.Ports\Erio.Ports.csproj'),
        (Join-Path $root 'src\Erio.Providers\Erio.Providers.csproj'),
        (Join-Path $root 'src\Erio.Application\Erio.Application.csproj'),
        $apiProject
    ) + $testProjects
    $workerProject = Join-Path $root 'src\Erio.Worker\Erio.Worker.csproj'
    $hasWorker = Test-Path -LiteralPath $workerProject -PathType Leaf
    if ($hasWorker) { $projects += $workerProject }
    elseif (Test-Path -LiteralPath (Split-Path -Parent $workerProject)) {
        throw 'Erio.Worker exists without its project. Finish the backend-owned worker before verification.'
    }
    $requiredFiles = $projects + @(
        $solution,
        (Join-Path $root 'global.json'),
        (Join-Path $webPath 'package.json'),
        (Join-Path $webPath 'package-lock.json')
    )
    $missing = @($requiredFiles | Where-Object { -not (Test-Path -LiteralPath $_ -PathType Leaf) })
    if ($missing.Count -gt 0) {
        throw ("Implementation prerequisites are missing; no checks were reported as passed:`n" +
            ($missing -join "`n") + "`nAsk Lead/backend/frontend to finish these owned inputs.")
    }
    [xml]$solutionDocument = Get-Content -LiteralPath $solution -Raw
    $solutionProjects = @($solutionDocument.SelectNodes('//Project[@Path]') |
        ForEach-Object { $_.GetAttribute('Path').Replace('\', '/') })
    foreach ($project in $projects) {
        $relativeProject = $project.Substring($root.Length + 1).Replace('\', '/')
        if ($solutionProjects -notcontains $relativeProject) {
            throw "Lead must register $relativeProject in Erio.slnx before solution verification. Operations does not edit the shared solution."
        }
    }

    Assert-ConfigurationVariable $TestConnectionEnvironmentVariable 'TestConnectionEnvironmentVariable / ERIO_TEST_SQL_VARIABLE'
    Assert-ConfigurationVariable $DemoEnvironmentVariable 'DemoEnvironmentVariable / ERIO_DEMO_VARIABLE'
    if ($TestConnectionEnvironmentVariable -eq $DemoEnvironmentVariable) {
        throw 'SQL and demo configuration must use distinct environment variables.'
    }
    if ([string]::IsNullOrWhiteSpace($OpenApiCheckScript)) {
        throw 'OpenAPI/client synchronization is unconfigured. Supply ERIO_OPENAPI_CHECK_SCRIPT naming the real npm check script after backend/frontend provide it. No --if-present or success placeholder is used.'
    }
    $package = Get-Content -LiteralPath (Join-Path $webPath 'package.json') -Raw | ConvertFrom-Json
    foreach ($scriptName in @('build', 'test', 'typecheck', 'format:check', $OpenApiCheckScript)) {
        $property = $package.scripts.PSObject.Properties[$scriptName]
        if ($null -eq $property -or [string]::IsNullOrWhiteSpace([string]$property.Value)) {
            throw "Missing npm script '$scriptName' in $WebDirectory/package.json. Its owner must implement it; verification never skips it."
        }
    }
    $dotnet = (Get-Command dotnet.exe -ErrorAction Stop).Source
    $node = (Get-Command node.exe -ErrorAction Stop).Source
    $npm = (Get-Command npm.cmd -ErrorAction Stop).Source
    $sdk = Get-CheckedOutput $dotnet @('--version')
    $nodeVersion = Get-CheckedOutput $node @('--version')
    $npmVersion = Get-CheckedOutput $npm @('--version')
    $globalJson = Get-Content -LiteralPath (Join-Path $root 'global.json') -Raw | ConvertFrom-Json
    & (Join-Path $root 'scripts\check-docker-sdk.ps1')
    $minimumSdk = [version]$globalJson.sdk.version
    if ($globalJson.sdk.rollForward -ne 'latestPatch' -or $globalJson.sdk.allowPrerelease -ne $false -or
        $sdk -notmatch '^\d+\.\d+\.\d+$') {
        throw "Expected a stable SDK under global.json latestPatch policy; resolved $sdk."
    }
    $resolvedSdk = [version]$sdk
    if ($resolvedSdk -lt $minimumSdk -or $resolvedSdk.Major -ne $minimumSdk.Major -or
        $resolvedSdk.Minor -ne $minimumSdk.Minor -or
        [math]::Floor($resolvedSdk.Build / 100) -ne [math]::Floor($minimumSdk.Build / 100)) {
        throw "Expected stable SDK $minimumSdk or a later patch in its feature band; resolved $sdk."
    }
    if ([version]$nodeVersion.TrimStart('v') -lt [version]'22.15.0' -or
        [version]$nodeVersion.TrimStart('v') -ge [version]'23.0.0' -or
        ([version]$npmVersion).Major -ne 10) {
        throw "Expected Node 22 LTS (at least 22.15.0) / npm 10; found $nodeVersion / $npmVersion."
    }
    Write-Host "Toolchain: .NET $sdk; Node $nodeVersion; npm $npmVersion."

    $commit = $null
    $releasePath = Join-Path $root '.local\artifacts\release'
    if ($PrepareArtifacts) {
        if ($env:GITHUB_ACTIONS -ne 'true' -or $env:GITHUB_SHA -notmatch '^[0-9a-fA-F]{40}$') {
            throw 'Immutable release preparation requires a real GitHub Actions checkout/commit identity. Local verification does not fabricate a commit or initialize Git.'
        }
        $commit = Get-CheckedOutput 'git' @('rev-parse', 'HEAD')
        if ($commit -ne $env:GITHUB_SHA) { throw 'Checkout HEAD does not match GITHUB_SHA.' }
        if (Test-Path -LiteralPath $releasePath) {
            throw 'Release output already exists. Use a fresh checkout; immutable bundles are never overwritten.'
        }
    }

    $localDb = Find-LocalDb
    if ($CreateLocalDb) {
        $expectedName = "ERIOS-CI-$env:GITHUB_RUN_ID-$env:GITHUB_RUN_ATTEMPT"
        if ($env:GITHUB_ACTIONS -ne 'true' -or $LocalDbInstance -ne $expectedName -or
            $LocalDbInstance -notmatch '^ERIOS-CI-[0-9]+-[0-9]+$') {
            throw 'CreateLocalDb is restricted to this CI run: ERIOS-CI-<run_id>-<run_attempt>. It never creates or removes MSSQLLocalDB or ERIOS-Development.'
        }
        $versionsText = Get-CheckedOutput $localDb @('versions')
        $versions = @([regex]::Matches($versionsText, '\((\d+\.\d+(?:\.\d+){0,2})\)') |
            ForEach-Object { [version]$_.Groups[1].Value } | Sort-Object -Descending)
        if ($versions.Count -eq 0) {
            throw 'No installed LocalDB version was discovered. Check the windows-latest runner image; SQL is not silently substituted or installed.'
        }
        $version = '{0}.{1}' -f $versions[0].Major, $versions[0].Minor
        Invoke-Checked $localDb @('create', $LocalDbInstance, $version, '-s') "Create isolated CI LocalDB ($version)"
        $createdLocalDb = $true
    }
    else {
        $null = Get-CheckedOutput $localDb @('info', $LocalDbInstance)
        Invoke-Checked $localDb @('start', $LocalDbInstance) "Start project LocalDB $LocalDbInstance"
    }

    Set-TemporaryEnvironment 'CI' 'true'
    Set-TemporaryEnvironment 'DOTNET_CLI_TELEMETRY_OPTOUT' '1'
    Set-TemporaryEnvironment 'DOTNET_ENVIRONMENT' 'Development'
    Set-TemporaryEnvironment 'ASPNETCORE_ENVIRONMENT' 'Development'
    Set-TemporaryEnvironment $DemoEnvironmentVariable 'true'
    foreach ($key in @('Oidc__Authority', 'Oidc__ClientId', 'Oidc__ClientSecret')) {
        Set-TemporaryEnvironment $key $null
    }
    $testDatabase = 'ErioTests_' + [guid]::NewGuid().ToString('N')
    # Backend owns additional per-test DB isolation, creation and teardown.
    # Never print this value, use a user's default instance, or target the demo DB.
    Set-TemporaryEnvironment $TestConnectionEnvironmentVariable (
        "Server=(localdb)\$LocalDbInstance;Database=$testDatabase;Integrated Security=true;Encrypt=true;TrustServerCertificate=true;Connect Timeout=15")

    Invoke-Checked $dotnet @('restore', $solution, '--nologo') 'Restore complete registered backend solution'
    Invoke-Checked $dotnet @('format', $solution, '--verify-no-changes', '--no-restore', '--verbosity', 'minimal') 'Format check complete registered backend solution'
    Invoke-Checked $dotnet @('build', $solution, '--configuration', 'Debug', '--no-restore', '--nologo',
        '-p:EnableLocalDemo=true', '-p:ContinuousIntegrationBuild=true') 'Build complete backend solution including Providers and both test projects (Debug)'
    $resultsPath = Join-Path $root ('.local\verification\TestResults\' + [guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $resultsPath -Force
    foreach ($testProject in $testProjects) {
        $testName = [IO.Path]::GetFileNameWithoutExtension($testProject)
        $trxName = "$testName.debug.trx"
        Invoke-Checked $dotnet @('test', $testProject, '--configuration', 'Debug', '--no-restore', '--no-build', '--nologo',
            '-p:EnableLocalDemo=true', '--logger', "trx;LogFileName=$trxName",
            '--results-directory', $resultsPath) "Backend tests: $testName (API tests use real SQL Server)"
        Assert-TestResults (Join-Path $resultsPath $trxName) "$testName Debug tests"
    }

    $scratchPath = Join-Path $root ('.local\verification\OpenApi\' + [guid]::NewGuid().ToString('N'))
    $debugAssembly = Join-Path (Split-Path -Parent $apiProject) 'bin\Debug\net10.0\Erio.Api.dll'
    $debugDocument = Export-OfflineOpenApi $debugAssembly (Join-Path $scratchPath 'debug') 'Export actual Debug OpenAPI offline to scratch'
    $committedDocument = Join-Path $root 'contracts\openapi.json'
    if (-not (Test-Path -LiteralPath $committedDocument -PathType Leaf)) {
        throw 'contracts/openapi.json is missing. Backend/Lead must deliberately export and review it; see the exact generation commands in docs/operations.md. Only a scratch document was generated.'
    }
    $expectedSchema = [IO.File]::ReadAllText($committedDocument).Replace("`r`n", "`n").TrimEnd()
    $actualSchema = [IO.File]::ReadAllText($debugDocument).Replace("`r`n", "`n").TrimEnd()
    if ($actualSchema -cne $expectedSchema) {
        throw 'Actual API OpenAPI differs from contracts/openapi.json. Have backend/Lead regenerate/review the contract, then frontend run npm.cmd --prefix web run api:generate. Verification never updates either committed file.'
    }
    Write-Host 'Actual API metadata matches the committed OpenAPI document (line endings normalized).'

    Push-Location $webPath
    try {
        Invoke-Checked $npm @('ci', '--no-audit', '--no-fund') 'Install locked frontend dependencies'
        Invoke-Checked $npm @('run', 'format:check') 'Frontend format check'
        Invoke-Checked $npm @('run', 'typecheck') 'Frontend type check'
        Invoke-Checked $npm @('run', 'test', '--', '--run') 'Frontend tests (nonwatch)'
        Invoke-Checked $npm @('run', 'build') 'Frontend production build'
        Invoke-Checked $npm @('run', $OpenApiCheckScript) 'OpenAPI and generated-client synchronization (required)'
        $checkClientImport = @'
const fs = require('node:fs');
const ts = require('typescript');
const file = 'src/api.ts';
const source = ts.createSourceFile(file, fs.readFileSync(file, 'utf8'), ts.ScriptTarget.Latest, true);
const generated = /^\.\/generated\/api-types(?:\.(?:ts|js))?$/;
let consumesGeneratedTypes = false;
function visit(node) {
  if (ts.isImportDeclaration(node) && node.importClause && generated.test(node.moduleSpecifier.text)) {
    consumesGeneratedTypes = true;
  }
  if (ts.isImportTypeNode(node) && ts.isLiteralTypeNode(node.argument) &&
      ts.isStringLiteral(node.argument.literal) && generated.test(node.argument.literal.text)) {
    consumesGeneratedTypes = true;
  }
  ts.forEachChild(node, visit);
}
visit(source);
if (!consumesGeneratedTypes) {
  console.error('src/api.ts does not consume generated/api-types. Frontend must replace temporary DTO mirrors with generated schema aliases; generation alone is not client synchronization.');
  process.exit(1);
}
console.log('Client module references generated schema types; strict typecheck enforces their usage.');
'@
        Invoke-Checked $node @('-e', $checkClientImport) 'Require the actual client to reference generated types'
    }
    finally { Pop-Location }

    if ($PrepareArtifacts) {
        Set-TemporaryEnvironment 'DOTNET_ENVIRONMENT' 'Production'
        Set-TemporaryEnvironment 'ASPNETCORE_ENVIRONMENT' 'Production'
        Set-TemporaryEnvironment $DemoEnvironmentVariable 'false'
        # A dirty generated contract is a failed release, not a new unreviewed input.
        $status = Get-CheckedOutput 'git' @('status', '--porcelain', '--untracked-files=normal')
        if (-not [string]::IsNullOrWhiteSpace($status)) {
            throw 'Verification changed or created non-ignored source files. Review/commit contract changes and rebuild from a clean checkout.'
        }
        $null = New-Item -ItemType Directory -Path $releasePath -Force
        $publishArguments = @('--configuration', 'Release', '--no-restore', '--nologo',
            '--self-contained', 'false', '-p:EnableLocalDemo=false', '-p:UseAppHost=false', '-p:DebugType=None',
            '-p:DebugSymbols=false', '-p:ContinuousIntegrationBuild=true', '-p:Deterministic=true')
        Invoke-Checked $dotnet (@('publish', $apiProject) + $publishArguments +
            @('--output', (Join-Path $releasePath 'api'))) 'Publish portable API (Release only)'
        $releaseDocument = Export-OfflineOpenApi (Join-Path $releasePath 'api\Erio.Api.dll') (
            Join-Path $scratchPath 'release') 'Inspect published Release API routes offline'
        $releaseSchema = Get-Content -LiteralPath $releaseDocument -Raw | ConvertFrom-Json
        if ($null -ne $releaseSchema.paths.PSObject.Properties['/api/auth/demo'] -or
            $null -eq $releaseSchema.paths.PSObject.Properties['/api/session']) {
            throw 'Published Release metadata contains the demo route or lacks the session route. No artifact may be uploaded.'
        }
        Write-Host 'Published Release route check passed: session exists; demo authentication route is absent.'
        $components = @('api', 'web')
        if ($hasWorker) {
            Invoke-Checked $dotnet (@('publish', $workerProject) + $publishArguments +
                @('--output', (Join-Path $releasePath 'worker'))) 'Publish portable worker (Release only)'
            $components += 'worker'
        }
        foreach ($component in @('api', 'worker')) {
            # Only a known file in this fresh generated payload is removed.
            # Do not publish local SQL/demo configuration or edit source settings.
            $developmentSettings = Join-Path $releasePath "$component\appsettings.Development.json"
            if (Test-Path -LiteralPath $developmentSettings -PathType Leaf) {
                Remove-Item -LiteralPath $developmentSettings -Force
            }
        }
        $distPath = Join-Path $webPath 'dist'
        if (-not (Test-Path -LiteralPath (Join-Path $distPath 'index.html') -PathType Leaf)) {
            throw 'Frontend build did not produce dist/index.html; no frontend success is inferred.'
        }
        Copy-Item -LiteralPath $distPath -Destination (Join-Path $releasePath 'web') -Recurse
        $unsafeFiles = @(Get-ChildItem -LiteralPath $releasePath -File -Recurse -Force |
            Where-Object { $_.Name -like '.env*' -or $_.Extension -in @('.pfx', '.p12', '.mdf', '.ldf', '.bak') })
        if ($unsafeFiles.Count -gt 0) {
            throw 'Bundle contains a forbidden environment/credential/database file. Remove it through its owner; no artifact should be uploaded.'
        }
        $manifest = [ordered]@{
            schemaVersion = 1
            commit = $commit
            repository = $env:GITHUB_REPOSITORY
            ref = $env:GITHUB_REF
            workflow = $env:GITHUB_WORKFLOW
            runId = $env:GITHUB_RUN_ID
            runAttempt = $env:GITHUB_RUN_ATTEMPT
            createdAtUtc = [DateTime]::UtcNow.ToString('o')
            toolchain = [ordered]@{ dotnet = $sdk; node = $nodeVersion; npm = $npmVersion }
            configuration = 'Release'
            target = 'portable-dotnet-and-static-web; not a container image'
            components = $components
            workerStatus = $(if ($hasWorker) { 'built; execution/health unverified' } else { 'absent; not packaged or verified' })
            verification = [ordered]@{
                backend = 'complete solution Debug build; API tests against real SQL Server LocalDB and provider tests, with separate passing TRX files'
                frontend = 'format/typecheck/nonwatch tests/build'
                contracts = "offline actual API metadata comparison; npm $OpenApiCheckScript"
                releaseSafety = 'EnableLocalDemo=false; published Release OpenAPI contains session but no demo route; Development settings excluded'
            }
            deployment = [ordered]@{
                status = 'UNCONFIGURED_NOT_AUTHORIZED'
                infrastructure = 'not supplied or provisioned'
                hostedSmoke = 'not run'
                migrations = 'not run against a hosted database'
                providers = 'no live providers called'
            }
        }
        $manifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $releasePath 'manifest.json') -Encoding UTF8
        $filesByRelativePath = @{}
        foreach ($file in Get-ChildItem -LiteralPath $releasePath -File -Recurse -Force) {
            $relative = $file.FullName.Substring($releasePath.Length + 1).Replace('\', '/')
            $filesByRelativePath[$relative] = $file.FullName
        }
        [string[]]$relativePaths = @($filesByRelativePath.Keys)
        [Array]::Sort($relativePaths, [StringComparer]::Ordinal)
        $checksums = foreach ($relative in $relativePaths) {
            $hash = (Get-FileHash -LiteralPath $filesByRelativePath[$relative] -Algorithm SHA256).Hash.ToLowerInvariant()
            "$hash  $relative"
        }
        $checksums | Set-Content -LiteralPath (Join-Path $releasePath 'checksums.sha256') -Encoding ASCII
        Write-Host "Immutable bundle prepared at $releasePath. Deployment: UNCONFIGURED_NOT_AUTHORIZED."
    }
    Write-Host 'Requested local/CI checks passed. This is not deployment, worker-health, or live-provider verification.'
}
catch {
    if ($_.Exception.Data.Contains('ExitCode') -and $null -ne $_.Exception.Data['ExitCode'] -and
        [int]$_.Exception.Data['ExitCode'] -ne 0) { $exitCode = [int]$_.Exception.Data['ExitCode'] }
    else { $exitCode = 1 }
    [Console]::Error.WriteLine($_.Exception.Message)
}
finally {
    if ($createdLocalDb -and $null -ne $localDb) {
        foreach ($arguments in @(@('stop', $LocalDbInstance, '-k'), @('delete', $LocalDbInstance))) {
            try {
                & $localDb @arguments
                $cleanupCode = $LASTEXITCODE
                if ($cleanupCode -ne 0) {
                    [Console]::Error.WriteLine("CI LocalDB cleanup failed (exit $cleanupCode) for $LocalDbInstance.")
                    if ($exitCode -eq 0) { $exitCode = $cleanupCode }
                }
            }
            catch {
                [Console]::Error.WriteLine("CI LocalDB cleanup failed for $LocalDbInstance. Inspect this runner.")
                if ($exitCode -eq 0) { $exitCode = 1 }
            }
        }
    }
    foreach ($name in $savedEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($name, $savedEnvironment[$name], 'Process')
    }
    if ($locationPushed) { Pop-Location }
}
exit $exitCode
