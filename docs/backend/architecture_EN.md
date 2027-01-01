# CDPT Backend — Architecture

**Product:** CDPT — Common Development & Production Test Platform  
**Version:** v0.0.1-alpha.1  
**Date:** 2026-12-31  
**Scope:** `CDPT.Backend` — Authoring API, Execution API, Runner Host, shared contracts and the DUT-context SDK host.

This document describes the backend as implemented in the current source and operating configuration. It uses the C4 model to organize the current context, container, component, data-flow and decision views; every statement is grounded in the current codebase.

## 1. Purpose and context

CDPT is a station software platform for OpenTAP-based production and development test. It has three separate responsibilities:

| Role | Mode | Responsibility |
|---|---|---|
| Operator | Execution | Sign in (or local trust), select a Bench profile, identify the DUT, choose a TapPlan for the product code, start/stop runs, observe progress, step results, measurements and logs |
| Authoring engineer | Development | Sign in, open/edit/save TapPlans (Steps, annotations, parameters, Input/Output bindings), manage Bench profiles and dynamic ComponentSettings, run an OpenTAP debug session |
| Administrator/operator | Both | Install/build, configure environment, manage accounts, tap paths, runner runtimes, retention and logs |

C4 Level 1 (system context):

```text
 Operator / Authoring engineer
        │ browser (commonly via the frontend proxy)
        ▼
 +----------------------+     +--------------------------+
 | CDPT.Authoring.Api   |     | CDPT.Execution.Api       |
 | ASP.NET Core 8 :5225 |     | ASP.NET Core 8 :5215     |
 +----------+-----------+     +------------+-------------+
            │ JSON-line stdin/stdout HTTP+SSE          │ JSON-line stdin/stdout
            ▼                                          ▼
   CDPT.Runner.Host (net8 or net48)  ◄── one child process per run (Execution) or debug session (Authoring)
            │ OpenTAP engine, plugin search, test steps, result listeners
            ▼
   TAP_PATH (OpenTAP install, TapPlans, Settings, Packages, Dependencies), CDPT_PATH (artifacts, logs, runner binaries)
```

External systems: OpenTAP installation (`TAP_PATH`), the staged CDPT backend root (`CDPT_PATH`), the shared account database `users.bin`, optional Test Library plugin/package, and a reverse proxy in front of the APIs in production.

## 2. Container view

| Container | Technology | Runtime location / port | Responsibility |
|---|---|---|---|
| CDPT.Authoring.Api | ASP.NET Core 8, Kestrel | `output/backend/AuthoringApi`, `http://127.0.0.1:5225` | Accounts, JWT login, Authoring session, TapPlan/profiles/settings/step/annotation endpoints, Input/Output binding, debug control, event log |
| CDPT.Execution.Api | ASP.NET Core 8, Kestrel | `output/backend/ExecutionApi`, `http://127.0.0.1:5215` | Sign-in/access mode, Bench catalog, execution sessions, DUT lookup, runner lifecycle, result/log streams, retention |
| CDPT.Runner.Host | .NET 8 and .NET Framework 4.8 console executables | `output/backend/RunnerHost/net8` and `/net48` (configurable `%CDPT_PATH%\Runner\...`) | Owns the OpenTAP engine in a separate process; speaks JSON-line commands/events over stdin/stdout; loads the selected Test Library plugins |
| Shared libraries | .NET 8 / netstandard2.0 as appropriate | Built/Packed to NuGet feed `output/nuget` | `CDPT.Contracts` (HTTP contracts, result snapshot/display), `CDPT.DutContext.Contracts`, `CDPT.DutContext.Sdk`, DUT SDK packages |
| Runtime data | Files | `output/runtime/data/users.bin`, `runtime/artifacts`, `runtime/testlogs`, `runtime/logs` | Accounts, retained artifacts, per-run test logs, process logs |
| External stores | OpenTAP native | `TAP_PATH/TapPlans`, `TAP_PATH/Settings` (+ Bench, component XML), `TAP_PATH/Packages/CDPT`, `TAP_PATH/Dependencies` | Plans, OpenTAP component settings, Bench profiles, optional test library, OpenTAP/Test Library binaries |
| DUT information | Configured provider | Plug-in point in Execution API | Produces validated DUT context snapshots for runs (default: operator input) |

The three main containers are deployed together by `script/build.ps1` and started by `script/run.ps1`, but are independent OS processes: an API crash does not take the other API down; each runner process is replaceable without restarting an API.

## 3. Component architecture

### 3.1 Authoring API

| Component | Files (under `src/CDPT.Authoring.Api`) | Responsibility |
|---|---|---|
| Host/bootstrap | `Program.cs`, `appsettings.json`, `appsettings.Development.json`, `nlog.config` | Kestrel binding `OpenTapPaths`, DI registration, JWT auth with configurable key/issuer, CORS policy, runner runtime selection, NLog, startup validation |
| Auth | `Controllers/AuthController.cs`, `Services/SqliteAuthoringAuthService.cs`, `Options/AuthoringAuthOptions.cs` | `users.bin` SQLite account store, PBKDF2 password hashes, JWT issuing (`Auth:JwtKey` required, ≥32 characters; issuer `CDPT`, lifetime `TokenHours`), admin/operator accounts; login endpoint |
| Access/session | `Controllers/SessionController.cs`, `Session/AuthoringSessionStore.cs` | One in-memory authoring session per client; runner process lifetime, pending debug run, event log; session create/delete |
| Plans | `Controllers/TapPlanController.cs` / plan services | List/open/new/save/save-as/close TapPlans; path guard (`TapPlanPathGuard`), validation, issues/warnings, parameters, step selection, annotations; `AuthoringPlanDocument` serialization to/from OpenTAP plan via the runner |
| Steps/annotations | `Controllers/TapPlanStepController.cs`, `Services/StepApplyService` | Annotation reads/writes, multi-edit, apply to loaded runner plan, debug-paused handling, resource validation, revert on failure |
| Parameters | `Controllers/TapPlanParameterController.cs` | Parameter management through OpenTAP dynamic members (create/update/remove/value), no separate CDPT parameter table |
| Input/Output | `Controllers/TapPlanInputOutputController.cs`, `Services/InputOutputService` | Available outputs, compatible types, assignment/unassignment, input references, `Input<T>` deserialization/persistence, consumer de-duplication |
| Settings/components | `Controllers/SettingsController.cs`, services | Settings overview, Bench profiles list/current/activate, ComponentSettings list/get/save, available component types, resource candidates, ResultDisplay defaults |
| Profiles | `Controllers/ProfileController.cs` | Bench profile create/update/delete, single path segment name + normalized subdirectory containment guard (ADR-010), map invalid names/paths to 400/404 |
| Files/runtime | `Controllers/FilesController.cs` | Server-side file browsing/validation for TapPlan paths within configured roots (`AuthoringPaths:FilePathRoots`) |
| Runner bridge | `Services/Runner/Authors/DebugSessionBridge` / `AuthoringLoopClient` / runner process manager | Starts the net8 or net48 runner for the session, writes JSON-line commands, reads events, exposes plan/settings/step operations |
| DTO/contracts | `Contracts` project (shared with Execution) | Request/response DTOs, `BenchSettingsService` compatibility rules, profile mapping |

