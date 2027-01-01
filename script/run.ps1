<#
.SYNOPSIS
Starts the already-built CDPT backend and frontend from the repository's output/.

No compiler or Vite process is started here. Runtime configuration, accounts,
logs, artifacts and PIDs live under output/runtime and are not source-controlled.
OpenTAP is an external dependency: pass -TapPath or set TAP_PATH.
#>
[CmdletBinding()]
param(
    [ValidateSet('multi', 'production', 'development')]
    [string]$Mode = 'multi',
    [string]$TapPath = $env:TAP_PATH,
    [string]$BackendDirectory = '',
    [string]$FrontendDirectory = '',
    [int]$ExecutionPort = 5215,
    [int]$AuthoringPort = 5225,
    [int]$FrontendPort = 5173,
    [switch]$Stop
)

$ErrorActionPreference = 'Stop'
$scriptRoot = $PSScriptRoot
. (Join-Path $scriptRoot 'internal\Cdpt.Runtime.ps1')
$repoRoot = Get-CdptRepositoryRoot -ScriptRoot $scriptRoot
if ([string]::IsNullOrWhiteSpace($BackendDirectory)) { $BackendDirectory = Join-Path $repoRoot 'output\backend' }
if ([string]::IsNullOrWhiteSpace($FrontendDirectory)) { $FrontendDirectory = Join-Path $repoRoot 'output\frontend' }
$BackendDirectory = [System.IO.Path]::GetFullPath($BackendDirectory)
$FrontendDirectory = [System.IO.Path]::GetFullPath($FrontendDirectory)
$pidDirectory = Join-Path $repoRoot 'output\runtime\pids'

function Stop-RecordedProcess {
    param([string]$Name)
    $pidPath = Join-Path $pidDirectory "$Name.pid"
    if (-not (Test-Path -LiteralPath $pidPath -PathType Leaf)) { return }
    $recorded = (Get-Content -Raw -LiteralPath $pidPath).Trim()
    if ($recorded -match '^\d+$') {
        $process = Get-Process -Id ([int]$recorded) -ErrorAction SilentlyContinue
        if ($process -and -not $process.HasExited) {
            Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
            Write-Host "[stop] $Name (PID $recorded)"
        }
    }
    Remove-Item -LiteralPath $pidPath -Force -ErrorAction SilentlyContinue
}

if ($Stop) {
    foreach ($name in @('frontend', 'execution', 'authoring')) { Stop-RecordedProcess -Name $name }
    return
}

if ([string]::IsNullOrWhiteSpace($TapPath)) {
    throw 'OpenTAP path is not configured. Set TAP_PATH or pass -TapPath.'
}
$TapPath = [System.IO.Path]::GetFullPath($TapPath)
$runtime = Initialize-CdptRuntime -RepositoryRoot $repoRoot -TapPath $TapPath -BackendDirectory $BackendDirectory
$pidDirectory = Join-Path $runtime.RuntimeDirectory 'pids'

$required = @(
    (Join-Path $BackendDirectory 'ExecutionApi\CDPT.Execution.Api.dll'),
    (Join-Path $BackendDirectory 'AuthoringApi\CDPT.Authoring.Api.dll'),
    (Join-Path $FrontendDirectory 'index.html'),
    (Join-Path $FrontendDirectory 'server\cdptServer.mjs')
)
foreach ($item in $required) {
    if (-not (Test-Path -LiteralPath $item -PathType Leaf)) { throw "Build output is missing: $item. Run script\build.ps1 first." }
}
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet was not found on PATH.' }
if (-not (Get-Command node -ErrorAction SilentlyContinue)) { throw 'node was not found on PATH.' }
if (-not (Test-Path -LiteralPath (Join-Path $TapPath 'OpenTap.dll') -PathType Leaf)) { throw "TAP_PATH is not an OpenTAP installation: $TapPath" }

# Owned processes from a previous run are replaced. Only PIDs recorded under
# output/runtime/pids are touched; unrelated processes on these ports are not killed.
foreach ($name in @('frontend', 'execution', 'authoring')) { Stop-RecordedProcess -Name $name }

# Process environment is inherited by child APIs and their runners. It never
# writes the JWT secret into source repositories or compiled output.
Set-CdptRuntimeEnvironment -Runtime $runtime -TapPath $TapPath -BackendDirectory $BackendDirectory
$env:Kestrel__Endpoints__Http__Url = "http://127.0.0.1:$ExecutionPort"
$env:ASPNETCORE_URLS = "http://127.0.0.1:$ExecutionPort"
$accessMode = 'RemoteAuthenticated'
if ($runtime.Config.Auth.PSObject.Properties.Name -contains 'AccessMode') { $accessMode = [string]$runtime.Config.Auth.AccessMode }
$env:Execution__AccessMode = $accessMode

