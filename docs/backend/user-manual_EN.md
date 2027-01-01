# CDPT Backend — Administrator and Operator Manual

**Product:** CDPT — Common Development & Production Test Platform  
**Version:** v0.0.1-alpha.1  
**Date:** 2026-12-31  
**Applies to:** `CDPT.Backend` (Authoring API, Execution API, Runner Host net8/net48, DUT Context Contracts/SDK) and `script/` build and run tooling.

This manual is the operational reference for installing, configuring, running and troubleshooting the backend. It describes the current source tree and operating configuration; the code and this manual are authoritative for current behaviour.

## 1. Components at a glance

| Component | Project / output | Runtime | Default listener | Role |
|---|---|---|---|---|
| Authoring API | `CDPT.Authoring.Api` → `output/backend/AuthoringApi` | .NET 8 (ASP.NET Core) | `http://127.0.0.1:5225` | TapPlan authoring, bench profiles, component settings, accounts/JWT, debug control |
| Execution API | `CDPT.Execution.Api` → `output/backend/ExecutionApi` | .NET 8 (ASP.NET Core) | `http://127.0.0.1:5215` | Operator sessions, profiles/catalog, run orchestration, DUT lookup, SignalR streaming |
| Runner Host (net8) | `CDPT.Runner.Host` → `output/backend/Runner/net8/CDPT.Runner.Host.exe` | .NET 8 | none (stdio JSON lines) | Loads and runs OpenTAP plans as a child process |
| Runner Host (net48) | `CDPT.Runner.Host.Net48` → `output/backend/Runner/net48/CDPT.Runner.Host.Net48.exe` | .NET Framework 4.8 | none (stdio JSON lines) | Same engine/protocol for net48-only test libraries |
| NuGet packages | `CDPT.DutContext.Contracts`, `CDPT.DutContext.Sdk` → `output/nuget` | netstandard/net8/net48-compatible | — | Versioned read-only DUT context contract and SDK for TestStep authors |
| Frontend server (optional proxy) | `CDPT.Frontend` → `output/frontend` | Node | `http://127.0.0.1:5173` | Static SPA plus `/execution-api` and `/authoring-api` reverse proxy |

`Runner` code is shared: the net48 executable is produced from the same sources/protocol, compiled for .NET Framework 4.8.

## 2. Repository and output layout

Scripts derive the repository root from their own location. Build outputs and runtime state live under `<repo>/output/`; OpenTAP is an external installation.

| Location | Contents |
|---|---|
| `<repo>/` | This repository: `CDPT.Backend`, `CDPT.Frontend`, `docs`, `script`, `README.md`, `README_CN.md`, `LICENSE`, `LICENSES`, `THIRD_PARTY_NOTICES.md` |
| `<TAP_PATH>/` | The external OpenTAP installation, supplied by `TAP_PATH` or `-TapPath`. Contains `OpenTap.dll`, `Tapplans/`, `Settings/`, `Packages/CDPT`, `Dependencies` |
| `<repo>/output/backend/` | Built APIs and runners (replaced on build) |
| `<repo>/output/frontend/` | Built SPA plus `server/cdptServer.mjs` |
| `<repo>/output/nuget/` | Built NuGet packages (`CDPT.DutContext.Contracts.<ver>.nupkg`, `CDPT.DutContext.Sdk.<ver>.nupkg`) |
| `<repo>/output/runtime/` | Local runtime state: `appsettings.Local.json`, `data/users.bin`, `artifacts/`, `testlogs/`, `logs/{authoring,execution,runner}/`, `pids/` |

`<repo>` is the checkout folder itself, so its name is not fixed. Scripts locate it from their own path and accept explicit path parameters. `output/` is repository-local and ignored by Git; `TAP_PATH` identifies OpenTAP separately. Nothing under `output/runtime` should be committed or packaged.

## 3. Prerequisites

| Requirement | Notes |
|---|---|
| Windows + PowerShell | Build and run scripts are PowerShell; `run.ps1` starts `/health` verification |
| .NET 8 SDK (build) / ASP.NET Core 8 Runtime (run) | Also needed for `dotnet` launching the APIs and net8 runner |
| .NET Framework 4.8 | Only required to run the net48 runner and net48 test libraries |
| Node.js and npm | Build frontend; `run.ps1` needs `node` to serve the SPA |
| OpenTAP installation | A valid `TAP_PATH` containing `OpenTap.dll`; `run.ps1` refuses to start otherwise |
| OpenTAP Editor (optional) | Authoring works through the API/Runner; no local editor executable is started |

## 4. Build and run

### 4.1 Build — `script/build.ps1`

| Parameter | Default | Meaning |
|---|---|---|
| `-Target` | `all` | `all`, `backend`, `frontend` |
| `-Configuration` | `Release` | Backend build configuration (`Release`/`Debug`) |
| `-Mode` | `multi` | Frontend capability mode baked at build time: `multi`, `production`, `development` |
| `-TapPath` | `$env:TAP_PATH` | OpenTAP install; backend build copies `OpenTap.dll`/`OpenTap.Package.dll` from it |
| `-BackendOutputDirectory` | `<repo>\output\backend` | Staging destination |
| `-FrontendOutputDirectory` | `<repo>\output\frontend` | Staging destination |
| `-NuGetDirectory` | `<repo>\output\nuget` | SDK package output |
| `-ExecutionApiBaseUrl`, `-AuthoringApiBaseUrl` | empty | Optional absolute frontend API base URLs (otherwise same-origin proxy paths) |
| `-NoInstall` | off | Skip frontend `npm install` |

Typical commands (from `<repo>`; set `TAP_PATH` for your machine):

```powershell
# The script and its child builds inherit TAP_PATH. Replace the example with the local installation.
$env:TAP_PATH = '<OpenTAP install directory>'
powershell -File script\build.ps1 -Target all -Mode multi
powershell -File script\build.ps1 -Target backend -Configuration Release
powershell -File script\build.ps1 -Target frontend -Mode production
```

A backend build: restores/builds the solution into `output/backend/{ExecutionApi,AuthoringApi,Runner/net8,Runner/net48}`; packs and copies `CDPT.DutContext.Contracts.dll` and `CDPT.DutContext.Sdk.dll` beside both runners; copies `OpenTap.dll`, `OpenTap.Package.dll` into both runner folders; copies the net8 `nlog.config` to net48; rewrites NLog `logDir` in staged configs to `<repo>/output/runtime/logs/{authoring,execution,runner}`; then replaces `output/backend`. Version comes from `CDPT.Backend/Directory.Build.props` (`0.0.1-alpha.1`).

### 4.2 Run — `script/run.ps1`

| Parameter | Default | Meaning |
|---|---|---|
| `-Mode` | `multi` | `multi` = Execution + Authoring + frontend; `production` = Execution + frontend (no Authoring API); `development` = Authoring + frontend (no Execution API) |
| `-TapPath` | `$env:TAP_PATH` (required to start) | OpenTAP installation passed as `TAP_PATH`; startup fails when it is absent |
| `-BackendDirectory` | `<repo>\output\backend` | Built backend; exported as `CDPT_PATH` |
| `-FrontendDirectory` | `<repo>\output\frontend` | Built SPA |
| `-ExecutionPort` | `5215` | Bound to `127.0.0.1` |
| `-AuthoringPort` | `5225` | Bound to `127.0.0.1` |
| `-FrontendPort` | `5173` | Bound to `127.0.0.1` |
| `-Stop` | — | Stops only PIDs recorded under `output/runtime/pids` |

Behaviour:

1. Verifies `ExecutionApi/CDPT.Execution.Api.dll`, `AuthoringApi/CDPT.Authoring.Api.dll`, `frontend/index.html`, `frontend/server/cdptServer.mjs`, and presence of `dotnet`, `node`, `TAP_PATH/OpenTap.dll`.
2. Stops previously recorded PIDs for `frontend`, `execution`, `authoring` (it does not kill unrelated port owners).
3. Calls `Initialize-CdptRuntime` and `Set-CdptRuntimeEnvironment` (see §5).
4. Starts `dotnet CDPT.Execution.Api.dll` and/or `dotnet CDPT.Authoring.Api.dll` and `node server\cdptServer.mjs` as hidden processes; stdout/stderr go to `output/runtime/logs/{name}-process.log` and `.err`.
5. Polls `/health` up to 80 × 0.5 s per started service and prints the URLs; failure prints `CDPT startup timed out: <url>` and points to runtime logs.

Build the frontend with a `-Mode` compatible with what you run (the SPA bakes `VITE_APP_MODE` at build time). Changing runtime `-Mode` alone does not change which UI modes are exposed.