Authoring-internal flow: HTTP request → controller → service → runner command/response → OpenTAP in runner; in-memory session state holds only references (runner process, selected plan/file, event queue); durable state is written via OpenTAP save operations to `TAP_PATH`.

### 3.2 Execution API

| Component | Files (under `src/CDPT.Execution.Api`) | Responsibility |
|---|---|---|
| Host/bootstrap | `Program.cs`, `appsettings.json`, `appsettings.Development.json`, `nlog.config` | Kestrel binding, JWT authentication with shared `users.bin` and runtime key, access-mode configuration, SignalR hubs, repositories, hosted services, CORS, NLog |
| Access/auth | `Controllers/ExecutionAccessController.cs`, auth services | `GET /api/v1/execution/access` returns mode/requires-login; login issues JWT; `LocalTrusted` is accepted only for loopback requests and does not require credentials; remote mode requires JWT |
| Sessions | `Controllers/SessionsController.cs`, `Services/ExecutionSessionStore`, `Services/RunStartService` | Session create/get/delete; profile/plan selection; atomic run reservation (`TryReserveRunAsync`), idempotency fingerprint, owner scoping, active-run exclusivity; snapshot/status/results/logs queries; abort and pause-toggle |
| Runner bridge | `Runner/RunnerProcessBridge.cs`, `Runner/RunnerCommandWriter`, `Runner/RunnerEventEnvelope`, `Runner/ManagedRun` | One runner process per run; builds the `run` command with plan, profile, DUT snapshot, selected steps, artifacts dir, log options; streams events to hubs and repository; abort/timeout/shutdown; cleanup after terminal state |
| Result projection | `Results/ResultTableProjector`, `Results/ResultTableSchema`, `ResultDisplayOptions/Loader` | Applies `Runner:ResultDisplay` rules to the runner's published tables: columns, fallback to standard measurement or all columns, typed cells, legacy row support; publishes v2 result snapshots with display layout |
| DUT lookup | `Controllers/DutInfoController.cs`, `Services/DutInfo/...`, `DutInfo:Provider` setting | Provider abstraction with built-in `OperatorInput` and optional `Http` upstream adapter, validation against contracts, single-use lookup ticket with TTL (`LookupTtlSeconds`), stored in memory until run start or expiry |
| Realtime hub | `Hubs/ExecutionHub.cs`, `Hubs/ExecutionLeaseHub.cs`, `Hubs/ExecutionEventStream` (control/results/logs) | Envelope routing by session/run, sequence-numbered batches, joining sessions/runs, lease claim/reclaim, connection generation tracking |
| Lease | `Execution/ExecutionLeaseManager.cs`, `Execution/ExecutionLeaseOptions.cs` | High-entropy owner token (server stores hash only); claim binds connection id + generation; grace timer on disconnect; expiry marks lease and aborts only the active run |
| Repository | `Execution/InMemoryExecutionRepository` | Sessions, runs, run events/logs in memory; run state transitions and terminal persistence (`TryCompleteRunAsync`) |
| Catalog/settings | `Controllers/CatalogController.cs`, `Controllers/SettingsController.cs`, `Services/BenchSettingsService` | Bench profiles, TapPlan catalog filtered by product code, settings overview, ComponentSettings (generic parameters/resources/list items), read-only profile catalog for operators, runner ResultDisplay defaults |
| Retention | `Services/Artifacts/ArtifactRetentionService.cs` | Deletes top-level artifact directories older than `Runner:ArtifactsRetentionDays` at startup and every 6 h; disabled when ≤0 |
| Runner settings | `RunnerSettingsClient` | Reads `Runner:ResultDisplay` from the runner `appsettings.json` for defaults projection; result display defaults exposed through the settings overview |
| Health/hosted | `Controllers/HealthController.cs`, `HostedServices` | `/health` and `/healthz` liveness; runner shutdown, lease timers, retention |

### 3.3 Runner Host

| Component | Files (under `src/CDPT.Runner.Host`) | Responsibility |
|---|---|---|
| Entry/loop | `Program.cs`, `Protocol/ProtocolWriter`, `Runner/RunnerLoop.cs` | Parse args, configure OpenTAP, log, start either authoring loop or execution loop; JSON-line commands (`run`, `abort`, `shutdown`, `ping`) and events (`ready`/pong, `planLoaded`, `stepStarted`, `stepFinished`, `result`, `log`, `runCompleted`, `runFailed`, `error`) |
| Environment | `Environment/OpenTapEnvironment` (or equivalent) | Resolve `TAP_PATH`, add plugin directories, optionally scan plugins, activate Bench profile per run, resolve installs/OpenTAP assembly |
| Execution engine | `Engine/OpenTapEngine.cs` + `EngineRunRequest` | Validate context, load plan, select steps (IDs/canonical paths, keep ancestors, disable unrelated branches), attach CDPT result/listener/log, execute plan, map verdict |
| Results | `Results/CdptResultListener`, `ResultTableProjector`, `ResultTableSchema`, `ResultSettings` resources | Convert OpenTAP result tables to display snapshots; skip result listeners whose resource settings are unconfigured (warning); default standard measurement columns |
| Run context | `RunContext/RunContextApplier`, `RunContext/DutContextSnapshot`, `RunContext/RunContextPreparationListener` | Deserialize the immutable DUT snapshot, publish `SerialNumber`/`ProductCode` as run parameters (`CDPT` group) and result metadata, and expose read-only context to the SDK |
| Logging | `Logging/CdptLogListener`, `TestRunLog`, `LoggingBootstrapper` | Optional per-run file log under `TestLogDirectory` with name pattern, capture `showLogs`/`minimumLogLevel`, NLog for process logs |
| Authoring engine | `Authoring/AuthoringLoop`, `Authoring/AuthoringSession`, `Authoring/AuthoringDebugDutContext`, `PlanLoader`, `ProfileApplier`, `StepSelection/Annotation/Parameter/Settings` handlers | Long-lived authoring runner: plan load/save, step/annotation/parameter operations, settings overview/components, bench profiles, debug session start/pause/resume/step/jump/abort and event queue; debug context resolved from `Runner:RunContext:AuthoringDebug` |
| Guards | `TapPlanPathGuard` (used by both APIs and runner), `ProfilePathGuard` | Reject out-of-root plan/provider paths and invalid Bench profile names/paths in depth (API + runner) |

