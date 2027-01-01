<#
.SYNOPSIS
Builds the backend into this repository's output directory.

The backend source repository is never modified by this script. Compiled output
goes to output/backend, NuGet packages to output/nuget, and mutable local state
(secrets, accounts, logs) goes to output/runtime.
#>
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [string]$TapPath = $env:TAP_PATH,
    [string]$OutputDirectory = '',
    [string]$NuGetDirectory = ''
)

$ErrorActionPreference = 'Stop'
$scriptRoot = $PSScriptRoot
. (Join-Path $scriptRoot 'Cdpt.Runtime.ps1')
$repoRoot = Get-CdptRepositoryRoot -ScriptRoot $scriptRoot

if ([string]::IsNullOrWhiteSpace($TapPath)) {
    throw 'OpenTAP path is not configured. Set TAP_PATH or pass -TapPath.'
}
$TapPath = [System.IO.Path]::GetFullPath($TapPath)
$backend = Join-Path $repoRoot 'CDPT.Backend'
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) { $OutputDirectory = Join-Path $repoRoot 'output\backend' }
if ([string]::IsNullOrWhiteSpace($NuGetDirectory)) { $NuGetDirectory = Join-Path $repoRoot 'output\nuget' }
$OutputDirectory = [System.IO.Path]::GetFullPath($OutputDirectory)
$NuGetDirectory = [System.IO.Path]::GetFullPath($NuGetDirectory)

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet was not found on PATH.' }
foreach ($required in @('OpenTap.dll', 'OpenTap.Package.dll')) {
    if (-not (Test-Path -LiteralPath (Join-Path $TapPath $required) -PathType Leaf)) {
        throw "Required OpenTAP installation file not found: $(Join-Path $TapPath $required)"
    }
}
if (-not (Test-Path -LiteralPath (Join-Path $backend 'CDPT.Backend.sln') -PathType Leaf)) {
    throw "Backend solution not found: $backend"
}

$outputRoot = Split-Path -Parent $OutputDirectory
New-Item -ItemType Directory -Force -Path $outputRoot, $NuGetDirectory | Out-Null
$stagingRoot = Join-Path $outputRoot ('.staging\backend-' + (Get-Date).ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$artifactsRoot = Join-Path $outputRoot '.build\backend'
New-Item -ItemType Directory -Force -Path $stagingRoot | Out-Null
if (Test-Path -LiteralPath $artifactsRoot) { Remove-Item -LiteralPath $artifactsRoot -Recurse -Force }
New-Item -ItemType Directory -Force -Path $artifactsRoot | Out-Null

function Invoke-Dotnet {
    param(
        [Parameter(Mandatory = $true)][string]$Step,
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [string[]]$ExtraArguments = @()
    )
    # Keep every generated obj/bin artifact under output/.build, never under
    # the source repository. Explicit publish outputs still land in staging.
    & dotnet @Arguments --artifacts-path $artifactsRoot @ExtraArguments --nologo
    if ($LASTEXITCODE -ne 0) { throw "$Step failed with exit code $LASTEXITCODE." }
}
function Assert-File {
    param([string]$Path, [string]$Description)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "$Description was not produced: $Path" }
}

