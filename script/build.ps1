<#
.SYNOPSIS
Builds the CDPT backend, NuGet SDK packages and/or the frontend.

Outputs stay under this repository's output/ directory, outside the source
projects. Run this from the repository root or call it by path.
OpenTAP is an external dependency: pass -TapPath or set TAP_PATH.
#>
[CmdletBinding()]
param(
    [ValidateSet('all', 'backend', 'frontend')]
    [string]$Target = 'all',
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [ValidateSet('multi', 'production', 'development')]
    [string]$Mode = 'multi',
    [string]$TapPath = $env:TAP_PATH,
    [string]$BackendOutputDirectory = '',
    [string]$FrontendOutputDirectory = '',
    [string]$NuGetDirectory = '',
    [string]$ExecutionApiBaseUrl = '',
    [string]$AuthoringApiBaseUrl = '',
    [switch]$NoInstall
)

$ErrorActionPreference = 'Stop'
$internal = Join-Path $PSScriptRoot 'internal'

if ($Target -in @('all', 'backend')) {
    $backendArgs = @{ Configuration = $Configuration }
    if (-not [string]::IsNullOrWhiteSpace($TapPath)) { $backendArgs.TapPath = $TapPath }
    if (-not [string]::IsNullOrWhiteSpace($BackendOutputDirectory)) { $backendArgs.OutputDirectory = $BackendOutputDirectory }
    if (-not [string]::IsNullOrWhiteSpace($NuGetDirectory)) { $backendArgs.NuGetDirectory = $NuGetDirectory }
    & (Join-Path $internal 'build-backend.ps1') @backendArgs
    if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

if ($Target -in @('all', 'frontend')) {
    $frontendArgs = @{ Mode = $Mode; NoInstall = [bool]$NoInstall }
    if (-not [string]::IsNullOrWhiteSpace($FrontendOutputDirectory)) { $frontendArgs.OutputDirectory = $FrontendOutputDirectory }
    if (-not [string]::IsNullOrWhiteSpace($ExecutionApiBaseUrl)) { $frontendArgs.ExecutionApiBaseUrl = $ExecutionApiBaseUrl }
    if (-not [string]::IsNullOrWhiteSpace($AuthoringApiBaseUrl)) { $frontendArgs.AuthoringApiBaseUrl = $AuthoringApiBaseUrl }
    & (Join-Path $internal 'build-frontend.ps1') @frontendArgs
    if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

Write-Host "[cdpt] Build complete: $Target ($Configuration, $Mode)"