### 3.4 Shared libraries and tests

| Project | Purpose |
|---|---|
| `CDPT.Contracts` | HTTP DTOs shared by APIs and frontend types: execution access, sessions, runs, DUT lookup, settings/overview, component settings, bench profiles, `ResultDisplayDefaultsDto`, `ResultDisplayColumnDto`, result snapshot/row/cell contracts, SignalR envelopes |
| `CDPT.DutContext.Contracts` / `CDPT.DutContext.Sdk` | Versioned DUT snapshot contract (`schemaVersion "1.0"`), run parameter/group constants, SDK for test steps to read the active DUT snapshot (packed as NuGet package and staged into runner directories) |
| Test projects | `CDPT.Authoring.UnitTests`, `CDPT.Authoring.IntegrationTests`, `CDPT.Execution.UnitTests`, `CDPT.Execution.IntegrationTests`, `CDPT.Contracts.Tests`; test host extras (`StubAuthoringRunner`, `StubExecutionRunner`) compile into test output only |
| Scripts | `script/build.ps1`, `build-backend.ps1`, `build-frontend.ps1`, `run.ps1`, `internal/Cdpt.Runtime.ps1` (see user manual) |

## 4. Key flows

### 4.1 Build and start

```text
build.ps1 -Target all -Mode multi -TapPath <TAP>
  ├─ build-backend.ps1: pack Contracts/DUT SDK → output/nuget; build+test; publish AuthoringApi, ExecutionApi, Runner net8/net48 into output/backend
  │     copies OpenTap.dll + OpenTap.Package.dll into both runner dirs; stages DUT Contracts/Sdk DLLs; rewrites NLog logDir
  └─ build-frontend.ps1: npm ci/install, type-check, build → output/frontend, copies server/cdptServer.mjs
run.ps1 -Mode multi  → runtime bridge ensures output/runtime/appsettings.Local.json; starts Execution API (5215) + Authoring API (5225) + Node frontend (5173); health-polls /health
```

### 4.2 Sign-in and access control

1. `GET /api/v1/execution/access` reports `{mode, requiresLogin}`; `LocalTrusted` applies only to loopback callers.
2. Remote: `POST /api/v1/execution/access/login` verifies credentials in `users.bin` (PBKDF2) and issues a JWT (issuer `CDPT`, key from runtime config, lifetime `Auth:TokenHours`). Authoring login uses the same account store and key.
3. Requests carry `Authorization: Bearer <token>`; local requests additionally send `X-CDPT-Local-Request: 1`. Both APIs validate signature (HS256), issuer `CDPT`, lifetime (1 min clock skew) and audience: Authoring tokens carry audience `cdpt-authoring` and Execution tokens carry audience `cdpt-execution`, so a token issued by one API is not accepted by the other and users sign in separately per surface. The signing key is the same shared `Auth:JwtKey`.
4. Execution authorization policy: authenticated principal (or validated local-trust) is required; when authenticated, operations are restricted to resources owned by that principal. Authoring endpoints require a valid JWT; current code performs authentication but does not enforce an authoring role beyond a valid principal.

### 4.3 Execution run lifecycle

```text
Operator/SPA          Execution API                         Runner process (one per run)
    │ lookup DUT ─────► DutInfo provider → snapshot, lookupId (TTL) in memory
    │ POST run {dutLookupId, SN, PC, showLogs, logLevel, idempotencyKey}
    │                  ├─ TryReserveRunAsync: session exists, Ready, no active run, key/fingerprint, selection version
    │                  │     same key+fingerprint → original run; same key+different payload → 409 idempotency_conflict
    │                  ├─ consume lookup, create Run(Queued/Starting), session.ActiveRunId set
    │                  ├─ RunnerProcessBridge.StartRunAsync → process --session --engine --opentap-dir --tapplan-dir --plugin-dir...
    │                  │       wait ready → send {command:"run", runId, planPath, profileName, dutContext, selectedSteps,...}
    │                  │◄── pong(runnerReady)
    │                  │◄── planLoaded, stepStarted, stepFinished, result(snapshot), log, runCompleted/runFailed (JSON lines)
    │                  ├─ event pump → repository + SignalR (control/results/logs) + ResultTableProjector (display)
    │                  └─ terminal: compare-exchange terminal state once → drain events (≤10 s) → finalize verdict → TryCompleteRunAsync
    │◄── 202 {runId}  │       → publish RunCompleted control event → log "Run finished: ..." → cleanup (shutdown → kill after 5 s)
```

Rules that hold in current code:

- Start reservation is atomic per API instance; the run belongs to the server after reservation, and client disconnect does not cancel it.
- Idempotency fingerprint is SHA-256 over the start payload excluding the key; replay returns the original run, including a terminal one.
- The runner is started with the configured runtime (`Runner:Runtime`, net8/net48) resolved through `Runner:Runtimes`; missing executable gives the configured path and tried locations in the error.
- The DUT snapshot is required; missing or invalid snapshots and unsupported `schemaVersion` fail the run before engine work. `SerialNumber` and `ProductCode` may not be empty. The API and runner persist only the documented run parameters and result metadata for this context.
- `selectedSteps` (distinct, case-insensitive) limits execution to those plan steps plus their traversal ancestors; unmatched selection fails the run.
- Timeouts: process start `ProcessStartTimeoutSeconds` (30 s), abort delivery `AbortTimeoutSeconds` (15 s), inactivity `RunTimeoutSeconds` (3600 s; ≤0 disables). Inactivity timeout → Failed/Fail "Run timed out after {n}s without runner activity."; abort before command delivery marks Terminated/Abort and kills the process.
- Pause is not supported for execution runs; the pause-toggle endpoint is a no-op.
- Cleanup awaits the completion, sends `shutdown`, waits 5 s, then kills/disposes the process and removes the run entry.

### 4.4 Results, display projection and repeat semantics

1. OpenTAP result tables → `CdptResultListener` builds `ResultSnapshot` with stable `resultId`, columns, typed cells and a renderer; `ResultTableProjector` derives `RawColumns` and `Display`.
2. Display rules (loaded from the runner `appsettings.json` `Runner:ResultDisplay`): exact table-name rule (case-insensitive), else `StandardMeasurement` rule when the table has both `Result name` and `Result value`, else all columns with a warning. Default mode (`standard-measurement` or `all`) is applied to standard-measurement tables without a rule. Columns map native names (`Result name`, `Result value`, `Lower limit`, `Higher limit`, `Result unit`, `Result verdict`, `Result comment`) to roles; unknown columns are shown with their native names.
3. Execution API publishes v2 snapshots inside result events; the log/results events are sequence-numbered per stream. `ResultDisplayDefaults` (default mode + columns) is computed from the same rules and exposed through `GET /api/v1/settings` so clients render matching initial headers before the first result.
4. Repeated Steps keep the same `stepId`; test cases are plan leaf steps. The "show last cycle step result only" preference is a browser-local display choice (not a server setting); the backend keeps all result events/snapshots. The client prunes old cycles locally and may show the latest-cycle verdict when the OpenTAP aggregate verdict is Fail.
5. Table names and measurement semantics originate from the test library/OpenTAP; CDPT display configuration changes only presentation.

