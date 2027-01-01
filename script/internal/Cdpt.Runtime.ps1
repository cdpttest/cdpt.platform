Set-StrictMode -Version Latest

function ConvertTo-CdptRuntimeJson {
    <# Write the generated runtime config with the same two-space JSON style as appsettings.json.
       Windows PowerShell 5.1's ConvertTo-Json aligns nested objects by their property-name width,
       so a tiny deterministic writer keeps generated files readable and stable across machines. #>
    param(
        [AllowNull()]$Value,
        [int]$Indent = 0
    )

    $padding = ' ' * ($Indent * 2)
    if ($null -eq $Value) { return 'null' }
    if ($Value -is [string]) { return (ConvertTo-Json -InputObject ([string]$Value) -Compress) }
    if ($Value -is [bool]) { if ($Value) { return 'true' } else { return 'false' } }
    if ($Value -is [System.ValueType]) {
        return [Convert]::ToString($Value, [System.Globalization.CultureInfo]::InvariantCulture)
    }

    $childIndent = $Indent + 1
    $childPadding = ' ' * ($childIndent * 2)
    if ($Value -is [System.Management.Automation.PSCustomObject]) {
        $mapped = [ordered]@{}
        foreach ($property in $Value.PSObject.Properties) { $mapped[$property.Name] = $property.Value }
        $Value = $mapped
    }
    if ($Value -is [System.Collections.IDictionary]) {
        if ($Value.Count -eq 0) { return '{}' }
        $properties = foreach ($key in $Value.Keys) {
            $keyText = ConvertTo-Json -InputObject ([string]$key) -Compress
            "$childPadding${keyText}: $(ConvertTo-CdptRuntimeJson -Value $Value[$key] -Indent $childIndent)"
        }
        return "{`r`n$($properties -join ",`r`n")`r`n$padding}"
    }
    if ($Value -is [System.Collections.IEnumerable]) {
        $items = @($Value)
        if ($items.Count -eq 0) { return '[]' }
        $values = foreach ($item in $items) {
            "$childPadding$(ConvertTo-CdptRuntimeJson -Value $item -Indent $childIndent)"
        }
        return "[`r`n$($values -join ",`r`n")`r`n$padding]"
    }
    throw "Runtime config contains an unsupported value type: $($Value.GetType().FullName)"
}

function Get-CdptRepositoryRoot {
    param([Parameter(Mandatory = $true)][string]$ScriptRoot)
    # Scripts live in <repo>\script (or ...\script\internal). Build outputs and
    # generated runtime state live under that same repository's output folder.
    $candidate = $ScriptRoot
    while ($candidate) {
        if (Test-Path -LiteralPath (Join-Path $candidate 'CDPT.Backend') -PathType Container) {
            return $candidate
        }
        $candidate = Split-Path -Parent $candidate
    }
    throw "Cannot locate the CDPT repository root from script path: $ScriptRoot"
}

