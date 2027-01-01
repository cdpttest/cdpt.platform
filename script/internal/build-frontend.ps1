<#
.SYNOPSIS
Builds the frontend and stages it with its self-contained proxy server.
#>
[CmdletBinding()]
param(
    [ValidateSet('multi', 'production', 'development')]
    [string]$Mode = 'multi',
    [string]$OutputDirectory = '',
    [string]$ExecutionApiBaseUrl = '',
    [string]$AuthoringApiBaseUrl = '',
    [switch]$NoInstall
)

$ErrorActionPreference = 'Stop'
$scriptRoot = $PSScriptRoot
. (Join-Path $scriptRoot 'Cdpt.Runtime.ps1')
$repoRoot = Get-CdptRepositoryRoot -ScriptRoot $scriptRoot
$frontend = Join-Path $repoRoot 'CDPT.Frontend'
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) { $OutputDirectory = Join-Path $repoRoot 'output\frontend' }
$OutputDirectory = [System.IO.Path]::GetFullPath($OutputDirectory)
$outputRoot = Split-Path -Parent $OutputDirectory
New-Item -ItemType Directory -Force -Path $outputRoot | Out-Null
$stagingDirectory = Join-Path $outputRoot ('.staging\frontend-' + (Get-Date).ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))

$npm = Get-Command npm.cmd -ErrorAction SilentlyContinue
if (-not $npm) { throw 'npm.cmd was not found on PATH.' }
if (-not (Test-Path -LiteralPath (Join-Path $frontend 'package-lock.json'))) { throw "Frontend lockfile not found under $frontend" }
if (-not $NoInstall -and -not (Test-Path -LiteralPath (Join-Path $frontend 'node_modules\vite\package.json'))) {
    Push-Location $frontend
    try {
        & $npm.Source ci --no-audit --no-fund
        if ($LASTEXITCODE -ne 0) { throw "npm ci failed with exit code $LASTEXITCODE." }
    } finally { Pop-Location }
}

$env:VITE_APP_MODE = $Mode
$env:VITE_ENABLE_DEVELOPMENT = if ($Mode -eq 'production') { 'false' } else { 'true' }
if ($ExecutionApiBaseUrl) { $env:VITE_EXECUTION_API_BASE_URL = $ExecutionApiBaseUrl } else { Remove-Item Env:VITE_EXECUTION_API_BASE_URL -ErrorAction SilentlyContinue }
if ($AuthoringApiBaseUrl) { $env:VITE_AUTHORING_API_BASE_URL = $AuthoringApiBaseUrl } else { Remove-Item Env:VITE_AUTHORING_API_BASE_URL -ErrorAction SilentlyContinue }

Push-Location $frontend
try {
    & $npm.Source run type-check
    if ($LASTEXITCODE -ne 0) { throw "Frontend type-check failed with exit code $LASTEXITCODE." }
    # Vite owns the output path: emit straight to staging outside the source
    # checkout so the repository never contains a compiled dist directory.
    if (Test-Path -LiteralPath $stagingDirectory) { Remove-Item -LiteralPath $stagingDirectory -Recurse -Force }
    & $npm.Source run build -- --outDir $stagingDirectory --emptyOutDir
    if ($LASTEXITCODE -ne 0) { throw "Frontend build failed with exit code $LASTEXITCODE." }
    if (-not (Test-Path -LiteralPath (Join-Path $stagingDirectory 'index.html') -PathType Leaf)) { throw 'Frontend build did not produce index.html.' }
    $assets = @(Get-ChildItem -LiteralPath (Join-Path $stagingDirectory 'assets') -File -Recurse -ErrorAction SilentlyContinue)
    if ($assets.Count -eq 0) { throw 'Frontend build did not produce assets.' }

    if (Test-Path -LiteralPath $OutputDirectory) { Remove-Item -LiteralPath $OutputDirectory -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
    Copy-Item -Path (Join-Path $stagingDirectory '*') -Destination $OutputDirectory -Recurse -Force
    $serverSource = Join-Path $frontend 'server\cdptServer.mjs'
    if (-not (Test-Path -LiteralPath $serverSource -PathType Leaf)) { throw "Frontend proxy server not found: $serverSource" }
    $serverOut = Join-Path $OutputDirectory 'server'
    New-Item -ItemType Directory -Force -Path $serverOut | Out-Null
    Copy-Item -LiteralPath $serverSource -Destination (Join-Path $serverOut 'cdptServer.mjs') -Force
} finally {
    Pop-Location
    if (Test-Path -LiteralPath $stagingDirectory) { Remove-Item -LiteralPath $stagingDirectory -Recurse -Force }
}

Write-Host "[frontend] Mode=$Mode Output=$OutputDirectory"
Write-Host "[frontend] Start with script\run.ps1. Vite dev tooling is not used at runtime."