### 4.5 Authoring session, plan editing and save/apply

1. `POST /sessions` creates an in-memory Authoring session; the API starts the authoring runner (`--mode authoring`, configured runtime). The runner loads OpenTAP, scans plugins when configured, and serves requests over JSON lines.
2. Open/list: the API lists TapPlans in `AuthoringPaths:TapplanDirectory`; opening reads via the runner (`PlanLoader`) into an `AuthoringPlanDocument` (steps with annotations, parameters, I/O links, issues, warnings). File writes and reads are guarded by `TapPlanPathGuard` (top-level file name under the TapPlan directory; no traversal; controlled Save As to a different non-existing file; `.TapPlan` extension appended when omitted; explicit extension must be `.TapPlan`; New/Open require explicit extension).
3. Annotation writes are sent per Step and applied on the runner's loaded plan. The API validates type/resource compatibility; unsupported values or setter exceptions revert the in-memory value and return an error. Failed writes do not change the file. Multi-select annotation editing is applied field-by-field with the same rules.
4. Parameter operations use OpenTAP dynamic members (`[Dynamic]`/parameter metadata); there is no CDPT parameter table. Parameter value edits are dirty in memory until saved.
5. Input/Output: the API computes available outputs and compatible types; assignment is persisted in the plan's `<TestStep.Inputs>`; one output can feed multiple inputs, both input kinds support a single source; parameters and I/O bound to the same name are rejected; type mismatches and self-binding are rejected; producer-after-consumer ordering is rejected except for BeforeRun outputs.
6. Apply sends the step's current annotations to the runner and returns the refreshed plan on success; it does not write the plan file. Save validates plan issues and serializes the plan to the TapPlan path via the runner. Auxiliary catalog refreshes after save do not revert a successful save.
7. Profile/settings: settings overview and ComponentSettings come from the runner's loaded OpenTAP settings components (generic parameter/resource descriptors); saving updates the open settings component and persists via OpenTAP. Bench profile switching is guarded until no plan is open and debug is inactive; activation sets the OpenTAP Bench profile before a debug run.

### 4.6 Debug flow

`POST debug/start` creates a debug run in the authoring runner with the selected plan/profile, context from `Runner:RunContext:AuthoringDebug` (configured snapshot only when `UseConfiguredContext=true`, otherwise none), pause points and breakpoints. The runner executes on a background thread and exposes an event queue; clients poll `events` with a cursor. Commands: pause, resume, step, jump (to StepId), abort. Annotation Apply while paused validates against the loaded plan and refreshes it. Terminal debug states stop polling. Debug does not affect Execution sessions.

### 4.7 Settings, profiles and components

- **Overview** (`GET /api/v1/settings` in both APIs): current Bench profile, profile list, dynamic ComponentSettings summaries and `ResultDisplayDefaults`; Authoring additionally exposes available component types. Execution's profile/component view is read-only for operators.
- **Components**: list returns loaded component types with parameters and resources; get returns one component's generic contract; save writes parameter values/items through the runner. Resource parameters carry both a `value` (resource name) and `resourceName`; the backend normalizes both and rejects unknown resources, rolling back in-memory state. A component file may be absent for a type discovered from a loaded DLL ("available"); the Authoring surface can create it.
- **Bench settings**: `BenchSettingsService` reads OpenTAP Bench profiles, tolerates legacy scalar fields and omitted connections, and rolls back on validation/save failure. Profile names are single path segments and resolved paths must stay under the Bench directory (ADR-010); invalid entries are hidden and mapped to 400/404.
- **ResultDisplay defaults**: read by `RunnerSettingsClient` from the runner `appsettings.json`; invalid or unsupported default raises a clear configuration error; the same defaults are used for initial results headers.

### 4.8 DUT lookup and SDK

`DutInfo:Provider` selects `OperatorInput` (default) or the built-in `Http` adapter (`DutInfo:Http` options); `LookupTtlSeconds` bounds the single-use lookup ticket independently of the upstream query timeout. Lookup responses carry `{lookupId, expiresAt, snapshot}` with schema version, identity (`serialNumber`, `productCode`), source, revision, timestamp and attributes. Runs consume the ticket atomically. The snapshot reaches test code read-only: the runner puts `SerialNumber`/`ProductCode` in the `CDPT` run-parameter group and result metadata, and the DUT SDK reads the snapshot from those run parameters. The SDK/contracts are packed to the NuGet feed and staged into both runner directories; test libraries reference them at compile time and load them at runtime.

### 4.9 Logging and retention

| Output | Owner | Location / rotation |
|---|---|---|
| API process logs | NLog (`nlog.config`) | `${basedir}/../../runtime/logs/authoring` and `.../execution`, `api-${shortdate}.log`, 2 MB × 10, layout with timestamp/level/logger/message/exception |
| Runner process logs | NLog | net8 and net48 `nlog.config` staged with `logDir` rewritten to `${basedir}/../../../runtime/logs/runner`; `runner-${shortdate}.log`, 2 MB × 10 |
| Per-run test logs | Runner `TestRunLog` | `Runner:TestLogDirectory` (runtime bridge → `output/runtime/testlogs`), filename pattern `{SN}_{Timestamp}.log` (tokens `{SN}`, `{ProductCode}`, `{RunId}`, `{SessionId}`, `{Timestamp}`); `.log` appended if no extension; written only when `showLogs` is true |
| Run logs/events | Execution API in-memory repository | Streamed to clients and held until session deletion |
| Artifacts | Execution API `ArtifactRetentionService` | Under `Runner:ArtifactsDirectory` (`runtime/artifacts`) in per-session/per-run folders; top-level directories whose last write is older than `ArtifactsRetentionDays` (default 30) are deleted at startup and every 6 h; disabled at ≤0 |
| Build/process stdout/stderr | `run.ps1` | `output/runtime/logs/{execution,authoring,frontend}-process.log` and `.err` |

## 5. Data ownership and state