## 5. Runtime configuration bridge (`output/runtime/appsettings.Local.json`)

`Initialize-CdptRuntime` creates `<repo>/output/runtime/` and, on first run only, generates `appsettings.Local.json` with a fresh 48-byte random Base64 `Auth.JwtKey`, `Auth.DatabasePath = <runtime>/data/users.bin`, `Auth.TokenHours = 8`, `Runner.ArtifactsDirectory = <runtime>/artifacts`, `Runner.TestLogDirectory = <runtime>/testlogs`, `OpenTapPaths.TapPath = <TapPath>`, `OpenTapPaths.CdptPath = <BackendDirectory>`. Paths in the generated file are resolved for the current machine from the selected startup options. The key must be at least 32 characters; startup fails otherwise. If `data/users.bin` is missing, the launcher initializes the account database.

`run.ps1` does not load the JSON into the APIs as a file. It reads it and **bridges values as process environment variables** inherited by both APIs and their runner child processes (ASP.NET Core configuration uses `__` as the section separator and environment variables override `appsettings*.json`):

| Environment variable | Source / set by `run.ps1` | Effect |
|---|---|---|
| `TAP_PATH` | `-TapPath` | OpenTAP install used by `%TAP_PATH%` expansion, SDK/plugin paths |
| `CDPT_PATH` | `-BackendDirectory` | Root for runner executables and default artifacts/test logs when not overridden |
| `Auth__JwtKey` | `Auth.JwtKey` (Local JSON) | HS256 signing key shared by both APIs; never stored in source/compiled output |
| `Auth__DatabasePath` | `Auth.DatabasePath` literal moved under runtime | SQLite accounts file for both APIs |
| `Auth__TokenHours` | `Auth.TokenHours` | Access-token lifetime |
| `Runner__ArtifactsDirectory` | `Runner.ArtifactsDirectory` | Overrides Execution API `Runner:ArtifactsDirectory` |
| `Runner__TestLogDirectory` | `Runner.TestLogDirectory` | Overrides Execution API `Runner:TestLogDirectory` |
| `Kestrel__Endpoints__Http__Url`, `ASPNETCORE_URLS` | `-ExecutionPort`; Authoring port for the Authoring process | Overrides `Kestrel:Endpoints:Http:Url` |
| `Execution__AccessMode` | `Auth.AccessMode` if present in Local JSON, else `RemoteAuthenticated` | Overrides `Execution:AccessMode` |
| `CDPT_EXECUTION_API`, `CDPT_AUTHORING_API` | `-ExecutionPort` / `-AuthoringPort` | Used by `cdptServer.mjs` proxy targets |
| `CDPT_FRONTEND_HOST`, `CDPT_FRONTEND_PORT` | `127.0.0.1`, `-FrontendPort` | Built SPA server listener |

`appsettings.Local.json` is not an ASP.NET configuration file name loaded automatically; only the variables above are bridged. To change runtime ports, JWT key, DB path, artifacts or test-log roots permanently, edit `output/runtime/appsettings.Local.json` and restart with `run.ps1` (ports can also be passed as parameters). For the generated file below, `.NET` would normally also read `Runner` and `OpenTapPaths` if the runner runs with this file as `appsettings.json`; here they take effect through the environment variables listed above and the Runner's own staged `appsettings.json`. The placeholders show structure only: the generated file contains resolved paths, while `%TAP_PATH%` and `%CDPT_PATH%` may be used in manually maintained settings to reference the active directories.

```json
{
  "Auth": { "JwtKey": "<48 random bytes, Base64>", "DatabasePath": "<repo>\\output\\runtime\\data\\users.bin", "TokenHours": 8 },
  "Runner": { "ArtifactsDirectory": "<repo>\\output\\runtime\\artifacts", "TestLogDirectory": "<repo>\\output\\runtime\\testlogs" },
  "OpenTapPaths": { "TapPath": "<OpenTAP directory>", "CdptPath": "<repo>\\output\\backend" }
}
```

An optional `"AccessMode"` under `"Auth"` in this file selects `Execution:AccessMode` when starting via `run.ps1`.

## 6. Configuration reference (all source `appsettings*.json`)

ASP.NET Core precedence: `appsettings.json` → `appsettings.{Environment}.json` → environment variables → command line. The Runner reads its own staged `appsettings.json` from its executable folder. Keys marked *(code)* are read by options classes but not present in the shipped file; keys marked *(env)* are supplied only via environment/runtime config. `%VAR%` values are environment-expanded; empty/omitted paths resolve relative to the application base directory (or the documented literal default).

### 6.1 Authoring API — `CDPT.Authoring.Api/appsettings.json`

| Key | Type / default | Meaning | Example |
|---|---|---|---|
| `OpenTapPaths:TapPath` | string, `%TAP_PATH%` | OpenTAP install for plugin scanning and resource settings | `%TAP_PATH%` |
| `OpenTapPaths:CdptPath` | string, `%CDPT_PATH%` | CDPT runtime root for `%CDPT_PATH%` expansion | `%CDPT_PATH%` |
| `Kestrel:Endpoints:Http:Url` | string, `http://127.0.0.1:5225` | Listen URL (overridden by `run.ps1`) | `http://0.0.0.0:5225` |
| `AuthoringPaths:TapplanDirectory` | string, `%TAP_PATH%\\Tapplans` | TapPlan folder browsed/opened/saved | `%TAP_PATH%\\Tapplans` |
| `AuthoringPaths:ProfileDirectory` | string, `%TAP_PATH%\\Settings\\Bench` | Bench profile metadata folder | `%TAP_PATH%\\Settings\\Bench` |
| `AuthoringPaths:PackageDirectory` | string, `%TAP_PATH%\\Packages\\CDPT` | CDPT package folder searched for test-step/resource plugins | `%TAP_PATH%\\Packages\\CDPT` |
| `AuthoringPaths:PluginDirectories` | string[], `["%TAP_PATH%\\Dependencies"]` | Additional plugin directories | `["%TAP_PATH%\\Dependencies"]` |
| `AuthoringPaths:SettingsDirectory` | string, `%TAP_PATH%\\Settings` | OpenTAP ComponentSettings XML root | `%TAP_PATH%\\Settings` |
| `AuthoringPaths:FilePathRoots` *(code)* | string[], `["%TAP_PATH%"]` | Roots the file browser may list; non-existing roots ignored, falls back to TapplanDirectory | `["%TAP_PATH%"]` |
| `AuthoringRunner:Runtime` | string, `net8` | Runner runtime key to use | `net48` |
| `AuthoringRunner:Runtimes:net8` | string, `%CDPT_PATH%\\Runner\\net8\\CDPT.Runner.Host.exe` | net8 runner executable | same |
| `AuthoringRunner:Runtimes:net48` | string, `%CDPT_PATH%\\Runner\\net48\\CDPT.Runner.Host.Net48.exe` | net48 runner executable | same |
| `AuthoringRunner:Engine` | string, `opentap` | Only `opentap` is implemented | `opentap` |
| `AuthoringRunner:OpenTapInstallDirectory` | string, `%TAP_PATH%` | OpenTAP passed to runner as `--opentap-dir` | `%TAP_PATH%` |
| `AuthoringRunner:ProcessStartTimeoutSeconds` | int, `60` | Wait for runner `runnerReady` | `90` |
| `AuthoringRunner:CommandTimeoutSeconds` | int, `60` | Timeout for runner commands | `120` |
| `Auth:DatabasePath` | string, `users.bin` (relative to API dir) | SQLite accounts DB; overridden by runtime `Auth__DatabasePath` | `..\\data\\users.bin` |
| `Auth:TokenHours` | int, `8` | Issued JWT lifetime in hours | `12` |
| `Auth:Issuer` | string, `CDPT` | JWT `iss` and validation issuer | `CDPT` |
| `Auth:JwtKey` *(env; code default `""`)* | string, **required ≥32 bytes** | HS256 signing key; not shipped in source appsettings | set via `Auth__JwtKey` |
| `Cors:AllowedOrigins` | string[], `[]` | Allowed browser origins for cross-origin API access; empty = no CORS headers | `["https://cdpt.example"]` |
| `Logging:LogLevel:Default` | string, `Information` | .NET logging filter default | `Warning` |
| `Logging:LogLevel:Microsoft.AspNetCore` | string, `Warning` | ASP.NET Core category filter | `Warning` |
| `AllowedHosts` | string, `*` | ASP.NET Core host filtering | `localhost;cdpt.example` |

`CDPT.Authoring.Api/appsettings.Development.json` (loaded when `ASPNETCORE_ENVIRONMENT=Development`, which `run.ps1` does not set):

