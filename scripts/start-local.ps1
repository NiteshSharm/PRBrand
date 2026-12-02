#requires -Version 5.1
<#
.SYNOPSIS
Run the synthetic, loopback-only API and Vite; Ctrl+C cleans up owned processes.
.DESCRIPTION
No database migration or seeding happens unless explicitly requested.
Configuration keys are backend-owned inputs; see docs/operations.md.
#>
[CmdletBinding()]
param(
    [string]$WebDirectory = $(if ($env:ERIO_WEB_DIRECTORY) { $env:ERIO_WEB_DIRECTORY } else { 'web' }),
    [string]$ApiConnectionEnvironmentVariable = $(if ($env:ERIO_API_SQL_VARIABLE) { $env:ERIO_API_SQL_VARIABLE } else { 'ConnectionStrings__Editorial' }),
    [string]$DemoEnvironmentVariable = $(if ($env:ERIO_DEMO_VARIABLE) { $env:ERIO_DEMO_VARIABLE } else { 'LocalDemo__Enabled' }),
    [ValidateRange(15, 600)]
    [int]$StartupTimeoutSeconds = 120,
    [switch]$Migrate,
    [switch]$Seed
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = Split-Path -Parent $PSScriptRoot
$exitCode = 0
$locationPushed = $false
$savedEnvironment = @{}
$ownedProcesses = New-Object 'System.Collections.Generic.List[object]'
$lastReadinessFailure = 'not probed'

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
        throw "$InputName must name the actual backend-owned environment variable. See docs/operations.md; the launcher does not guess application configuration keys."
    }
}

function Assert-PortFree {
    param([int]$Port)
    foreach ($address in @([Net.IPAddress]::Loopback, [Net.IPAddress]::IPv6Loopback)) {
        if ($address.AddressFamily -eq [Net.Sockets.AddressFamily]::InterNetworkV6 -and
            -not [Net.Sockets.Socket]::OSSupportsIPv6) { continue }
        $listener = New-Object Net.Sockets.TcpListener($address, $Port)
        try { $listener.Start() }
        catch {
            throw "Loopback port $Port is in use/unavailable. Stop the known owning process yourself; this script never kills an unrelated listener."
        }
        finally { $listener.Stop() }
    }
}

function Start-OwnedProcess {
    param([string]$Executable, [string[]]$Arguments, [string]$WorkingDirectory, [string]$Label)
    # Keep the actual process handle. Windows PowerShell's Start-Process wrapper
    # can otherwise expose a null ExitCode after a fast finite CLI has exited.
    $startInfo = New-Object Diagnostics.ProcessStartInfo
    $startInfo.FileName = $Executable
    $startInfo.Arguments = $Arguments -join ' '
    $startInfo.WorkingDirectory = $WorkingDirectory
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $false
    $process = New-Object Diagnostics.Process
    $process.StartInfo = $startInfo
    if (-not $process.Start()) {
        $process.Dispose()
        throw "Could not start owned $Label."
    }
    $record = [pscustomobject]@{
        Process = $process
        Id = $process.Id
        StartedUtc = $process.StartTime.ToUniversalTime()
        Label = $Label
    }
    $ownedProcesses.Add($record)
    Write-Host "Started $Label (PID $($record.Id))."
    return $record
}

function Assert-OwnedProcessRunning {
    param($Record)
    $Record.Process.Refresh()
    if ($Record.Process.HasExited) {
        $Record.Process.WaitForExit()
        $code = $Record.Process.ExitCode
        $failure = New-Object System.Exception("$($Record.Label) exited before shutdown (exit $code). Review its local console output.")
        # A server exiting zero before readiness is still a failed launch.
        $failure.Data['ExitCode'] = $(if ($null -eq $code -or $code -eq 0) { 1 } else { $code })
        throw $failure
    }
}