| Data | Owner / store | Lifetime | Consistency notes |
|---|---|---|---|
| TapPlan files (`*.TapPlan`) | OpenTAP TapPlans under `TAP_PATH` (Authoring paths configurable) | Durable | Single authoritative serialized form; reads/writes via runner and path guard; edited state is unsaved until Save |
| OpenTAP/Bench/Component settings | `TAP_PATH/Settings` and `Settings/Bench` | Durable | Written by runner through OpenTAP; shared by both APIs; invalid saves roll back |
| Accounts (`users.bin`) and JWT key | SQLite DB at `Auth:DatabasePath`; JWT key in API config (runtime Local config) | Durable | Both APIs validate with the same key/issuer; passwords PBKDF2; no default credentials |
| Authoring sessions, loaded plan | Authoring API memory + authoring runner memory | Session/process | Lost on API/runner exit; file remains; one session per client |
| Debug run/events | Authoring runner memory | Debug session | Event queue bounded; polled by cursor |
| Execution sessions, runs, selected profile/plan | Execution API in-memory repository | API process | Lost on restart; owner-scoped; active run tracked per session |
| Run results/logs/events | Execution API memory + SignalR streams | Until session removal | Sequence-ordered per stream; snapshot/log/result queries for catch-up |
| DUT lookup tickets | Execution API memory | TTL / until consumed | Single use; expiry rejected |
| DUT run context | Run command + runner run parameters + result metadata | Run | Read-only; never writes OpenTAP DUT resources |
| Leases | Execution API memory + SignalR connection | Connection/grace | Owner-token hash; generation rejects stale callbacks; expiry aborts active run |
| Artifacts | `output/runtime/artifacts` (configurable) | Retention window | Cleanup by last-write age only; no DB record |
| Test logs | `output/runtime/testlogs` (configurable) | Not auto-deleted by CDPT | One file per run when `showLogs`; operators manage disk |
| Configuration | `appsettings*.json`, environment variables, `appsettings.Local.json` | Durable | Precedence: env > `appsettings.{Environment}.json` > `appsettings.json`; runtime bridge supplies keys only |

Backup guidance: back up TapPlans, `TAP_PATH/Settings`, `TAP_PATH/Packages/CDPT`, and `users.bin`; run history, events, in-memory lookup tickets and leases are deliberately not durable.

## 6. Security boundaries

| Boundary | Controls |
|---|---|
| Client ↔ API | JWT bearer authentication in remote mode; HTTPS expected at the reverse proxy. LocalTrusted applies only to loopback; remote mode requires credentials. CORS allow-list from `Cors:AllowedOrigins` (empty by default) |
| Account store | SQLite `users.bin` with PBKDF2 hashed passwords; JWT key required at startup (no default); token lifetime `Auth:TokenHours`; both APIs share the key/issuer; no default accounts |
| API ↔ Runner | JSON lines over local stdin/stdout of a child process; no network port; runner is started from configured runtime paths (net8/net48); API never executes plan logic in-process |
| Runner ↔ OpenTAP/plugins | OpenTAP loaded from `TAP_PATH`; plugin directories from config/package directories; authoring mode scans plugins only when configured; the optional Test Library is loaded as an OpenTAP plugin; a missing library degrades plan resolution instead of blocking startup |
| Filesystem | TapPlan path guard ensures top-level files under the TapPlan directory (API + runner validation on load and save; no traversal; controlled Save As, no overwrite, extension rules); Bench profile path guard for single-segment names and subdirectory containment; authoring file browser restricted to `FilePathRoots` |
| Plan content | Test code runs in the runner process with the station user's rights; plan files are trusted configuration within `TAP_PATH`; DUT attributes are data only and are not interpreted as code |
| Secrets and runtime config | JWT key generated once into `output/runtime/appsettings.Local.json` (48 random bytes, Base64) or supplied via `Auth__JwtKey`; runtime config holds DB path and runner paths; no secrets in appsettings checked into the repo; logs do not print tokens |
| Artifacts/logs | Written under runtime/configured roots; artifact retention deletes only top-level directories under the artifacts root; operators should protect runtime directories and logs |
| Network exposure | Default bindings are loopback (`127.0.0.1`); exposing APIs to a network requires a reverse proxy with TLS and JWT mode; `AllowedHosts` defaults to `*` and should be tightened when hosted |

## 7. Deployment topology

```text
Browser ──HTTPS──► Reverse proxy (production) / Node CDPT frontend proxy (station, :5173)
                      ├── /execution-api/* ──► CDPT.Execution.Api :5215 (REST + SignalR hubs /hubs/execution, /hubs/execution/events|results|logs)
                      ├── /authoring-api/* ──► CDPT.Authoring.Api :5225 (REST; only in multi/development)
                      └── /             ──► output/frontend
Execution API ──stdin/stdout──► CDPT.Runner.Host (net8 or net48, one process per run)
Authoring API ──stdin/stdout──► CDPT.Runner.Host (net8 or net48, long-lived authoring runner per session)
Runners ──► OpenTAP (TAP_PATH) + Test Library plugins + CDPT.DutContext.*; write to TAP_PATH and runtime artifacts/testlogs
```

| Environment | Started processes | Notes |
|---|---|---|
| `multi` | Execution API, Authoring API, Node frontend | Both surfaces; `run.ps1` default |
| `production` | Execution API, Node frontend | Authoring not started or built; frontend built Execution-only |
| `development` | Authoring API, Node frontend | Authoring-only station; Execution API absent |
| Reverse-proxy production | APIs (+ frontend static files) under one origin | Map `/execution-api` and `/authoring-api`; WebSocket upgrade required for SignalR; set `Cors:AllowedOrigins` only if cross-origin |

Build outputs (repository-local under `output/`): `output/backend/{AuthoringApi,ExecutionApi,RunnerHost/net8,RunnerHost/net48}`, `output/frontend`, `output/nuget`, `output/runtime/{appsettings.Local.json,data,artifacts,testlogs,pids,logs}`. The repository contains sources, `script/`, and the git-ignored generated `output/`; only `TAP_PATH` is an external location. The backend is built for Windows (runner net48 requires .NET Framework 4.8 and the matching test-library target; net8 runner requires .NET 8). Both `TestLibrary/TestLib` and `Runner/TestLib` layouts under `TAP_PATH/Packages/CDPT/Dependencies` are discovered by the runner. `OpenTap.dll` and `OpenTap.Package.dll` are copied into both runner output directories at build time.

## 8. ADRs and rationale

### 8.1 Core architecture decisions