function Initialize-CdptRuntime {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$RepositoryRoot,
        [Parameter(Mandatory = $true)][string]$TapPath,
        [Parameter(Mandatory = $true)][string]$BackendDirectory
    )

    $runtime = Join-Path $RepositoryRoot 'output\runtime'
    foreach ($relative in @(
        '',
        'data',
        'artifacts',
        'testlogs',
        'pids',
        'logs\authoring',
        'logs\execution',
        'logs\runner'
    )) {
        $directory = if ($relative) { Join-Path $runtime $relative } else { $runtime }
        New-Item -ItemType Directory -Force -Path $directory | Out-Null
    }

    $configPath = Join-Path $runtime 'appsettings.Local.json'
    if (-not (Test-Path -LiteralPath $configPath -PathType Leaf)) {
        $bytes = New-Object byte[] 48
        $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
        try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
        $jwtKey = [Convert]::ToBase64String($bytes)
        $config = [ordered]@{
            Auth = [ordered]@{
                JwtKey = $jwtKey
                DatabasePath = (Join-Path $runtime 'data\users.bin')
                TokenHours = 8
            }
            Runner = [ordered]@{
                ArtifactsDirectory = (Join-Path $runtime 'artifacts')
                TestLogDirectory = (Join-Path $runtime 'testlogs')
            }
            OpenTapPaths = [ordered]@{
                TapPath = $TapPath
                CdptPath = $BackendDirectory
            }
        }
        $json = ConvertTo-CdptRuntimeJson -Value $config
        [System.IO.File]::WriteAllText($configPath, "$json`r`n", [System.Text.UTF8Encoding]::new($false))
    }

    $config = Get-Content -Raw -LiteralPath $configPath | ConvertFrom-Json
    $configChanged = $false

    # Runtime-generated absolute paths move with the repository. If an existing
    # generated config still points at the runtime folder from a previous
    # checkout location, rebase only those generated paths; never rewrite an
    # explicitly customized database or artifact directory.
    $storedDatabasePath = [string]$config.Auth.DatabasePath
    if ($storedDatabasePath) {
        $storedDatabaseParent = Split-Path -Parent $storedDatabasePath
        if ((Split-Path -Leaf $storedDatabaseParent) -eq 'data' -and
            (Split-Path -Leaf (Split-Path -Parent $storedDatabaseParent)) -eq 'runtime') {
            $previousRuntime = Split-Path -Parent $storedDatabaseParent
            $runtimePrefix = $previousRuntime.TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
            if (-not [string]::Equals($previousRuntime, $runtime, [System.StringComparison]::OrdinalIgnoreCase)) {
                if ($storedDatabasePath.StartsWith($runtimePrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
                    $config.Auth.DatabasePath = Join-Path $runtime $storedDatabasePath.Substring($runtimePrefix.Length)
                    $configChanged = $true
                }
                foreach ($propertyName in @('ArtifactsDirectory', 'TestLogDirectory')) {
                    $property = $config.Runner.PSObject.Properties[$propertyName]
                    if (-not $property) { continue }
                    $storedPath = [string]$property.Value
                    if ($storedPath.StartsWith($runtimePrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
                        $property.Value = Join-Path $runtime $storedPath.Substring($runtimePrefix.Length)
                        $configChanged = $true
                    }
                }
            }
        }
    }
    foreach ($entry in @(@('TapPath', $TapPath), @('CdptPath', $BackendDirectory))) {
        $property = $config.OpenTapPaths.PSObject.Properties[$entry[0]]
        if (-not $property) {
            $config.OpenTapPaths | Add-Member -NotePropertyName $entry[0] -NotePropertyValue $entry[1]
            $configChanged = $true
        } elseif (-not [string]::Equals([string]$property.Value, $entry[1], [System.StringComparison]::OrdinalIgnoreCase)) {
            $property.Value = $entry[1]
            $configChanged = $true
        }
    }
    if ($configChanged) {
        $json = ConvertTo-CdptRuntimeJson -Value $config
        [System.IO.File]::WriteAllText($configPath, "$json`r`n", [System.Text.UTF8Encoding]::new($false))
    }

    if ([string]::IsNullOrWhiteSpace([string]$config.Auth.JwtKey) -or $config.Auth.JwtKey.Length -lt 32) {
        throw "Runtime config has an invalid Auth.JwtKey: $configPath"
    }
    $databasePath = [string]$config.Auth.DatabasePath
    if (-not [System.IO.Path]::IsPathRooted($databasePath)) {
        $databasePath = Join-Path $runtime $databasePath
    }
    $databaseDirectory = Split-Path -Parent $databasePath
    New-Item -ItemType Directory -Force -Path $databaseDirectory | Out-Null

    return [pscustomobject]@{
        RuntimeDirectory = $runtime
        ConfigPath = $configPath
        Config = $config
        DatabasePath = $databasePath
    }
}

function Set-CdptRuntimeEnvironment {
    param(
        [Parameter(Mandatory = $true)]$Runtime,
        [Parameter(Mandatory = $true)][string]$TapPath,
        [Parameter(Mandatory = $true)][string]$BackendDirectory
    )

    $env:TAP_PATH = $TapPath
    $env:CDPT_PATH = $BackendDirectory
    $env:Auth__JwtKey = [string]$Runtime.Config.Auth.JwtKey
    $env:Auth__DatabasePath = $Runtime.DatabasePath
    $env:Auth__TokenHours = [string]$Runtime.Config.Auth.TokenHours
    $env:Runner__ArtifactsDirectory = [string]$Runtime.Config.Runner.ArtifactsDirectory
    $env:Runner__TestLogDirectory = [string]$Runtime.Config.Runner.TestLogDirectory
}