function Stop-OwnedProcessTree {
    param($Record)
    # Snapshot only descendants of this exact owned PID. Never kill by name/port.
    $current = Get-Process -Id $Record.Id -ErrorAction SilentlyContinue
    if ($null -ne $current -and $current.StartTime.ToUniversalTime() -ne $Record.StartedUtc) {
        Write-Warning "PID $($Record.Id) was reused; refusing to touch it or its descendants."
        return
    }
    $descendants = New-Object 'System.Collections.Generic.List[object]'
    $pending = New-Object 'System.Collections.Generic.Queue[int]'
    $pending.Enqueue([int]$Record.Id)
    while ($pending.Count -gt 0) {
        $parentId = $pending.Dequeue()
        $children = @(Get-CimInstance Win32_Process -Filter "ParentProcessId = $parentId" -ErrorAction Stop)
        foreach ($child in $children) {
            if ($child.CreationDate.ToUniversalTime() -ge $Record.StartedUtc) {
                $descendants.Add([pscustomobject]@{
                    Id = [int]$child.ProcessId
                    StartedUtc = $child.CreationDate.ToUniversalTime()
                })
                $pending.Enqueue([int]$child.ProcessId)
            }
        }
    }
    # Stop the producer before its helpers so it cannot spawn more children or
    # report helper-disconnection failures during deliberate shutdown.
    $process = Get-Process -Id $Record.Id -ErrorAction SilentlyContinue
    if ($null -ne $process -and -not $process.HasExited -and
        $process.StartTime.ToUniversalTime() -eq $Record.StartedUtc) {
        Stop-Process -Id $Record.Id -Force -ErrorAction Stop
        if (-not $process.WaitForExit(5000)) {
            throw "Owned PID $($Record.Id) did not exit after targeted termination."
        }
    }
    for ($index = $descendants.Count - 1; $index -ge 0; $index--) {
        $child = $descendants[$index]
        $process = Get-Process -Id $child.Id -ErrorAction SilentlyContinue
        if ($null -ne $process -and -not $process.HasExited) {
            # CIM truncates sub-microsecond precision; compare to that precision.
            $difference = [Math]::Abs(($process.StartTime.ToUniversalTime() - $child.StartedUtc).TotalMilliseconds)
            if ($difference -lt 1) {
                Stop-Process -Id $child.Id -Force -ErrorAction Stop
                if (-not $process.WaitForExit(5000)) {
                    throw "Owned child PID $($child.Id) did not exit after targeted termination."
                }
            }
        }
    }
}

function Test-LocalHttp {
    param([uri]$Uri, [switch]$Session)
    if (-not $Uri.IsLoopback -or $Uri.Scheme -ne 'http') {
        throw 'Readiness is restricted to fixed HTTP loopback endpoints.'
    }
    $response = $null
    $reader = $null
    try {
        $request = [Net.HttpWebRequest]::CreateHttp($Uri)
        $request.Proxy = $null
        $request.AllowAutoRedirect = $false
        $request.Timeout = 2000
        $request.ReadWriteTimeout = 2000
        $response = $request.GetResponse()
        if ([int]$response.StatusCode -ne 200) {
            $script:lastReadinessFailure = "HTTP $([int]$response.StatusCode) at $($Uri.AbsolutePath)"
            return $false
        }
        if ($Session) {
            $reader = New-Object IO.StreamReader($response.GetResponseStream())
            $body = $reader.ReadToEnd() | ConvertFrom-Json
            if ($body.data.demoEnabled -ne $true -or [string]::IsNullOrWhiteSpace($body.data.csrfToken)) {
                $script:lastReadinessFailure = 'Session did not advertise the explicitly enabled local demo and a CSRF token. Confirm the backend key, Debug demo compilation and loopback gates.'
                return $false
            }
        }
        return $true
    }
    catch {
        # Retry only as a failed probe, never turn a connection/JSON error into success.
        # Do not log a response body, cookies, CSRF token or exception payload.
        $script:lastReadinessFailure = "Loopback readiness probe failed ($($_.Exception.GetType().Name))."
        return $false
    }
    finally {
        if ($null -ne $reader) { $reader.Dispose() }
        if ($null -ne $response) { $response.Dispose() }
    }
}

function Wait-LocalReady {
    param($Record, [scriptblock]$Probe, [string]$Label)
    $deadline = [DateTime]::UtcNow.AddSeconds($StartupTimeoutSeconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        Assert-OwnedProcessRunning $Record
        if (& $Probe) {
            Assert-OwnedProcessRunning $Record
            Write-Host "$Label readiness passed."
            return
        }
        # Poll spacing is not a substitute for the HTTP/contract readiness check.
        Start-Sleep -Milliseconds 250
    }
    throw "$Label was not ready within $StartupTimeoutSeconds seconds. $script:lastReadinessFailure"
}