| ADR | Decision | Rationale |
|---|---|---|
| ADR-001 | APIs are engine-neutral; OpenTAP exists only in the Runner | Keeps web APIs testable and crash-isolated from engine/test-code faults; allows runner replacement and runtime selection |
| ADR-002 | Editable annotations drive the UI; no per-Step-type hardcoded forms | New test-step types become editable without API/UI changes; one generic annotation contract |
| ADR-003 | Parameters reuse OpenTAP dynamic members; no CDPT parameter table | Single source of truth in the plan/engine; avoids sync and migration issues |
| ADR-004 | Execution stream split into Control/Results/Logs | Control events are small and high-priority; results and logs are batched, independently sequenced and droppable/catch-up-able |
| ADR-005 | Execution run state in an in-process repository | Single-station scope; low latency; simple consistency; accepted loss on API restart with explicit plan/log/artifact persistence elsewhere |
| ADR-006 | Authoring JWT; Execution JWT by default with optional LocalTrusted | Production stations need authenticated operators; single-user lab stations can run loopback without credential friction; JWT key has no default |
| ADR-007 | Support net8 and net48 Runners | Test libraries are compiled against different OpenTAP/.NET targets; runtime selection avoids forcing one toolchain per station |
| ADR-008 | Input/Output binding uses CDPT's own selector, not OpenTAP's native AssignOutputDialog | Enforces single input source, type compatibility, self/ordering rules and persistence in the plan with predictable API behaviour |
| ADR-009 | TapPlan limited to top-level file names in the configured root with controlled Save As | Prevents path traversal, overwriting and ambiguous file identity; validated in both API and runner |
| ADR-010 | Bench profile names are single path segments with normalized subdirectory containment | Prevents escaping the Bench directory and path aliasing; invalid legacy entries hidden and mapped to explicit errors |

### 8.2 Implementation decisions

| Decision | Rationale / evidence |
|---|---|
| Atomic run reservation with SHA-256 request fingerprint and idempotent replay (`TryReserveRunAsync`) | Concurrent double-taps, retries after reloads and lost responses must not create two runs or rerun a completed start; original run is returned for the same key+payload, conflict for a different payload |
| Per-run runner process for Execution; long-lived runner per Authoring session | Execution runs cannot leak state between runs and are killed/cleaned deterministically; authoring needs in-memory editable plan state across requests; session-scoped bridge reuses one process for many requests |
| DUT context as read-only snapshot in run command/run parameters/result metadata | Provider-agnostic (operator input, future upstream), validated identity, and read-only SDK access; context is confined to explicit run data |
| Result snapshots with display projector and runner-configured `Runner:ResultDisplay` | Test libraries publish arbitrary tables; default/view rules belong to station config, not frontend code; initial headers and live rows share one source of truth |
| Execution API reads runner settings for display defaults | Operators see the column layout that the runner will publish immediately at start; no duplicated configuration |
| DUT lookup tickets with TTL and single use | Prevents stale identity reuse; pairs with atomic consumption during start reservation |
| Lease with owner-token hash, connection/generation binding and grace abort; client Web Locks | Protects one session from two tabs/clients while allowing reload recovery; on expiry only the active run is aborted and stale callbacks are ignored |
| Frontend-local repeat preference `showLastCycleOnly` | Presentation-only and per operator browser; backend retains all data; avoids adding per-user server state |
| Dynamic ComponentSettings catalog/add/save with resource normalization | OpenTAP settings components vary by loaded plugins; generic contract supports arbitrary parameters/resources/list items; unknown resource values rejected and rolled back |
| Optional Test Library plugin/package with runtime target selection | Platform can start and author plans without a specific library; test code and CDPT integration DLLs are deployed per runtime so net8/net48 match; missing step types surface as plan issues rather than startup failures |
| Controlled Save As and extension handling | Preserves original file on Save As and removes ambiguous names; New/Open require explicit extension while Save/Save As may omit it |
| NLog file targets rewritten after staging | Published binaries live under `output/backend`, while runtime logs belong under `output/runtime/logs`; rewriting at build keeps source configs and runtime layout consistent |

## 9. Risks and operational limits

| Risk | Impact | Current mitigation / gap |
|---|---|---|
| OpenTAP/test-library crash or hang in Runner | Run fails/terminates | Separate process; terminal event finalization; abort timeout; inactivity timeout; no automatic retry |
| API process restart | Execution sessions, runs, results, logs, DUT lookup tickets and leases lost; authoring sessions/loaded plan lost | Durable TapPlans/settings/accounts; frontend recovers pending start with same idempotency key only within the same API process; operators must restart a run |
| SignalR disconnect | Live push interrupted | Automatic reconnect, polling fallbacks, snapshot/log/result query endpoints |
| Runtime/library mismatch (net8 vs net48 / .NET Framework target) | Runner start or step loading errors | Build stages OpenTap and DUT DLLs per runner; explicit runtime selection and error messages; operators must install matching test library and .NET Framework 4.8 |
| Shared filesystem and config race (multiple API instances or stations sharing TAP_PATH) | Last-writer-wins on plans/settings/artifacts | Single-station assumption; no cross-instance locking or distributed idempotency (documented limitation) |
| Run/log memory growth in API | Memory pressure on long sessions | Events/logs in memory, removed with session; logs virtualized in UI; no automatic cap per session (known limitation) |
| Artifact cleanup deletes only top-level older directories | Unpredicted retention with nested content | Retention by last-write age at directory level; test logs are not auto-cleaned |
| ResultDisplay misconfiguration | Startup or runner failure with clear message | Loader validates default mode and rule names/sources and raises explicit errors; defaults are `standard-measurement` |
| LocalTrusted exposure beyond loopback | Unauthorized local control | Accepted only for loopback requests; network deployments must use RemoteAuthenticated + proxy TLS |
| Authoring role granularity | Any valid account can author | No role enforcement in current controllers (documented limitation) |
| npm/dotnet/NuGet network dependency | Build failures offline | Requires package access or pre-populated caches; no offline bundle |

## 10. Observability and verification

- **Health:** both APIs expose `/health` (liveness only, no dependency checks). `run.ps1` polls the started services' `/health` for up to 40 s.
- **Logs:** NLog files per API and runner as in §4.9, per-run test logs, in-memory streamed run logs, and process stdout/stderr files written by `run.ps1`. No metrics/tracing exporter is built in.
- **State inspection:** session/run status, snapshot, results and logs via API; SignalR sequence numbers show gaps/dropped batches; runner process existence and log files show crashes.
- **Automated verification:** `script/verify.ps1` restores/builds Release, runs backend tests (`CDPT.Backend.sln`, 246 tests per README), frontend type-check/unit tests (123) and production build, then starts the built stack with an isolated runtime directory, polls health, exercises runner protocol (execution run reached Completed with results/logs; authoring settings overview contained `Components`, `BenchSettings`/`BenchProfiles`, `ResultDisplay`, plan edits preserved, debug run reached Completed, listener settings visible), runs the Playwright operator workflow, and checks the generated runtime log directories; `-NoInstall` avoids package installs.
- **Manual checks:** sign-in/access mode, runner runtime change, DUT lookup + start + stop, results/table presentation, repeat preference, Bench profile and dynamic settings edit via Authoring, optional test-library load, net48 runner run, NLog/artifact/test-log locations.

## 11. Constraints and implementation boundaries