$started = @()
function Start-CdptProcess {
    param([string]$Name, [string]$FilePath, [string[]]$Arguments, [string]$WorkingDirectory, [hashtable]$Environment)
    $saved = @{}
    foreach ($key in $Environment.Keys) {
        $saved[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
        [Environment]::SetEnvironmentVariable($key, [string]$Environment[$key], 'Process')
    }
    try {
        $log = Join-Path $runtime.RuntimeDirectory "logs\$Name-process.log"
        $process = Start-Process -FilePath $FilePath -ArgumentList $Arguments -WorkingDirectory $WorkingDirectory -WindowStyle Hidden -RedirectStandardOutput $log -RedirectStandardError "$log.err" -PassThru
        [System.IO.File]::WriteAllText((Join-Path $pidDirectory "$Name.pid"), [string]$process.Id)
        return $process
    } finally {
        foreach ($key in $saved.Keys) { [Environment]::SetEnvironmentVariable($key, $saved[$key], 'Process') }
    }
}

if ($Mode -ne 'development') {
    $started += Start-CdptProcess -Name 'execution' -FilePath 'dotnet' -Arguments @('CDPT.Execution.Api.dll') -WorkingDirectory (Join-Path $BackendDirectory 'ExecutionApi') -Environment @{}
    Write-Host "Execution API: http://127.0.0.1:$ExecutionPort"
}
if ($Mode -ne 'production') {
    # Authoring shares auth settings/database but listens on its own Kestrel port.
    $authoringEnvironment = @{ Kestrel__Endpoints__Http__Url = "http://127.0.0.1:$AuthoringPort"; ASPNETCORE_URLS = "http://127.0.0.1:$AuthoringPort" }
    $started += Start-CdptProcess -Name 'authoring' -FilePath 'dotnet' -Arguments @('CDPT.Authoring.Api.dll') -WorkingDirectory (Join-Path $BackendDirectory 'AuthoringApi') -Environment $authoringEnvironment
    Write-Host "Authoring API: http://127.0.0.1:$AuthoringPort"
}

$frontendEnv = @{ CDPT_EXECUTION_API = "http://127.0.0.1:$ExecutionPort"; CDPT_AUTHORING_API = "http://127.0.0.1:$AuthoringPort"; CDPT_FRONTEND_HOST = '127.0.0.1'; CDPT_FRONTEND_PORT = [string]$FrontendPort }
$started += Start-CdptProcess -Name 'frontend' -FilePath 'node' -Arguments @('server\cdptServer.mjs') -WorkingDirectory $FrontendDirectory -Environment $frontendEnv
Write-Host "Frontend: http://127.0.0.1:$FrontendPort"
if ($Mode -eq 'production') { Write-Host 'Production mode: Authoring API is not started.' }
if ($Mode -eq 'development') { Write-Host 'Development mode: Execution API is not started.' }

$healthUrls = @()
if ($Mode -ne 'development') { $healthUrls += "http://127.0.0.1:$ExecutionPort/health" }
if ($Mode -ne 'production') { $healthUrls += "http://127.0.0.1:$AuthoringPort/health" }
$healthUrls += "http://127.0.0.1:$FrontendPort/health"
foreach ($url in $healthUrls) {
    $ready = $false
    for ($attempt = 0; $attempt -lt 80; $attempt++) {
        try {
            $response = Invoke-WebRequest -UseBasicParsing -Uri $url -TimeoutSec 2
            if ($response.StatusCode -eq 200) { $ready = $true; break }
        } catch { }
        if ($started | Where-Object { $_.HasExited }) { break }
        Start-Sleep -Milliseconds 500
    }
    if (-not $ready) {
        Write-Host "Health check failed: $url"
        Write-Host "Inspect logs under $(Join-Path $runtime.RuntimeDirectory 'logs')"
        throw "CDPT startup timed out: $url"
    }
    Write-Host "Healthy: $url"
}

if ($Mode -eq 'multi') { Write-Host 'CDPT is running in multi mode. Stop with: powershell -File script\run.ps1 -Stop' }
else { Write-Host "CDPT is running in $Mode mode. Stop with: powershell -File script\run.ps1 -Stop" }