try {
    if ($env:OS -ne 'Windows_NT') {
        throw 'This local launcher requires Windows and the project-owned ERIOS-Development LocalDB instance.'
    }
    foreach ($marker in [Environment]::GetEnvironmentVariables().Keys) {
        if ($marker -match '^(WEBSITE|CONTAINER_APP|FUNCTIONS|KUBERNETES)' -or
            $marker -eq 'DOTNET_RUNNING_IN_CONTAINER') {
            throw "Hosted marker $marker is present. This synthetic local launcher must not run hosted."
        }
    }
    foreach ($name in @('DOTNET_ENVIRONMENT', 'ASPNETCORE_ENVIRONMENT')) {
        $value = [Environment]::GetEnvironmentVariable($name, 'Process')
        if ($value -and $value -ne 'Development') {
            throw "$name is not Development. Use a separate deliberate local shell; this launcher will not override a staging/production context."
        }
    }
    if ($Seed -and -not $Migrate) {
        throw 'Seed requires an explicit -Migrate -Seed invocation against the synthetic development database. Neither operation runs by default.'
    }
    Push-Location $root
    $locationPushed = $true
    $webPath = [IO.Path]::GetFullPath((Join-Path $root $WebDirectory))
    if (-not $webPath.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'WebDirectory must be inside this workspace.'
    }
    $apiDirectory = Join-Path $root 'src\Erio.Api'
    $apiProject = Join-Path $apiDirectory 'Erio.Api.csproj'
    $vite = Join-Path $webPath 'node_modules\vite\bin\vite.js'
    $requiredFiles = @($apiProject, (Join-Path $root 'global.json'),
        (Join-Path $webPath 'package.json'), (Join-Path $webPath 'package-lock.json'), $vite)
    $missing = @($requiredFiles | Where-Object { -not (Test-Path -LiteralPath $_ -PathType Leaf) })
    if ($missing.Count -gt 0) {
        throw ("Local prerequisites are missing:`n" + ($missing -join "`n") +
            "`nFinish the owner-supplied app/package, then run npm.cmd --prefix $WebDirectory ci --no-audit --no-fund if dependencies are missing.")
    }
    Assert-ConfigurationVariable $ApiConnectionEnvironmentVariable 'ApiConnectionEnvironmentVariable / ERIO_API_SQL_VARIABLE'
    Assert-ConfigurationVariable $DemoEnvironmentVariable 'DemoEnvironmentVariable / ERIO_DEMO_VARIABLE'
    if ($ApiConnectionEnvironmentVariable -eq $DemoEnvironmentVariable) {
        throw 'SQL and demo configuration must use distinct environment variables.'
    }
    $dotnet = (Get-Command dotnet.exe -ErrorAction Stop).Source
    $node = (Get-Command node.exe -ErrorAction Stop).Source
    $sdk = (& $dotnet --version)
    $code = $LASTEXITCODE
    if ($code -ne 0) {
        $failure = New-Object System.Exception("dotnet --version failed (exit $code).")
        $failure.Data['ExitCode'] = $code
        throw $failure
    }
    $globalJson = Get-Content -LiteralPath (Join-Path $root 'global.json') -Raw | ConvertFrom-Json
    $minimumSdk = [version]$globalJson.sdk.version
    $sdk = $sdk.Trim()
    if ($globalJson.sdk.rollForward -ne 'latestPatch' -or $globalJson.sdk.allowPrerelease -ne $false -or
        $sdk -notmatch '^\d+\.\d+\.\d+$') {
        throw "Expected a stable SDK under global.json latestPatch policy; found $sdk."
    }
    $resolvedSdk = [version]$sdk
    if ($resolvedSdk -lt $minimumSdk -or $resolvedSdk.Major -ne $minimumSdk.Major -or
        $resolvedSdk.Minor -ne $minimumSdk.Minor -or
        [math]::Floor($resolvedSdk.Build / 100) -ne [math]::Floor($minimumSdk.Build / 100)) {
        throw "Expected stable SDK $minimumSdk or a later patch in its feature band; found $sdk."
    }
    $nodeVersion = (& $node --version)
    $code = $LASTEXITCODE
    if ($code -ne 0) {
        $failure = New-Object System.Exception("node --version failed (exit $code).")
        $failure.Data['ExitCode'] = $code
        throw $failure
    }
    if ([version]$nodeVersion.Trim().TrimStart('v') -lt [version]'22.15.0' -or
        [version]$nodeVersion.Trim().TrimStart('v') -ge [version]'23.0.0') {
        throw "Expected Node 22 LTS (at least 22.15.0); found $nodeVersion."
    }
    Assert-PortFree 5180
    Assert-PortFree 5173
    $localDbCommand = Get-Command SqlLocalDB.exe -ErrorAction SilentlyContinue
    if ($null -eq $localDbCommand) {
        $candidates = @(Get-ChildItem -Path "$env:ProgramFiles\Microsoft SQL Server\*\Tools\Binn\SqlLocalDB.exe" -File -ErrorAction SilentlyContinue |
            Sort-Object { [int]$_.Directory.Parent.Parent.Name } -Descending)
        if ($candidates.Count -eq 0) { throw 'LocalDB is missing. Obtain the approved SQL Server Express LocalDB development dependency; see docs/operations.md.' }
        $localDb = $candidates[0].FullName
    }
    else { $localDb = $localDbCommand.Source }
    Invoke-Checked $localDb @('info', 'ERIOS-Development') 'Confirm project-owned LocalDB (no default instance access)'
    Invoke-Checked $localDb @('start', 'ERIOS-Development') 'Start project-owned LocalDB'

    Set-TemporaryEnvironment 'DOTNET_ENVIRONMENT' 'Development'
    Set-TemporaryEnvironment 'ASPNETCORE_ENVIRONMENT' 'Development'
    Set-TemporaryEnvironment 'ASPNETCORE_URLS' 'http://127.0.0.1:5180'
    Set-TemporaryEnvironment 'DOTNET_CLI_TELEMETRY_OPTOUT' '1'
    Set-TemporaryEnvironment $DemoEnvironmentVariable 'true'
    Set-TemporaryEnvironment $ApiConnectionEnvironmentVariable (
        'Server=(localdb)\ERIOS-Development;Database=Erio_Development;Integrated Security=true;Encrypt=true;TrustServerCertificate=true;Connect Timeout=15')

    Invoke-Checked $dotnet @('build', $apiProject, '--configuration', 'Debug', '--nologo',
        '-p:EnableLocalDemo=true') 'Build local API (Debug, explicit local-demo compilation)'
    $apiAssembly = Join-Path $apiDirectory 'bin\Debug\net10.0\Erio.Api.dll'
    if (-not (Test-Path -LiteralPath $apiAssembly -PathType Leaf)) {
        throw 'Backend build did not produce the expected net10.0 API assembly. Ask its owner to confirm the launch path.'
    }
    $quotedAssembly = '"' + $apiAssembly + '"'
    if ($Migrate) {
        $cliArguments = @($quotedAssembly, '--migrate')
        if ($Seed) { $cliArguments += '--seed-demo' }
        $cli = Start-OwnedProcess $dotnet $cliArguments $apiDirectory 'Explicit local migration/seed CLI'
        if (-not $cli.Process.WaitForExit($StartupTimeoutSeconds * 1000)) {
            throw 'Migration/seed CLI did not exit within the deadline. Backend must implement --migrate / --seed-demo as finite commands; no successful migration is inferred and no servers were launched.'
        }
        $cli.Process.WaitForExit()
        $code = $cli.Process.ExitCode
        if ($null -eq $code) {
            throw 'The migration/seed process exit status could not be read. No successful migration is inferred and no servers were launched.'
        }
        if ($code -ne 0) {
            $failure = New-Object System.Exception("Explicit local migration/seed failed (exit $code). No servers were launched.")
            $failure.Data['ExitCode'] = $code
            throw $failure
        }
        Write-Host 'Backend migration/seed CLI exited successfully; no hosted database was targeted.'
    }

    $api = Start-OwnedProcess $dotnet @($quotedAssembly) $apiDirectory 'API'
    Wait-LocalReady $api { Test-LocalHttp ([uri]'http://127.0.0.1:5180/api/session') -Session } 'API session'
    $quotedVite = '"' + $vite + '"'
    $web = Start-OwnedProcess $node @($quotedVite, '--host', '127.0.0.1', '--port', '5173', '--strictPort') $webPath 'Vite'
    Wait-LocalReady $web {
        if (-not (Test-LocalHttp ([uri]'http://127.0.0.1:5173/'))) { return $false }
        return (Test-LocalHttp ([uri]'http://127.0.0.1:5173/api/session') -Session)
    } 'Vite and same-origin API proxy'
    Write-Host "`nSynthetic local app: http://127.0.0.1:5173"
    Write-Host 'Ctrl+C stops only this launcher''s owned API/Vite processes and their descendants.'
    Write-Host 'The project LocalDB instance/database is kept for restart persistence. No providers or cloud resources are invoked by the launcher.'
    while ($true) {
        Assert-OwnedProcessRunning $api
        Assert-OwnedProcessRunning $web
        Start-Sleep -Milliseconds 500
    }
}
catch {
    if ($_.Exception.Data.Contains('ExitCode') -and $null -ne $_.Exception.Data['ExitCode'] -and
        [int]$_.Exception.Data['ExitCode'] -ne 0) { $exitCode = [int]$_.Exception.Data['ExitCode'] }
    else { $exitCode = 1 }
    [Console]::Error.WriteLine($_.Exception.Message)
}
finally {
    for ($index = $ownedProcesses.Count - 1; $index -ge 0; $index--) {
        try { Stop-OwnedProcessTree $ownedProcesses[$index] }
        catch {
            [Console]::Error.WriteLine("Cleanup failed for owned $($ownedProcesses[$index].Label), PID $($ownedProcesses[$index].Id). Inspect that exact PID; no broad kill was attempted.")
            if ($exitCode -eq 0) { $exitCode = 1 }
        }
        finally { $ownedProcesses[$index].Process.Dispose() }
    }
    foreach ($name in $savedEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($name, $savedEnvironment[$name], 'Process')
    }
    if ($locationPushed) { Pop-Location }
}
exit $exitCode