| Topic | Current behaviour |
|---|---|
| Execution runner process model | Execution starts one fresh Runner process per run and destroys it after the terminal state; Authoring keeps one long-lived Runner per authoring session; each API also owns a control Runner |
| Result tables/columns | Runner publishes generic tables and typed `schemaVersion=2.0` snapshots; `Runner:ResultDisplay` rules select and title columns; `ResultDisplayDefaults` supplies initial headers; the UI renders generically and keeps legacy row fallback only for compatibility |
| Repeat preference | Browser-local `showLastCycleOnly` in localStorage; presentation only, with no backend field or shared setting |
| Component settings | Dynamic catalog from loaded types (including settings-file-less types), generic parameter/resource/list-item contract, resource normalization and rollback; available-component creation via Authoring |
| Test library | Optional OpenTAP plugin/package under `TAP_PATH/Packages/CDPT` (or Dependencies); platform builds and starts without it; missing step types are plan issues |
| Accounts location | Runtime bridge creates `output/runtime/appsettings.Local.json` and uses `output/runtime/data/users.bin`; no default credentials |
| Runtimes | net8/net48 runners staged and selected by `Runner:Runtime` / `AuthoringRunner:Runtime`; OpenTap and DUT DLLs staged per runtime; net48 requires .NET Framework 4.8 |
| Auth configuration | `Auth:JwtKey` is not in repository `appsettings.json`; supplied by generated runtime Local config or `Auth__JwtKey` env; startup fails for missing/weak key. Both APIs share key, issuer `CDPT` and account DB, but validate distinct audiences (`cdpt-authoring` / `cdpt-execution`) via `CDPT.Auth`; tokens are not interchangeable between APIs |
| Plan path handling | The UI accepts top-level file names only, with controlled Save As (no overwrite and a different name) and extension rules; API and Runner both enforce the path guard |
| Input/Output binding | CDPT selector supports two input kinds, a single source per input and one output consumed by many; bindings persist in the plan; type/self/ordering validation is enforced |
| Authoring roles | Authoring controllers require a valid JWT only (role not enforced); Execution access uses authentication/local-trust policy |
| Pause in Execution | No-op for execution runs; pause/resume/step/jump are available only in Authoring Debug |
| DUT information source | Provider-based `DutInfo:Provider` with built-in `OperatorInput` and optional `Http` adapter plus injected custom providers; TTL single-use lookup; validated immutable snapshot is consumed through the read-only SDK |
| Deployment topology | Repository-local `output/backend`, `output/frontend`, `output/runtime`, `output/nuget`; frontend Node server on :5173; APIs on :5215/:5225; `-Mode` controls which processes start |

Other current limitations: no persistence of run history across API restarts; no cross-instance idempotency/distributed lock; no run queue (one active run per session); pause unsupported in Execution; no built-in TLS (reverse proxy expected); no metrics/tracing; authoring JWT role granularity; net48 runner cannot run on non-Windows; test logs and runner/API logs rely on NLog rotation (2 MB × 10 files) with no external archiving; result/table display only changes presentation, not measurement semantics.

## 12. Configuration model and DUT message contracts

### 12.1 Three configuration loading models

| Host | Inputs | Validation / failure boundary |
|---|---|---|
| Authoring API, Execution API | Standard ASP.NET Core appsettings variants, environment variables, command line, then optional API-local `appsettings.Local.json`. `OpenTapPaths` sets process TAP_PATH/CDPT_PATH early | Invalid `Execution:AccessMode`, absent/short JWT key, LocalTrusted non-loopback endpoint/CORS fail at startup. An unknown `Execution:DutInfo:Provider` still starts; lookup returns 503. A bad ProductCodePattern regex throws when the catalog is first constructed |
| Runner Host | CLI arguments plus manual reads of only `Runner:ResultDisplay` and `Runner:RunContext:AuthoringDebug` from its own `appsettings.json` | Malformed JSON/rules fail Runner start (stderr `Runner options error`, usually exit 2). API configuration cannot replace Runner files. Invalid `Engine` is reported when a Runner is launched; there is no engine fallback |
| Frontend Node server and Vite build | Environment variables for the packaged Node server/build; browser preferences for UI | Missing server/build variables use defaults; unknown VITE_APP_MODE becomes multi. Frontend proxy returns 502 when its API is unreachable. Detailed in the frontend architecture |

JSON/env changes affect new processes; env overrides JSON. The launcher's generated runtime JSON is only a bridge for the fields it explicitly exports as child environment variables. Generated secrets/paths are deployment data, never template defaults.

### 12.2 DUT lookup — request and response

`POST /api/v1/dut-info/lookups` requires the Execution operator policy (remote Admin/ExecutionOperator or LocalTrusted capability). Tickets are global in-memory capabilities, not operator-owned durable resources.

Request, `Content-Type: application/json`:

```json
{ "serialNumber": "SN-001", "productCode": "DEMO-1000" }
```

Both fields are `string | null`; values are trimmed then required nonempty and at most 256 UTF-16 characters. Invalid queries return 400 `dut_query_invalid`: `SerialNumber and ProductCode are required.` or `SerialNumber and ProductCode must be at most 256 characters.` Malformed JSON/types are framework 400; wrong content type is 415.

Success is HTTP 200 (not 201):

```json
{
  "lookupId": "00000000-0000-0000-0000-000000000000",
  "expiresAt": "2026-12-31T12:05:00+00:00",
  "snapshot": {
    "schemaVersion": "1.0",
    "snapshotId": "provider-record-or-guid",
    "serialNumber": "SN-001",
    "productCode": "DEMO-1000",
    "source": "OperatorInput",
    "upstreamRevision": null,
    "retrievedAt": "2026-12-31T12:00:00+00:00",
    "attributes": {}
  }
}
```

The framework generates lookupId; `expiresAt = lookup completion + clamp(LookupTtlSeconds, 1, 86400)`, default 300s, absolute non-sliding expiry. Every POST creates a new ticket; tickets live only in the API process and disappear on restart. There is no public GET ticket endpoint. OperatorInput echoes the trimmed identity, uses source OperatorInput, a fresh GUID/current UTC, upstreamRevision null and empty attributes, with no external I/O.

Error envelope is `{ "error": "<message>", "code": "<code>" }`:

| HTTP / code | Condition |
|---|---|
| 400 `dut_query_invalid` | Missing/blank/over-256-character identity after trim |
| 503 `dut_provider_unavailable` | Unregistered provider: `The configured DUT information provider '<name>' is not available.`; provider ordinary exception/internal timeout: `DUT information lookup failed: <message>`. Http: connection/TLS failure, timeout, non-2xx including3xx redirect. Messages do not echo upstream body. Caller cancellation propagates |
| 502 `dut_provider_invalid_response` | Null attributes/missing attributes or SN/product not ordinal echo. Http additionally rejects malformed JSON, response >1 MiB, wrong schemaVersion, blank snapshotId/source, missing/default retrievedAt, attributes not an object; upstream body is not disclosed |