try {
    $runnerOut = Join-Path $stagingRoot 'Runner'
    $runnerNet8 = Join-Path $runnerOut 'net8'
    $runnerNet48 = Join-Path $runnerOut 'net48'
    $executionOut = Join-Path $stagingRoot 'ExecutionApi'
    $authoringOut = Join-Path $stagingRoot 'AuthoringApi'
    foreach ($dir in @($runnerNet8, $runnerNet48, $executionOut, $authoringOut)) { New-Item -ItemType Directory -Force $dir | Out-Null }

    Write-Host "[backend] TAP_PATH=$TapPath"
    Write-Host "[backend] Output=$OutputDirectory"
    $projects = @(
        @{ Step = 'Execution API'; Project = 'src\CDPT.Execution.Api\CDPT.Execution.Api.csproj'; Out = $executionOut; Args = @() },
        @{ Step = 'Authoring API'; Project = 'src\CDPT.Authoring.Api\CDPT.Authoring.Api.csproj'; Out = $authoringOut; Args = @() },
        @{ Step = 'Runner net8'; Project = 'src\CDPT.Runner.Host\CDPT.Runner.Host.csproj'; Out = $runnerNet8; Args = @() },
        @{ Step = 'Runner net48'; Project = 'src\CDPT.Runner.Host.Net48\CDPT.Runner.Host.Net48.csproj'; Out = $runnerNet48; Args = @('-f', 'net48') }
    )
    foreach ($p in $projects) {
        $arguments = @('publish', (Join-Path $backend $p.Project), '-c', $Configuration, '-o', $p.Out, "-p:TapPath=$TapPath") + $p.Args
        Invoke-Dotnet -Step $p.Step -Arguments $arguments
    }

    foreach ($apiOut in @($executionOut, $authoringOut)) {
        $engineArtifacts = @(Get-ChildItem -LiteralPath $apiOut -File | Where-Object { $_.Name -like 'OpenTap*.dll' -or $_.Name -like 'CDPT.OpenTap*.dll' })
        if ($engineArtifacts.Count -gt 0) { throw "Engine-specific assemblies leaked into the API output: $($engineArtifacts.Name -join ', ')" }
    }
    Assert-File (Join-Path $executionOut 'CDPT.Execution.Api.dll') 'Execution API'
    Assert-File (Join-Path $authoringOut 'CDPT.Authoring.Api.dll') 'Authoring API'
    Assert-File (Join-Path $runnerNet8 'CDPT.Runner.Host.exe') 'Runner net8'
    Assert-File (Join-Path $runnerNet48 'CDPT.Runner.Host.Net48.exe') 'Runner net48'

    # The SDK is packed for third-party TestStep authors and also deployed beside
    # the runners so user probes can load the same read-only contract at runtime.
    $contracts = Join-Path $backend 'src\CDPT.DutContext.Contracts\CDPT.DutContext.Contracts.csproj'
    $sdk = Join-Path $backend 'src\CDPT.DutContext.Sdk\CDPT.DutContext.Sdk.csproj'
    # OpenTAP's package targets default this generated file to <project>/obj.
    # Redirect it explicitly so packing never creates source-tree artifacts.
    $sdkOpenTapProps = Join-Path $artifactsRoot 'opentap\CDPT.DutContext.Sdk.opentap.g.props'
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $sdkOpenTapProps) | Out-Null
    $sdkExtraArguments = @("-p:OpenTapAutogeneratedMsBuildReferenceFile=$sdkOpenTapProps")
    foreach ($project in @($contracts, $sdk)) {
        $extra = @()
        if ($project -eq $sdk) { $extra = $sdkExtraArguments }
        Invoke-Dotnet -Step "Pack $([IO.Path]::GetFileNameWithoutExtension($project))" -Arguments @('pack', $project, '-c', $Configuration, '-o', $NuGetDirectory) -ExtraArguments $extra
    }
    $versionXml = [xml](Get-Content -Raw -LiteralPath (Join-Path $backend 'Directory.Build.props'))
    $version = [string](@($versionXml.SelectNodes('/Project/PropertyGroup/Version') | ForEach-Object { $_.InnerText }) | Select-Object -First 1)
    if ([string]::IsNullOrWhiteSpace($version)) { throw 'Backend Directory.Build.props does not declare a Version.' }
    Assert-File (Join-Path $NuGetDirectory "CDPT.DutContext.Contracts.$version.nupkg") 'DutContext contracts package'
    Assert-File (Join-Path $NuGetDirectory "CDPT.DutContext.Sdk.$version.nupkg") 'DutContext SDK package'
    Write-Host "[backend] NuGet packages: $NuGetDirectory"

    Invoke-Dotnet -Step 'DutContext SDK build' -Arguments @('build', $sdk, '-c', $Configuration) -ExtraArguments $sdkExtraArguments
    $sdkAssembly = Join-Path $artifactsRoot "bin\CDPT.DutContext.Sdk\$($Configuration.ToLowerInvariant())\CDPT.DutContext.Sdk.dll"
    Assert-File $sdkAssembly 'DutContext SDK assembly'
    foreach ($runnerDir in @($runnerNet8, $runnerNet48)) {
        foreach ($name in @('Dependencies', 'Packages')) {
            $staged = Join-Path $runnerDir $name
            if (Test-Path -LiteralPath $staged) { Remove-Item -LiteralPath $staged -Recurse -Force }
        }
        foreach ($name in @('OpenTap.dll', 'OpenTap.Package.dll')) {
            Copy-Item -LiteralPath (Join-Path $TapPath $name) -Destination (Join-Path $runnerDir $name) -Force
        }
        foreach ($name in @('CDPT.DutContext.Contracts.dll', 'CDPT.DutContext.Sdk.dll')) {
            $built = Join-Path $runnerDir $name
            if (-not (Test-Path -LiteralPath $built -PathType Leaf)) { Copy-Item -LiteralPath $sdkAssembly -Destination $built -Force }
        }
        Assert-File (Join-Path $runnerDir 'CDPT.DutContext.Contracts.dll') 'DutContext runtime contract'
        Assert-File (Join-Path $runnerDir 'CDPT.DutContext.Sdk.dll') 'DutContext runtime SDK'
    }
    # The linked net48 project does not include the net8 project's NLog file as
    # content; both runners share the same logging configuration schema.
    Copy-Item -LiteralPath (Join-Path $runnerNet8 'nlog.config') -Destination (Join-Path $runnerNet48 'nlog.config') -Force

    # Redirect NLog's basedir-relative default from output/backend/Logs into the
    # local runtime directory. Paths are relative to each executable's location.
    $logMappings = @(
        @{ Dir = $authoringOut; Old = '${basedir}/../Logs/AuthoringApi'; New = '${basedir}/../../runtime/logs/authoring' },
        @{ Dir = $executionOut; Old = '${basedir}/../Logs/ExecutionApi'; New = '${basedir}/../../runtime/logs/execution' },
        @{ Dir = $runnerNet8; Old = '${basedir}/../Logs/Runner'; New = '${basedir}/../../../runtime/logs/runner' },
        @{ Dir = $runnerNet48; Old = '${basedir}/../Logs/Runner'; New = '${basedir}/../../../runtime/logs/runner' }
    )
    foreach ($mapping in $logMappings) {
        $logConfig = Join-Path $mapping.Dir 'nlog.config'
        $text = [System.IO.File]::ReadAllText($logConfig)
        if (-not $text.Contains($mapping.Old)) { throw "Unexpected NLog logDir in $logConfig" }
        [System.IO.File]::WriteAllText($logConfig, $text.Replace($mapping.Old, $mapping.New), [System.Text.UTF8Encoding]::new($false))
    }

    if (Test-Path -LiteralPath $OutputDirectory) { Remove-Item -LiteralPath $OutputDirectory -Recurse -Force }
    Move-Item -LiteralPath $stagingRoot -Destination $OutputDirectory
    $stagingRoot = $null
}
finally {
    if ($stagingRoot -and (Test-Path -LiteralPath $stagingRoot)) { Remove-Item -LiteralPath $stagingRoot -Recurse -Force }
    if (Test-Path -LiteralPath $artifactsRoot) { Remove-Item -LiteralPath $artifactsRoot -Recurse -Force }
}

# Only runtime layout/secrets are initialized here. Existing state and accounts
# are preserved across backend rebuilds.
$runtime = Initialize-CdptRuntime -RepositoryRoot $repoRoot -TapPath $TapPath -BackendDirectory $OutputDirectory
Write-Host "[backend] Ready: $OutputDirectory"
Write-Host "[backend] Runtime state: $($runtime.RuntimeDirectory)"