| Key | Type / default | Meaning |
|---|---|---|
| `Logging:LogLevel:Default` | string, `Information` | Development override |
| `Logging:LogLevel:Microsoft.AspNetCore` | string, `Warning` | Development override |

### 6.2 Execution API — `CDPT.Execution.Api/appsettings.json`

| Key | Type / default | Meaning | Example |
|---|---|---|---|
| `OpenTapPaths:TapPath`, `OpenTapPaths:CdptPath` | string, `%TAP_PATH%`, `%CDPT_PATH%` | As for Authoring | — |
| `Execution:AccessMode` | string, `RemoteAuthenticated` | `RemoteAuthenticated` (CDPT account login) or `LocalTrusted` (loopback-only, session owner token). `run.ps1` may override from Local JSON | `LocalTrusted` |
| `Execution:DutInfo:Provider` | string, `OperatorInput` | DUT lookup provider name; built-in `OperatorInput` echoes SN/ProductCode, `Http` posts the query to a configured MES/WebAPI | `Http` |
| `Execution:DutInfo:LookupTtlSeconds` | int, `300` | Validity of a lookup ticket (clamped 1–86400); single-use | `600` |
| `Execution:DutInfo:Http:BaseUrl` | string, empty | Required when Provider=`Http`: absolute http/https upstream base URL; deployment path prefix allowed; no credentials/query/fragment | `http://mes-middleware:8080` |
| `Execution:DutInfo:Http:LookupPath` | string, `/api/v1/dut-info/lookups` | Upstream query path; must start `/`, no query/fragment/backslash | `/api/v1/dut-info/lookups` |
| `Execution:DutInfo:Http:TimeoutSeconds` | int, `5` | One upstream HTTP attempt timeout, integers1–120; independent of ticket TTL | `5` |
| `Auth:DatabasePath` | string, `..\\AuthoringApi\\users.bin` | Shared accounts DB, relative to Execution API base dir unless rooted; overridden by runtime bridge | `<repo>\\output\\runtime\\data\\users.bin` |
| `Auth:TokenHours` | int, `8` | JWT lifetime | `8` |
| `Auth:Issuer` | string, `CDPT` | JWT issuer | `CDPT` |
| `Auth:JwtKey` *(env; default `""`)* | string, **required ≥32 bytes** | Shared HS256 secret (must equal Authoring's) | via `Auth__JwtKey` |
| `Kestrel:Endpoints:Http:Url` | string, `http://127.0.0.1:5215` | Listen URL | `http://127.0.0.1:5215` |
| `Runner:Runtime` | string, `net8` | Runner runtime key for execution | `net48` |
| `Runner:Runtimes:net8`, `Runner:Runtimes:net48` | string, `%CDPT_PATH%\\Runner\\net8\\CDPT.Runner.Host.exe`, `%CDPT_PATH%\\Runner\\net48\\CDPT.Runner.Host.Net48.exe` | Runner executables; relative values are tried against API base dir and `runner/` | same |
| `Runner:Engine` | string, `opentap` | Only `opentap` implemented | `opentap` |
| `Runner:OpenTapInstallDirectory` | string, `%TAP_PATH%` | OpenTAP install passed to runner | `%TAP_PATH%` |
| `Runner:ArtifactsDirectory` | string, `%CDPT_PATH%\\Artifacts` | Root for per-run artifacts: `<root>/<sessionIdN>/<runIdN>`; overridden by `Runner__ArtifactsDirectory` | `%CDPT_PATH%\\Artifacts` |
| `Runner:ProcessStartTimeoutSeconds` | int, `30` | Runner startup (`runnerReady`) timeout | `30` |
| `Runner:AbortTimeoutSeconds` | int, `15` | Abort delivery timeout; on expiry process is killed (min 1) | `15` |
| `Runner:RunTimeoutSeconds` | int, `3600` | Inactivity watchdog (no runner activity for N s → Failed); `<=0` disables | `7200` |
| `Runner:TestLogDirectory` | string, `%CDPT_PATH%\\TestLogs` | Per-run test log files; overridden by `Runner__TestLogDirectory` | `%CDPT_PATH%\\TestLogs` |
| `Runner:TestLogFileNamePattern` | string, `{SN}_{Timestamp}.log` | Tokens `{SN}`, `{ProductCode}`, `{RunId}`, `{SessionId}`, `{Timestamp}`; `.log` appended if no extension | `{SN}_{ProductCode}_{RunId}.log` |
| `Runner:ArtifactsRetentionDays` | int, `30` | Delete top-level artifact dirs older than this; `<=0` disables. Service runs at API startup and every 6 h | `30` |
| `ExecutionPaths:TapplanDirectory` | string, `%TAP_PATH%\\Tapplans` | TapPlans searched for operator runs | `%TAP_PATH%\\Tapplans` |
| `ExecutionPaths:ProfileDirectory` | string, `%TAP_PATH%\\Settings\\Bench` | Bench profiles | `%TAP_PATH%\\Settings\\Bench` |
| `ExecutionPaths:PackageDirectory` | string, `%TAP_PATH%\\Packages\\CDPT` | CDPT plugin folder passed to runner | `%TAP_PATH%\\Packages\\CDPT` |
| `ExecutionPaths:PluginDirectories` | string[], `["%TAP_PATH%\\Dependencies"]` | Extra runner plugin dirs | `["%TAP_PATH%\\Dependencies"]` |
| `ExecutionPaths:SettingsDirectory` | string, `%TAP_PATH%\\Settings` | OpenTAP ComponentSettings | `%TAP_PATH%\\Settings` |
| `ExecutionPaths:RequireProductCodeInFileName` | bool, `true` | Require product code token in TapPlan file names for catalog matching | `true` |
| `ExecutionPaths:ProductCodePattern` | string, `[A-Za-z0-9]+-[A-Za-z0-9]+` | Regex for product codes in file names | `[A-Z0-9]+-[A-Z0-9]+` |
| `Cors:AllowedOrigins` | string[], `[]` | Cross-origin browser origins | `[]` |
| `ExecutionLease:GracePeriodSeconds` | double, `8` | Grace before an owner's disconnect aborts the active run | `10` |
| `Logging:LogLevel:Default` | string, `Information` | .NET logging filter | `Information` |
| `Logging:LogLevel:Microsoft.AspNetCore` | string, `Warning` | ASP.NET filter | `Warning` |
| `AllowedHosts` | string, `*` | Host filtering | `*` |

`CDPT.Execution.Api/appsettings.Development.json`: `Logging:LogLevel:Default = Information`, `Logging:LogLevel:Microsoft.AspNetCore = Warning` (same meaning as above).

### 6.3 Runner Host — `CDPT.Runner.Host/appsettings.json` (staged to both runner folders)

| Key | Type / default | Meaning | Example |
|---|---|---|---|
| `Runner:ResultDisplay:Default` | string, `standard-measurement` | Default display mode: `standard-measurement` (standard columns only) or `all` (every source column). Invalid values fail runner config load | `all` |
| `Runner:ResultDisplay:Tables` | object map, default one rule `StandardMeasurement` | Per-table rules keyed by native OpenTAP result-table name; `StandardMeasurement` is the fallback rule for standard measurement tables. Names are case-insensitive; duplicates invalid | `"StandardMeasurement": {...}` |
| `Runner:ResultDisplay:Tables:<name>:Columns` | array, required ≥1 | Ordered visible columns; each entry `{ "Source": "<native column name>", "Title": "<header>" }`. `Source` required/non-empty/unique per rule; `Title` optional/non-empty (defaults to native name). Comment role is available via `Source: "Result comment"` | `{ "Source": "Result comment", "Title": "Comment" }` |
| `Runner:ResultDisplay:Tables:<name>:Columns[].Source` | string, required | Native source-column name: `Result name`, `Result value`, `Lower limit`, `Higher limit`, `Result unit`, `Result verdict`, `Result comment`, or any raw table column | `Result value` |
| `Runner:ResultDisplay:Tables:<name>:Columns[].Title` | string, optional | Display header; `Result comment` maps to role Comment and is hidden from the default six | `Comment` |
| `Runner:RunContext:AuthoringDebug:UseConfiguredContext` | bool, `false` | When `true`, Authoring debug runs parse and use `Context` as the DUT snapshot; when `false`, debug runs carry no DUT context (`null`) and `Context` stays inert | `true` |
| `Runner:RunContext:AuthoringDebug:Context:schemaVersion` | string, `"1.0"` | DUT context schema version; must equal `DutContextContract.SchemaVersion` (`1.0`) | `1.0` |
| `Runner:RunContext:AuthoringDebug:Context:snapshotId` | string, `"authoring-debug-default"` | Snapshot identity | `debug-1` |
| `Runner:RunContext:AuthoringDebug:Context:serialNumber` | string, `"DEBUG-SN"` | Debug serial number | `DEBUG-001` |
| `Runner:RunContext:AuthoringDebug:Context:productCode` | string, `"DEBUG"` | Debug product code | `DEMO-1000` |
| `Runner:RunContext:AuthoringDebug:Context:source` | string, `"AuthoringDebugConfig"` | Provenance label | `AuthoringDebugConfig` |
| `Runner:RunContext:AuthoringDebug:Context:upstreamRevision` | string or null, `null` | Optional upstream revision | `rev-42` |
| `Runner:RunContext:AuthoringDebug:Context:retrievedAt` | ISO-8601 UTC string, `2026-12-30T00:00:00Z` | Retrieval timestamp | `2026-12-31T08:00:00Z` |
| `Runner:RunContext:AuthoringDebug:Context:attributes` | object, 8 sample keys | Arbitrary string/null/number/bool/object values read by steps through the SDK | `{ "LotNo": "N/A" }` |
| `Runner:RunContext:AuthoringDebug:Context:attributes:LotNo`, `:StationType`, `:TesterId`, `:ProductRevision`, `:WorkOrderNo`, `:SwVersion`, `:SlotId`, `:Comment` | string samples: `N/A`, `Debug`, `DEBUG`, `N/A`, `N/A`, `N/A`, `N/A`, `Authoring debug` | Sample debug attributes only; not interpreted by the runner or written anywhere | `"LotNo": "LOT-7"` |
| `Logging:LogLevel:Default` | string, `Information` | Runner .NET logging filter | `Warning` |
| `Logging:LogLevel:Microsoft.Hosting.Lifetime` | string, `Information` | Lifetime category filter | `Warning` |

`CDPT.Runner.Host/appsettings.Development.json`: `Logging:LogLevel:Default = Information`, `Logging:LogLevel:Microsoft.Hosting.Lifetime = Information`.

The Runner uses the current run-context options only: each Execution run receives its immutable DUT snapshot in the run command, while Authoring Debug is configured under `RunContext:AuthoringDebug`. Context data is carried as documented run parameters and result metadata.

### 6.4 Complete example JSON

`CDPT.Authoring.Api/appsettings.json` (merged; runtime overrides supplied by env):

```json
{
  "OpenTapPaths": { "TapPath": "%TAP_PATH%", "CdptPath": "%CDPT_PATH%" },
  "Kestrel": { "Endpoints": { "Http": { "Url": "http://127.0.0.1:5225" } } },
  "AuthoringPaths": { "TapplanDirectory": "%TAP_PATH%\\Tapplans", "ProfileDirectory": "%TAP_PATH%\\Settings\\Bench", "PackageDirectory": "%TAP_PATH%\\Packages\\CDPT", "PluginDirectories": [ "%TAP_PATH%\\Dependencies" ], "SettingsDirectory": "%TAP_PATH%\\Settings", "FilePathRoots": [ "%TAP_PATH%" ] },
  "AuthoringRunner": { "Runtime": "net8", "Engine": "opentap", "OpenTapInstallDirectory": "%TAP_PATH%", "ProcessStartTimeoutSeconds": 60, "CommandTimeoutSeconds": 60, "Runtimes": { "net8": "%CDPT_PATH%\\Runner\\net8\\CDPT.Runner.Host.exe", "net48": "%CDPT_PATH%\\Runner\\net48\\CDPT.Runner.Host.Net48.exe" } },
  "Auth": { "DatabasePath": "users.bin", "TokenHours": 8, "Issuer": "CDPT" },
  "Cors": { "AllowedOrigins": [] },
  "Logging": { "LogLevel": { "Default": "Information", "Microsoft.AspNetCore": "Warning" } },
  "AllowedHosts": "*"
}
```

`CDPT.Execution.Api/appsettings.json` (merged):

```json
{
  "OpenTapPaths": { "TapPath": "%TAP_PATH%", "CdptPath": "%CDPT_PATH%" },
  "Execution": { "AccessMode": "RemoteAuthenticated", "DutInfo": { "Provider": "OperatorInput", "LookupTtlSeconds": 300 } },
  "Auth": { "DatabasePath": "..\\AuthoringApi\\users.bin", "TokenHours": 8, "Issuer": "CDPT" },
  "Kestrel": { "Endpoints": { "Http": { "Url": "http://127.0.0.1:5215" } } },
  "Runner": { "Runtime": "net8", "Engine": "opentap", "OpenTapInstallDirectory": "%TAP_PATH%", "Runtimes": { "net8": "%CDPT_PATH%\\Runner\\net8\\CDPT.Runner.Host.exe", "net48": "%CDPT_PATH%\\Runner\\net48\\CDPT.Runner.Host.Net48.exe" }, "ArtifactsDirectory": "%CDPT_PATH%\\Artifacts", "ProcessStartTimeoutSeconds": 30, "AbortTimeoutSeconds": 15, "RunTimeoutSeconds": 3600, "ArtifactsRetentionDays": 30, "TestLogDirectory": "%CDPT_PATH%\\TestLogs", "TestLogFileNamePattern": "{SN}_{Timestamp}.log" },
  "ExecutionPaths": { "TapplanDirectory": "%TAP_PATH%\\Tapplans", "ProfileDirectory": "%TAP_PATH%\\Settings\\Bench", "PackageDirectory": "%TAP_PATH%\\Packages\\CDPT", "PluginDirectories": [ "%TAP_PATH%\\Dependencies" ], "SettingsDirectory": "%TAP_PATH%\\Settings", "RequireProductCodeInFileName": true, "ProductCodePattern": "[A-Za-z0-9]+-[A-Za-z0-9]+" },
  "Cors": { "AllowedOrigins": [] },
  "ExecutionLease": { "GracePeriodSeconds": 8 },
  "Logging": { "LogLevel": { "Default": "Information", "Microsoft.AspNetCore": "Warning" } },
  "AllowedHosts": "*"
}
```

`CDPT.Runner.Host/appsettings.json` (merged, shortened by `...` only for the six extra sample attributes):

```json
{
  "Runner": {
    "ResultDisplay": {
      "Default": "standard-measurement",
      "Tables": { "StandardMeasurement": { "Columns": [
        { "Source": "Result name", "Title": "Result Name" }, { "Source": "Result value", "Title": "Result" },
        { "Source": "Lower limit", "Title": "Low" }, { "Source": "Higher limit", "Title": "High" },
        { "Source": "Result unit", "Title": "Unit" }, { "Source": "Result verdict", "Title": "Verdict" }
      ] } }
    },
    "RunContext": { "AuthoringDebug": {
      "UseConfiguredContext": false,
      "Context": {
        "schemaVersion": "1.0", "snapshotId": "authoring-debug-default", "serialNumber": "DEBUG-SN",
        "productCode": "DEBUG", "source": "AuthoringDebugConfig", "upstreamRevision": null,
        "retrievedAt": "2026-12-30T00:00:00Z",
        "attributes": { "LotNo": "N/A", "StationType": "Debug", "TesterId": "DEBUG", "ProductRevision": "N/A",
          "WorkOrderNo": "N/A", "SwVersion": "N/A", "SlotId": "N/A", "Comment": "Authoring debug" }
      }
    } }
  },
  "Logging": { "LogLevel": { "Default": "Information", "Microsoft.Hosting.Lifetime": "Information" } }
}
```

## 7. Runner runtimes (net8 / net48) and run parameters

- `Runner:Runtime` / `AuthoringRunner:Runtime` select the key from the matching `Runtimes` map. The API always stays on .NET 8; only the child Runner executable changes. Both runners speak the same line-delimited JSON protocol on stdin/stdout and load OpenTAP plugins; choose the runtime whose TFM matches the test library that hosts the plan's steps (legacy net48 libraries need `net48`). A mismatched library is not loaded and the plan fails to resolve its steps.
- Each Execution run starts a **fresh Runner process** (`--session`, `--engine`, `--opentap-dir`, `--test-log-dir`, `--test-log-pattern`, `--tapplan-dir`, `--plugin-dir` for the package directory and every configured plugin directory) and destroys it after the terminal state. The Runner resolves the executable from `Runtimes:<Runtime>` (absolute, or API base dir / `runner/` relative, with `%VAR%` expansion) and reports `CDPT.Runner.Host was not found...` with tried paths when missing.
- The `run` command JSON carries `runId`, `planPath`, `profileName`, `dutContext` (immutable snapshot: `schemaVersion`, `snapshotId`, `serialNumber`, `productCode`, `source`, `upstreamRevision`, `retrievedAt`, `attributes`), `showLogs`, `minimumLogLevel`, `artifactsDirectory` (`<root>/<sessionIdN>/<runIdN>`) and optional `selectedSteps`. The Runner validates schema `1.0`, SN/ProductCode presence and path scope before loading the plan.
- The engine activates the Bench profile, loads the TapPlan, applies step selection, attaches listeners, executes `plan.ExecuteAsync(listeners, metadata, null, cancellationToken)` and maps OpenTAP verdicts: Pass→Completed/Pass, Fail→Failed/Fail, Aborted→Terminated/Abort, Error→Terminated/Abort, Inconclusive/other→Completed/Inconclusive. Cancellation yields Terminated/Abort.
- DUT context reaches steps as in-memory run data: `RunContextApplier` sets TestPlanRun parameters `CDPT.DutContext` (JSON snapshot), `CDPT.SerialNumber`, `CDPT.ProductCode`, and adds result metadata `SerialNumber`/`ProductCode` under group `CDPT`. Steps read them through `RunDutContext.For(PlanRun)` from the SDK. These run parameters and result metadata are the only persistence for the snapshot.

## 8. Authentication, JWT and access control

| Aspect | Current behaviour |
|---|---|
| Accounts | Shared SQLite `users.bin`: `users(username TEXT PRIMARY KEY COLLATE NOCASE, password_hash, salt, role, created_at)`. PBKDF2-SHA256, 120 000 iterations, 32-byte hash, 16-byte random salt, Base64, fixed-time compare |
| Provisioning | No user CRUD API and no default credentials in code. Create users offline in the DB (e.g. SQLite tool + PBKDF2 helper per the schema) or seed via an existing DB; replacement of the DB file replaces the accounts |
| Login | `POST /api/v1/auth/login` on Authoring API (`api/v1/auth`, also `api/v1/execution/access/login` on Execution API) with `{username,password}`; Invalid → `401 {"error":"Invalid username or password."}` |
| Token | HS256 JWT via `CdptTokens.Issue(username, role, key, issuer, audience, hours, out expires)`; claims: subject/name (`Username`), role, audience `cdpt-authoring` or `cdpt-execution`, issuer `CDPT`, expiry `TokenHours` (default 8); `MapInboundClaims=false`, clock skew 1 min. Key = `Auth:JwtKey` (≥32 bytes). Both APIs share key, issuer and account DB, but each validates only its own audience, so a Development sign-in token is not accepted by Execution and vice versa; sign in once per surface |
| Transport | `Authorization: Bearer <token>` for HTTP; `access_token` query string accepted by SignalR only for `/hubs*` paths. Browser stores token in `sessionStorage` per tab |
| Authoring API authorization | Controllers use `[Authorize]` plus `[AllowAnonymous]` on login. Although role policies exist, Authoring endpoints do not enforce a specific role — any valid account can author/debug |
| Execution API authorization | Sessions and DUT/settings endpoints use `[Authorize(Policy = "ExecutionOperator")]`; the authenticated principal name must own the session (owner subject recorded on session creation) or the call is forbidden. Run/session mutations require the operator role |
| Access modes | `RemoteAuthenticated`: requires account sign-in. `LocalTrusted`: API only accepts loopback requests and issues a per-session owner capability (`OwnerToken`, returned once to the creating page, stored server-side only as a hash); no login UI. `run.ps1` defaults to `RemoteAuthenticated` |
| Hub access | SignalR hubs require authentication in Remote mode; Local mode claims `ClaimLease` using the hashed owner token bound to connection + generation; the frontend also sends `X-CDPT-Local-Request: 1` |
| Signing-key rotation | Stop APIs, replace `Auth.JwtKey` in `output/runtime/appsettings.Local.json` (≥32 chars), restart; all existing tokens become invalid and users sign in again |
| Size limits | `[RequestSizeLimit(10MB)]` on plan XML/create endpoints; JWT key validated at startup |

## 9. Ports, URLs and deployment topology

| Surface | Path |
|---|---|
| Execution API local | `http://127.0.0.1:5215` — `/health`, `/api/v1/execution/access`, `/api/v1/catalog/{profiles,plans}`, `/api/v1/settings*`, `/api/v1/dut-info/lookups`, `/api/v1/sessions*`, `/hubs/execution`, `/hubs/execution/events`, `/hubs/execution/results`, `/hubs/execution/logs` |
| Authoring API local | `http://127.0.0.1:5225` — `/health`, `/api/v1/auth/login`, `/api/v1/authoring/*` (sessions, settings, bench profiles, components, files, plans, steps, parameters, input-output, annotations, profiles, debug, events) |
| Frontend server | `http://127.0.0.1:5173` — static SPA; proxies `/execution-api/*` → `CDPT_EXECUTION_API` (default `http://127.0.0.1:5215`) and `/authoring-api/*` → `CDPT_AUTHORING_API` (default `http://127.0.0.1:5225`), incl. WebSocket upgrades; `/health` on the SPA server |

Production topology: browser → HTTPS reverse proxy / `cdptServer.mjs` → static SPA + proxied API paths. The APIs bind to loopback by default; publish them only behind the reverse proxy (TLS termination, authentication policy, request-size limits). If the SPA is served from a different origin than the APIs, set `Cors:AllowedOrigins` on the APIs and build the frontend with absolute `VITE_EXECUTION_API_BASE_URL` / `VITE_AUTHORING_API_BASE_URL` (or `build.ps1 -ExecutionApiBaseUrl/-AuthoringApiBaseUrl`). In that case the built SPA must itself tolerate cross-origin SignalR (CORS with credentials and WebSockets). API endpoints are baked into the SPA; there is no in-UI endpoint editor. The `/hubs` paths must be reachable through the proxy with WebSocket support (fallback is polling snapshot/status/results/logs).

## 10. Execution data, artifacts and retention

| Data | Owner / location | Behaviour |
|---|---|---|
| Accounts | `output/runtime/data/users.bin` | SQLite, shared by both APIs, not in repo |
| DUT lookup tickets | Execution API memory | Single-use, expiring (`LookupTtlSeconds`); consumed by run start; after binding only identity is kept and the full snapshot lives only in the active run |
| Sessions / runs / events / logs | Execution API memory | Lost on API restart; sessions removed on explicit delete; run history not persisted |
| Run artifacts | `<Runner:ArtifactsDirectory>/<sessionIdN>/<runIdN>` | Created per run; top-level dirs older than `ArtifactsRetentionDays` removed at startup and every 6 h (by last write time); `<=0` disables |
| Test logs | `<Runner:TestLogDirectory>/<pattern>` | One detailed OpenTAP test log per run; name tokens expanded; `.log` appended if absent |
| Application logs | `output/runtime/logs/*` | NLog files + per-process stdout/stderr logs |
| TapPlans / Settings / Bench profiles / packages | `TAP_PATH` (`Tapplans`, `Settings`, `Packages/CDPT`, `Dependencies`) | Native OpenTAP files; shared between authoring and execution |
| NuGet packages | `output/nuget` | Built per version; restore as a local feed for test libraries |

## 11. Result display configuration

The Runner controls how Execution and Authoring measure result tables are displayed; the display never changes source measurements or verdicts.

- **Default mode** (`Runner:ResultDisplay:Default`): `standard-measurement` shows only standard measurement columns for standard measurement tables; `all` shows every source column. Any other value is rejected at runner config load (`Runner:ResultDisplay configuration is invalid...`).
- **Rule selection** per published table: exact native table-name rule (case-insensitive) first; otherwise, if the table is a standard measurement table (has `Result name` + `Result value`), rule key `StandardMeasurement`; if a rule lists sources absent from the table, those columns are skipped with a warning; if a rule matches none of the table's columns the projector falls back to all source columns with a warning. Non-standard tables without a rule show all columns.
- **Standard source roles**: `Result name` (Name / title "Result Name"), `Result value` (Value / "Result"), `Lower limit` (LowerLimit / "Low"), `Higher limit` (UpperLimit / "High"), `Result unit` (Unit / "Unit"), `Result verdict` (Verdict / "Verdict"), `Result comment` (Comment / "Comment"). Built-in default (when no `StandardMeasurement` rule exists): Result Name, Result, Low, High, Unit, Verdict.
- **Renderer**: the result snapshot carries a renderer (`Measurement` for standard measurement tables, `Table` otherwise) plus `display` columns and rows. The SPA renders whatever columns/rows arrive (generic result table); it no longer hardcodes measurement table columns.
- **Initial headers**: before a run publishes results, the Execution page shows the runner-derived default columns exposed through `GET /api/v1/settings` (`resultDisplay`: default mode + default columns computed from the `StandardMeasurement` rule or built-in default; empty for `all`).
- **Example custom rule**:

```json
"Runner": {
  "ResultDisplay": {
    "Default": "standard-measurement",
    "Tables": {
      "MyFixtureTable": {
        "Columns": [
          { "Source": "Result name", "Title": "Measurement" },
          { "Source": "Result value", "Title": "Measured" },
          { "Source": "Result unit" },
          { "Source": "Result verdict", "Title": "Verdict" }
        ]
      }
    }
  }
}
```

- **Where to edit**: staged `output/backend/Runner/net8/appsettings.json` (and `net48` if used) for a local deployment, or the source file before `build.ps1`. Each run spawns a new Runner process, so staged edits take effect on the next run; Authoring debug runner processes are spawned per debug session. Invalid JSON/values make new runner processes fail with a configuration error (check `output/runtime/logs/runner`).
- **Repeat display preference**: “show last cycle only” is a browser-local preference of the SPA (not a backend key); backend result events always carry every cycle.

## 12. Logging (NLog and .NET)

Each component has its own `nlog.config` (Runner, Execution API, Authoring API siblings) sharing the schema: targets write `${var:logDir}/<name>-${shortdate}.log` plus archives in `${var:logDir}/archive/<name>-{#}.log`; `archiveAboveSize` 2,097,152 bytes; `archiveEvery="Day"`; `archiveNumbering="Sequence"`; `maxArchiveFiles=10`; `concurrentWrites=true`; `keepFileOpen=false`; UTF-8; layout `${longdate}|${level:uppercase=true}|${logger}|${message} ${exception:format=tostring}`; `autoReload=false` (restart to pick up edits). Rules write categories `CDPT.Business.*`→`business`, `CDPT.Request.*`→`request`, `CDPT.External.*`→`external`, `CDPT.Exception.*`→`exception` (Error+), `CDPT.Debug.*`→`debug` (Debug+), and `*` Error+→`exception`.

Staged log directories (rewritten by `build-backend.ps1`): Authoring API `output/runtime/logs/authoring`, Execution API `output/runtime/logs/execution`, both Runners `output/runtime/logs/runner`. Process-level stdout/stderr from `run.ps1`: `output/runtime/logs/{execution,authoring,frontend}-process.log` and `.err`. .NET `Logging:LogLevel` filters only the Microsoft logging pipeline; NLog file levels are controlled by the rules above. The SPA has no server log configuration; its run-log visibility/level is a browser preference that also becomes the run's `showLogs` / `minimumLogLevel`.

## 13. DUT context SDK and NuGet feed

- Build produces `CDPT.DutContext.Contracts.<version>.nupkg` and `CDPT.DutContext.Sdk.<version>.nupkg` in `output/nuget`; add that folder as a NuGet source (e.g. `dotnet nuget add source <repo>\output\nuget -n CDPT-local`) and reference `CDPT.DutContext.Sdk` version `0.0.1-alpha.1`. For a private feed, push both packages to your NuGet server instead.
- The SDK targets net8 and net48 test libraries, restores matching `CDPT.DutContext.Contracts` and OpenTAP build assets, and contains no `OpenTAP.dll` runtime copy. Both DLLs are also deployed beside each runner by the build script.
- API: `DutContextValueException`; `RunDutContext.For(TestPlanRun)` throws when no context/malformed JSON/unsupported schema; properties `SerialNumber`, `ProductCode`, `SnapshotId`, `SchemaVersion`, `Source`, `UpstreamRevision`, `RetrievedAt`, `Attributes`; `Required<T>(name)` / `RequiredString(name)` (missing → “Required DUT context property '…' is missing.”, null → “… is null.”, incompatible → “DUT context property '…' is not compatible with …”); `Optional<T>(name)`; `TryGet<T>(name, out T? value)` returning false for absent/blank values and throwing on type mismatch.

```csharp
var dut = RunDutContext.For(PlanRun);
var serial = dut.SerialNumber;
var lot = dut.Optional<string>("LotNo");
```

- The snapshot is immutable and read-only. It is never written back into DUT resources, ComponentSettings or the provider response. Schema compatibility is governed by `DutContextContract.SchemaVersion` (`1.0`), independent of the package version.

## 14. Optional Test Library plugin

The platform ships no test-step library of its own and starts without one. A Test Library is an optional OpenTAP plugin/package (e.g. your `CDPT.Test.*` assembly or an OpenTAP-installed package) that provides TestSteps for TapPlans. Deploy it where the Runner scans plugins: `Packages/CDPT` (`PackageDirectory`, recursively) and `Dependencies` (`PluginDirectories`) under `TAP_PATH`, or another configured `PluginDirectories` entry; install/verify it with OpenTAP tooling for the chosen runtime. The Runner adds the package directory and configured plugin directories (and their subdirectories) to the OpenTAP plugin search before loading plugins/steps. If the library is absent, the platform UI/APIs still start and plans using other steps still work; plans referencing steps/types from the missing library fail to load or resolve those steps (the UI surfaces plan step issues). Libraries that read DUT data reference the SDK package above.

## 15. Operations: backup, upgrade, recovery

| Task | Procedure |
|---|---|
| Backup | Copy `TAP_PATH` (`Tapplans`, `Settings`, `Packages/CDPT`, `Dependencies`), `output/runtime/data/users.bin`, `output/runtime/appsettings.Local.json` (secret), and important `artifacts/`/`testlogs/`. Run history lives in API memory and is not backed up |
| Restore | Stop with `script\run.ps1 -Stop`; restore those directories keeping paths consistent; start with compatible `-Mode`/ports/`-TapPath` |
| Upgrade | Back up; replace build outputs (`build.ps1`); keep `output/runtime` state; for SDK version changes update test library package references; migrations are one-time for accounts only |
| Change runner runtime | Edit `Runner:Runtime` (Execution) and/or `AuthoringRunner:Runtime` (Authoring) to `net48`/`net8`; confirm the corresponding `Runtimes:<key>` executable exists and library TFM matches; restart the API |
| Clean run state | `run.ps1 -Stop`; optionally delete `output/runtime/data/users.bin` (accounts lost), `artifacts/`, `testlogs/`, and `appsettings.Local.json` (regenerates a new JWT key, invalidating tokens) |
| API crash | In-memory sessions/runs are lost; plan files, accounts, artifacts and test logs persist. Operators must reload the page and start a new test |

## 16. Troubleshooting

| Symptom | Likely cause / action |
|---|---|
| `Build output is missing: ...` | Run `script\build.ps1` first (correct `-Target`/output dirs) |
| `TAP_PATH is not an OpenTAP installation` | Pass `-TapPath` or set `TAP_PATH` to the folder containing `OpenTap.dll` |
| `dotnet`/`node` not found | Install on PATH; `run.ps1` checks both |
| Startup times out at `/health` | Inspect `output/runtime/logs/{name}-process.log(.err)`; port in use by unrelated process (`run.ps1` only stops recorded PIDs) or bad config |
| 401 from API after restart | Runtime JWT key changed/removed — sign in again; ensure `output/runtime/appsettings.Local.json` has `Auth.JwtKey` ≥32 chars and both APIs share it |
| `CDPT.Runner.Host was not found. Configured path: '...'` | Wrong `Runner:Runtimes:<Runtime>` or runtime not built; rebuild or fix path |
| Runner fails with `Unknown runner argument` / missing `--session` | Bridge/runner command mismatch or wrong executable; use built runner and correct Runtime |
| `The selected test steps do not exist in this TapPlan.` | Step selection refers to absent step ids/paths; re-select steps |
| `Run command is missing the DUT context snapshot.` / `Unsupported DUT context schemaVersion` | Bridge sent no/invalid context; check API/runner versions agree on schema `1.0` |
| Results show unexpected columns | Check `Runner:ResultDisplay`; fallback warnings (“showing all source columns”) appear when a rule has no matching columns. Invalid config surfaces when starting a run (logs under `output/runtime/logs/runner`) |
| DUT lookup 404/409/410 (`dut_lookup_expired`, `dut_lookup_bound`…) | Lookup TTL elapsed or already consumed: query DUT information again in the Start dialog |
| Provider error 503 `dut_provider_unavailable` | `Execution:DutInfo:Provider` names an unknown provider, or built-in Http cannot reach/times out/gets non-2xx; check Http BaseUrl, network, TimeoutSeconds and upstream status |
| Provider error 502 `dut_provider_invalid_response` | Built-in Http upstream returned bad/oversized JSON, invalid snapshot fields or did not echo SN/ProductCode; inspect MES/WebAPI response contract |
| `Run timed out after N s without runner activity.` | Runner hung/inactive beyond `Runner:RunTimeoutSeconds`; process is terminated and run fails — inspect test log/runner logs |
| Abort timeout | Runner did not acknowledge abort within `Runner:AbortTimeoutSeconds`; process is killed and run ends Terminated/Abort |
| Plans not found for product code | Product code must match plan metadata/file naming; check `RequireProductCodeInFileName`, `ProductCodePattern`, and that plan files are under `ExecutionPaths:TapplanDirectory` |
| NLog files not appearing where expected | `nlog.config` `logDir` is staged by build; check the staged file and that the process account can write `output/runtime/logs/*` |
| Authoring login fails for all accounts | `users.bin` path (runtime bridge), PBKDF2/SHA-256 hash format, or file missing/permissions; users are managed outside the app |
| Development mode in SPA missing | SPA built with `VITE_APP_MODE=production`; rebuild with `-Mode multi` or `development` |
| Frontend reports `Cannot reach the execution backend` / network errors | API unreachable at `/execution-api` or `/authoring-api`; verify proxy targets `CDPT_EXECUTION_API`/`CDPT_AUTHORING_API` and hub WebSocket support |

## 17. Verification

Automated (from the repo root or `CDPT.Frontend`):

```powershell
dotnet test CDPT.Backend\CDPT.Backend.sln -c Release          # backend: Authoring/Execution unit+integration, Contracts tests
cd CDPT.Frontend
npm run type-check ; npm run test:unit ; npm run test:browser  # SPA types, node:test units, Playwright operator workflow
```

Manual backend checklist after deployment:

1. `Invoke-WebRequest http://127.0.0.1:5215/health` and `http://127.0.0.1:5225/health` (and frontend `/health`) return 200; process logs show no errors.
2. `POST /api/v1/auth/login` with a valid account returns `{token,username,expiresAt}`; invalid password returns 401 `Invalid username or password.`
3. Execution `GET /api/v1/execution/access` matches the configured `AccessMode`; in `RemoteAuthenticated`, unauthenticated `/api/v1/catalog/profiles` is rejected.
4. `POST /api/v1/dut-info/lookups` with a serial number and product code returns a lookup id, expiry and snapshot; reusing a bound/expired lookup returns 409/410/404 as documented.
5. Start a run in the SPA with a demo plan; confirm `output/runtime/logs/runner` activity, a test log under `testlogs/`, artifacts under `artifacts/<session>/<run>/`, streamed step results and a terminal run state; stop/abort returns Terminated/Abort even when the runner must be killed.
6. Edit `Runner:ResultDisplay:Tables` in the staged runner `appsettings.json`, start another run, and confirm the Results headers follow the rule (and `Default: "all"` shows all source columns).
7. Confirm `output/runtime/appsettings.Local.json` contains no secrets in logs, and `Auth__JwtKey` never appears in `appsettings.json` files or build output.
8. Kill an Execution API process during a run and restart: frontend recovers with a new session; plans, accounts, logs and artifacts remain on disk.

## 18. Configuration choices, fallback behavior and worked examples

This appendix complements the key tables in §6–§11 with value domains, what happens for unsupported values, and multi-option recipes. Key names and defaults remain those listed in §6.

### 18.1 When validation happens

| Setting or operation | Accepted values and check time | Unsupported/unavailable behavior |
|---|---|---|
| `Execution:AccessMode` | Read before the API is built; case-insensitive `RemoteAuthenticated` or `LocalTrusted` only | Startup fails: `Execution:AccessMode must be 'RemoteAuthenticated' or 'LocalTrusted'.` No fallback from an unknown mode |
| `Auth:JwtKey` / LocalTrusted | Authoring always requires at least 32 UTF-8 bytes. Remote Execution requires it; LocalTrusted Execution does not validate a user-JWT key | Authoring or remote Execution fails startup with `Auth:JwtKey is missing or shorter than 32 UTF-8 bytes...` |
| `Kestrel:Endpoints:*:Url`, `Cors:AllowedOrigins` | Loopback constraints apply only to LocalTrusted. Multiple Kestrel endpoints are allowed. Each CORS entry must be an absolute http/https origin without userinfo, path other than `/`, query, or fragment | Remote mode permits the deployment's chosen binding. LocalTrusted fails startup for any non-loopback endpoint or CORS origin. A trailing `/` is stripped and duplicates are removed case-insensitively; an invalid entry reports `Cors:AllowedOrigins contains an invalid origin` |
| `AuthoringRunner:Runtime`, `Runner:Runtime` | A key in the corresponding `Runtimes` dictionary; the map is not limited by code to two keys. Templates ship `net8`, `net48` | A missing key fails API startup while resolving Runner settings. A configured but absent executable fails process start. No silent flavor fallback |
| `AuthoringRunner:Engine`, `Runner:Engine` | Only `opentap` is implemented; Authoring trims and lowercases the name | Authoring Runner fails with `Authoring engine '<name>' is not implemented. Supported engine: opentap.` and exit code 3. Execution reports a failure event. There is no alternate engine |
| `AuthoringRunner:ProcessStartTimeoutSeconds`, `CommandTimeoutSeconds`; `Runner:ProcessStartTimeoutSeconds`, `AbortTimeoutSeconds`, `RunTimeoutSeconds` | Integer seconds; small positive values clamp to minimum 1/5/1/1s as described in §6. `RunTimeoutSeconds <= 0` disables the inactivity watchdog; it is not a total-duration limit | Timeout produces the documented failure/cleanup. Positive in-range values retain their meaning |
| `ExecutionPaths:ProductCodePattern` | Any .NET regular expression; not validated during API startup | A bad pattern throws when the execution catalog is first constructed, rather than as a friendly configuration diagnostic |
| `Execution:DutInfo:Provider` | Trimmed, case-insensitive match against a registered `IDutInfoProvider.Name`. Built-in `OperatorInput` and `Http` | Unknown provider name: API starts, lookup returns503 and never falls back. Provider=Http validates Http settings at startup; invalid values fail startup |
| `Runner:ResultDisplay` | Read once when the Runner starts; strict JSON. Default accepts only `standard-measurement` / `all`, case-insensitive | Invalid JSON/default, empty Columns, duplicate rules/sources, empty Title and similar errors produce Runner stderr `Runner options error` and normally exit code 2 |
| `Runner:RunContext:AuthoringDebug` | `UseConfiguredContext` is a boolean defaulting to false. Context is parsed only when true | With false, Context content is ignored. With true, missing fields/bad version/date fail only Debug with `Authoring debug DUT context is invalid: ...`; Execution is unaffected |
| `Logging:LogLevel:*` | Standard .NET values `Trace`, `Debug`, `Information`, `Warning`, `Error`, `Critical`, `None`, case-insensitive | Filters the Microsoft logging pipeline only. NLog file rules and levels remain independent; Runner does not bind Logging. Set file categories in `nlog.config` |

`OpenTapPaths:TapPath` and `CdptPath` expand `%VAR%`; a nonblank result that still contains `%` is not applied as an environment override. Other path values containing `%TAP_PATH%`/`%CDPT_PATH%` use the final environment values. Blank paths resolve to the process base directory; relative paths resolve against each API/Runner directory, not the caller's working directory.

### 18.2 Access, authentication and combinations

| Scenario | API settings | Browser behavior | Important boundary |
|---|---|---|---|
| Default remote authentication | Execution `AccessMode=RemoteAuthenticated`; same `Auth:JwtKey` and `Auth:Issuer` on both APIs; shared account DB; Execution operators need Admin or ExecutionOperator | Execution asks for sign-in, keeps credentials in per-tab storage, and returns to the compact sign-in card on expired/401/403 access | `TokenHours <= 0` behaves as 1h. Changing the signing key invalidates all existing tokens. Tokens are audienced separately for Authoring/Execution |
| Explicit local workstation | Execution `AccessMode=LocalTrusted`; every Kestrel endpoint and any CORS origin must be loopback | No login/Logout; per-session capability token and Web Lock block cloned-tab takeover | Controlled local convenience, not remote authentication. Never expose LocalTrusted through a non-loopback reverse proxy. Authoring still requires JWT |
| Authoring with local Execution | Authoring remains authenticated; Execution independently uses LocalTrusted | Development still signs in. Returning to Execution follows local access rules | `run.ps1` exports `Execution__AccessMode` from the runtime JSON's **Auth.AccessMode**. Direct API launch uses Execution:AccessMode |

Example local override in an API's optional `appsettings.Local.json` beside the executable:

```json
{
  "Execution": { "AccessMode": "LocalTrusted" },
  "Kestrel": { "Endpoints": { "Http": { "Url": "http://127.0.0.1:5215" } } },
  "Cors": { "AllowedOrigins": [ "http://127.0.0.1:5173" ] }
}
```

Using `run.ps1`, put `"Auth": { "AccessMode": "LocalTrusted" }` in `output/runtime/appsettings.Local.json` instead; the launcher translates it to the child API environment variable. The page must also be reached as loopback without a proxy rewriting Host.

### 18.3 Build/run modes, runtimes and timeouts

```powershell
# Repository root; provide the installation through the environment.
$env:TAP_PATH = '<OpenTAP installation>'
.\script\build.ps1 -Target all -Configuration Release -Mode multi
.\script\run.ps1 -Mode multi -ExecutionPort 5215 -AuthoringPort 5225 -FrontendPort 5173

# RunContext: select the 32-bit-compatible runner flavor when required
$env:Runner__Runtime = 'net48'
$env:AuthoringRunner__Runtime = 'net48'
.\script\run.ps1 -Mode multi
```

`multi` serves both operator and authoring surfaces; `production` exposes production execution without starting Authoring; `development` is the authoring/development entry. Use `run.ps1` startup parameters `-ExecutionPort`, `-AuthoringPort`, `-FrontendPort`, `-BackendDirectory`, `-FrontendDirectory`, `-TapPath` for deployment-specific locations/ports; only `-TapPath` needs an OpenTAP location. The repository root is derived from the script's own location, not from a hardcoded drive or parent-folder name. `build.ps1 -Target backend|frontend|all` is independent of `-Mode`; the mode controls the SPA API bases and which surface the launcher starts, not the engine.

### 18.4 Result display: rule resolution and recipes

Resolution order: **exact table-name rule** → reserved `StandardMeasurement` rule for a standard measurement table → `Default`. `Default=standard-measurement` gives an unruled standard table six columns (Result Name, Result, Low, High, Unit, Verdict); `Default=all` gives it every raw column. A table without explicit rules uses the built-in six-column fallback when its name is unpredictable per run; explicit `StandardMeasurement` can reorder/hide native columns or add Comment. Any stable plugin table name can map arbitrary raw columns. Missing sources are skipped with a warning; if no column of the rule matches, the projector falls back to all raw columns. `Title` is presentation only. Hiding `Result verdict` does not change semantic verdicts, final verdict, limits, or persisted data.

```json
// A: compact standard table plus a custom plugin table
{
  "Runner": {
    "ResultDisplay": {
      "Default": "standard-measurement",
      "Tables": {
        "StandardMeasurement": { "Columns": [
          { "Source": "Result name", "Title": "Measurement" },
          { "Source": "Result value", "Title": "Measured" },
          { "Source": "Lower limit", "Title": "Low" },
          { "Source": "Higher limit", "Title": "High" },
          { "Source": "Result unit", "Title": "Unit" },
          { "Source": "Result verdict", "Title": "Verdict" }
        ] },
        "MySpectrumTable": { "Columns": [
          { "Source": "Frequency", "Title": "Frequency (Hz)" },
          { "Source": "Amplitude", "Title": "Amplitude" }
        ] }
      }
    }
  }
}
```

```json
// B: every native column for unruled tables, including unknown plugin tables
{ "Runner": { "ResultDisplay": { "Default": "all", "Tables": {} } } }
```

```json
// C: compact standard columns subset; add Comment on one plugin table
{
  "Runner": { "ResultDisplay": { "Default": "standard-measurement", "Tables": {
    "StandardMeasurement": { "Columns": [
      { "Source": "Result name" }, { "Source": "Result value" },
      { "Source": "Result unit" }, { "Source": "Result verdict" }
    ] },
    "MyFixtureTable": { "Columns": [
      { "Source": "Result name", "Title": "Measurement" },
      { "Source": "Result value", "Title": "Measured" },
      { "Source": "Result comment", "Title": "Comment" }
    ] }
  } } }
}
```

The effective file is under the selected Runner directory (`output/backend/Runner/net8` or `net48`). The long-lived Authoring/control Runner reads it at startup; restart APIs after changing rules. Each Execution run reads its new Runner's file. Display projection never changes raw semantic measurement data or verdict computation.

### 18.5 DUT information providers: OperatorInput, built-in HTTP, custom extension

`Execution:DutInfo:Provider` defaults to `OperatorInput`; `Http` is the other built-in value and calls a configured MES/WebAPI. Both return the same read-only snapshot to the SPA. CDPT always allocates its own lookupId/TTL and enforces single-use binding; an upstream cannot change DUT resources, Bench, ComponentSettings or test verdicts. An unregistered provider name does not fall back: the API still starts, but lookup returns503 `dut_provider_unavailable`. With Provider=Http, invalid Http settings fail options validation at API startup.

**Built-in Http configuration**

```json
{
  "Execution": {
    "DutInfo": {
      "Provider": "Http",
      "LookupTtlSeconds": 300,
      "Http": {
        "BaseUrl": "http://mes-middleware:8080",
        "LookupPath": "/api/v1/dut-info/lookups",
        "TimeoutSeconds": 5
      }
    }
  }
}
```

- `BaseUrl`: required for Http, absolute `http://` or `https://` URL with optional deployment path prefix; credentials, query and fragment are rejected. Use plain HTTP only inside a trusted network; HTTPS protects production/cross-network traffic.
- `LookupPath`: default `/api/v1/dut-info/lookups`; must start `/`, no query/fragment/backslash.
- `TimeoutSeconds`: default5, integer1–120, for one upstream HTTP attempt only. `LookupTtlSeconds` independently controls the issued CDPT ticket (clamped1–86400).
- No upstream auth header, automatic retry, redirect-following, polling or concurrency limiter. Each operator lookup sends at most one POST. Use a controlled HTTPS gateway or a custom provider for protected/complex upstream integrations.

**Upstream request implemented by MES/WebAPI**

CDPT sends `POST {BaseUrl}{LookupPath}`, `Content-Type: application/json`:

```json
{ "serialNumber": "SN-001", "productCode": "DEMO-1000" }
```

**Upstream success response**

Any HTTP2xx JSON body up to1MiB:

```json
{
  "snapshot": {
    "schemaVersion": "1.0",
    "snapshotId": "mes-record-2026-0001",
    "serialNumber": "SN-001",
    "productCode": "DEMO-1000",
    "source": "MES",
    "upstreamRevision": "REV-42",
    "retrievedAt": "2026-12-31T12:00:00+08:00",
    "attributes": { "lotNo": "L001", "stationType": "ICT" }
  }
}
```

`schemaVersion` must be exactly `"1.0"`; `snapshotId` and `source` nonblank; `serialNumber` and `productCode` must ordinally echo the request; `retrievedAt` must be a valid non-default ISO-8601 timestamp; `upstreamRevision` may be omitted/null/string; `attributes` must be an object (empty allowed; null/array/scalar rejected). Only `snapshot` is consumed. Any upstream lookupId/expiresAt is ignored; CDPT issues its own `{lookupId,expiresAt,snapshot}` and uses LookupTtlSeconds. The snapshot's source/snapshotId/upstreamRevision/retrievedAt/attributes are preserved after validation.

**Errors and extension boundary**

- HTTP non2xx including3xx, connection/TLS/transport error or timeout >TimeoutSeconds →503 `dut_provider_unavailable`; upstream body/secrets are not echoed. Caller cancellation propagates rather than becoming503.
- Bad JSON, body >1MiB, null snapshot, invalid schema/id/source/timestamp/attributes, or mismatched identity →502 `dut_provider_invalid_response`.
- For a different protocol or OAuth/mTLS/signing/retry/rate limiting, register a custom `IDutInfoProvider` in the Execution API composition root and configure its name. It only supplies a snapshot; CDPT handles tickets and Run binding. Custom provider ordinary exceptions become503; caller cancellation propagates. The SDK makes no network calls itself.

`Runner:RunContext:AuthoringDebug.Context` uses the same snapshot shape: required `schemaVersion="1.0"`, `snapshotId`, `serialNumber`, `productCode`, `source`, `retrievedAt`; `attributes` must be an object; `upstreamRevision` optional string/null. When `UseConfiguredContext=false`, Context is inert; when true, invalid data prevents Debug only. This static config serves Authoring Debug; Execution context must be bound through a lookup ticket.

### 18.6 Logging and retained data

For example, `"Logging": { "LogLevel": { "Default": "Information", "Microsoft.AspNetCore": "Warning" } }` filters only Microsoft logging. NLog file outputs are controlled by `nlog.config` in the deployed directory: separate business/request/external/exception/debug targets, rules and rotation. Changing `Logging` levels does not change NLog business-file thresholds. `Runner:ArtifactsRetentionDays` defaults to 30; `<=0` disables cleanup; startup and every six hours remove top-level run directories whose latest write time is older than the threshold. Truncating streaming logs does not remove original artifacts on disk.