The provider factory resolves the first DI-registered provider whose Name matches trimmed/case-insensitive config. Built-ins are `OperatorInput` and `Http`; additional providers are injected at the API composition root, not reflectively loaded from files. Restart API after changing provider/config.

#### 12.2.1 Built-in HTTP adapter: MES message contract and configuration

With `Execution:DutInfo:Provider="Http"`, the Execution API calls the configured MES/WebAPI as a client. The browser still uses only `POST /api/v1/dut-info/lookups`; upstream address and credentials are not exposed. Example configuration:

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

`BaseUrl` is required when Provider=Http: an absolute `http://` or `https://` URL, optional path prefix allowed, credentials/query/fragment rejected. `LookupPath` defaults to `/api/v1/dut-info/lookups`, must start `/`, and cannot contain query/fragment/backslash. `TimeoutSeconds` defaults5 and accepts integers1–120; it is one upstream HTTP attempt only, separate from ticket `LookupTtlSeconds`. Invalid Http settings fail options validation at API startup; there is no fallback to OperatorInput. Use HTTP only on a trusted internal network; HTTPS is appropriate across networks/production.

Upstream request: `POST {BaseUrl}{LookupPath}`, `Content-Type: application/json`, body exactly the query fields:

```json
{ "serialNumber": "SN-001", "productCode": "DEMO-1000" }
```

Upstream success: any HTTP2xx JSON containing `snapshot` (response max1MiB):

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

Required snapshot fields: schemaVersion exact `"1.0"`, nonblank snapshotId/source, serialNumber/productCode exact ordinal echo, parseable non-default retrievedAt; upstreamRevision may be omitted/null/string; attributes must be an object (empty allowed, null/array/scalar rejected). `Http` consumes only `snapshot`; any upstream lookupId/expiresAt is ignored. CDPT validates then issues its own `{lookupId,expiresAt,snapshot}` ticket using LookupTtlSeconds and preserves upstream source/snapshotId/revision/timestamp/attributes. The adapter does no retry/polling/redirect following and sends no upstream auth header; use a controlled HTTPS gateway or register a custom provider for auth/mTLS/signing/complex protocols. Upstream 3xx/non2xx/transport/timeout →503 `dut_provider_unavailable`; malformed/oversized/schema-invalid response →502 `dut_provider_invalid_response`; caller cancellation propagates. It never modifies DUT/Bench/ComponentSettings or business verdicts.

### 12.3 Starting a run and consuming a ticket

`POST /api/v1/sessions/{sessionId}/runs` is an idempotent create-Run command. Minimal usual body from the SPA:

```json
{ "dutLookupId": "00000000-0000-0000-0000-000000000000" }
```

Server-supported camelCase fields: required valid GUID `dutLookupId`; optional `serialNumber`, `productCode` must ordinal-match the ticket snapshot when nonblank, otherwise 400 `dut_context_mismatch`; normalized identity always comes from snapshot. Optional strings `lotNo`, `stationType`, `testerId`, `comment` trim; `productRevision`, `workOrderNo`, `swVersion`, `slotId` default `N/A`; `showLogs` default true; `logLevel` default Information; optional `idempotencyKey` trims, blank becomes null, case-sensitive. Unknown fields are ignored. The SPA sends lookupId, serialNumber, productCode, showLogs, logLevel, idempotencyKey.

Binding semantics:

1. Authorize session access and operator role. Missing DUT lookup id is 400 `dut_lookup_required`.
2. Missing/expired/consumed tickets return 404 `dut_lookup_not_found`, 410 `dut_lookup_expired`, 409 `dut_lookup_consumed`; identity mismatch is 400 `dut_context_mismatch`.
3. Normalize payload with ticket identity and compute SHA-256 fingerprint over normalized launch fields (not the key, not TTL). Same session + key + fingerprint replays the original Run (including terminal state); same key/different payload is 409 `idempotency_conflict`. Idempotency lives in memory per session.
4. Atomically reserve a Run slot: active Run yields 409 `session_busy` (after idempotent replay check), selection version changes 409 `session_selection_changed`, non-ready session 409 `session_not_ready`.
5. On successful reservation, bind the ticket once. Bound snapshot strips attributes/upstreamRevision from launch transport to identity only; full attributes/snapshot remain on the Run for report metadata and read-only SDK. Successful binding consumes it; validation/readiness errors before reservation do not consume a still-valid ticket. A post-reservation launch failure still returns HTTP 200 with Run state Failed and the ticket is consumed.

Success is HTTP 200:

```json
{ "runId": "…", "state": "Running", "startedAt": "2026-12-31T12:00:01+00:00" }
```

State can be `starting`, `Running`, or immediately `Failed`. Clients reconcile through snapshot/status or Hub events; they must not infer Run absence from a lost POST response. HTTP cancellation after the server accepted the Run does not stop it or release the ticket. After ticket TTL expiry the same idempotency key gets 410; fetch a new ticket and use a new key. Tickets are bearer capabilities not scoped to a particular operator; any authorized caller with session access can bind one. Protect them accordingly.

### 12.4 Provider extension and Authoring Debug snapshot

`IDutInfoProvider` supplies lookup data only: `string Name { get; }` and `Task<DutContextSnapshot> LookupAsync(DutInfoQuery query, CancellationToken cancellationToken)`. It does not allocate TTL/tickets. A provider returns schemaVersion `"1.0"`, nonblank snapshotId/source, valid retrievedAt, non-null attributes and echoes SN/product ordinally; upstreamRevision optional. Custom provider ordinary exceptions become 503; caller cancellation propagates. The built-in Http adapter uses IHttpClientFactory and dedicated Http options for timeout/bounded response/strict snapshot validation. No generic rate limiter/poller is provided, and the SDK does no network I/O itself.

Authoring Debug's optional `Runner:RunContext:AuthoringDebug.UseConfiguredContext=true` uses the same snapshot shape from Runner appsettings. Required: exact schemaVersion `"1.0"`, nonblank snapshotId/serialNumber/productCode/source, parseable ISO-8601 retrievedAt, attributes JSON object; upstreamRevision string or null. Property names are case-insensitive. Errors are `Authoring debug DUT context is invalid: ...`; when Use=false, Context is not parsed. Execution can only bind via lookup ticket; Debug can only use its explicit configured snapshot.

### 12.5 Result projection boundary

`Runner:ResultDisplay` selects presentation columns only. An exact native table-name rule wins; otherwise a standard measurement table uses reserved StandardMeasurement; otherwise Default applies. Default accepts only standard-measurement/all. Explicit rules can select/reorder/retitle any raw source; missing columns warn and skip; if none match, show all raw columns. Original source columns/rows, semantic measurements and verdicts remain intact in the v2 result event. Hiding a Verdict column never changes verdict computation. The control Runner reads the file at startup; each Execution Runner reads on spawn. Restart the relevant API/Runner after changing rules. See the operator manual for complete recipes and fallback validation.
