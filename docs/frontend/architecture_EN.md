# CDPT Frontend — Architecture

**Product:** CDPT — Common Development & Production Test Platform  
**Version:** v0.0.1-alpha.1  
**Date:** 2026-12-31  
**Scope:** `CDPT.Frontend` (Vue 3 SPA plus its Node production server) and how it interacts with the Authoring and Execution APIs.

This document describes the frontend as implemented in the current source tree. It uses the C4 model to organize the current context, container, component and decision views; every statement is grounded in the codebase and operating configuration.

## 1. Purpose and context

The frontend is a single-page application with two user-facing modes built from one codebase:

- **Execution** — the operator surface: sign in (or local-trust capability), select a Bench profile, look up DUT information, find a TapPlan for a product code, start/stop runs, and watch progress, step results, measurements and logs stream in.
- **Development** — the engineer surface: sign in, author TapPlans (Steps, annotations, parameters, Input/Output bindings), manage dynamic ComponentSettings and Bench profiles, and drive an OpenTAP debug session.

```text
                 +-----------------------------+
  Operator  ---> |  CDPT SPA (Execution)       | ---> /execution-api ---> Execution API ---> Runner (OpenTAP)
                 |  Vue 3 + Vuetify + Pinia    |           |  SignalR hubs, REST, polling
  Engineer  ---> |  CDPT SPA (Development)     | ---> /authoring-api ---> Authoring API ---> Runner/OpenTAP plugins
                 +-----------------------------+
                        |  localStorage / sessionStorage / Web Locks / WebSocket
```

C4 Level 1 (system context) actors and external systems:

| Element | Relationship |
|---|---|
| Operator | Uses Execution mode to run tests and read progress, verdicts, measurements, logs |
| Authoring engineer | Uses Development mode to edit TapPlans, settings, profiles, debug |
| Execution API | Owns operator sessions, run orchestration, DUT lookups, profiles/settings catalog, realtime streams |
| Authoring API | Owns authoring sessions, TapPlan CRUD/validation, annotation writes, settings/profiles/components, auth, debug control |
| OpenTAP + Runner | Indirect: reached only through the APIs; the SPA never talks to runners or OpenTAP directly |
| CDPT accounts (`users.bin`) | Indirect: sign-in for both modes issues JWTs from the shared account store |

## 2. Container view

| Container | Technology | Responsibility |
|---|---|---|
| Browser SPA | Vue 3.5, Vuetify 3.7, Pinia 2, Vue Router 4, vue-i18n 11, TypeScript 5.7, Vite 6 build, @microsoft/signalr 9, pino 9 | Rendering, interaction, client state, streaming subscriptions and HTTP calls |
| Same-origin proxy | `server/cdptServer.mjs` (dependency-free Node, production) or Vite dev server proxy (development) | Serves `output/frontend`; forwards `/execution-api/*` and `/authoring-api/*` (REST + WebSocket) to the two APIs; SPA fallback |
| Authoring API | ASP.NET Core 8 | Authoring domain, JWT issuing, TapPlan and setting persistence via OpenTAP runner |
| Execution API | ASP.NET Core 8 | Execution sessions, runner lifecycle, DUT lookup tickets, streams |
| Browser storage | localStorage, sessionStorage, Web Locks | Preferences, per-tab credentials and recovery state, cross-tab exclusion |

The frontend build output is `output/frontend` under the repository root containing the compiled SPA and `server/cdptServer.mjs`. `vite.config.ts` defines `__APP_VERSION__` from `package.json` (injected as `CDPT_GIT_COMMIT` or short `git rev-parse` output) and dev-server proxies: `/execution-api` → `CDPT_EXECUTION_API` or `http://127.0.0.1:5215`, `/authoring-api` → `CDPT_AUTHORING_API` or `http://127.0.0.1:5225`, WebSocket enabled, prefix stripped.

The production proxy (`server/cdptServer.mjs`): host `CDPT_FRONTEND_HOST` (default `127.0.0.1`), port `CDPT_FRONTEND_PORT` (default `5173`); GET/HEAD `/health` → `{status:"ok",service:"cdpt-frontend"}`; path-prefix proxy for both API prefixes including WebSocket upgrades; upstream failure → `502 {"error":"CDPT backend is unavailable."}`; non-GET/HEAD, non-proxy → 405; static serving with `/` → `/index.html`, path-traversal guard (403), missing files → SPA fallback, `index.html` no-cache, other assets long-lived immutable; graceful SIGINT/SIGTERM shutdown.

## 3. Build-time configuration and modes

`src/config.ts` freezes configuration from `VITE_*` variables at build time (runtime env variables of the proxy are separate):

| Setting | Source / default | Effect |
|---|---|---|
| App mode | `VITE_APP_MODE` (trimmed, lowercased) ∈ `multi` \| `production` \| `development`; otherwise `multi` | Enables Execution and/or Development; `defaultRoute` = `/execution` if Execution enabled else `/development` |
| Execution/Development enabled | `executionEnabled = multi \|\| production`; `developmentEnabled = multi \|\| development` | Route guard redirects a disabled route to the enabled default route; Mode switch hidden when only one is enabled |
| API base URLs | `VITE_EXECUTION_API_BASE_URL` / `VITE_AUTHORING_API_BASE_URL`, trimmed; default `/execution-api` and `/authoring-api` | Prefix for all API/hub URLs; empty → same-origin proxy path |
| Connection attempts / retry delay | fixed `3` attempts, `800 ms` | Startup connection retry budget for the Execution backend |
| Debug logging | `appMode !== 'production'` | Verbose client logging flag |

`build.ps1 -Mode` sets `VITE_APP_MODE` before building the SPA. API base URLs, the mode and notification durations (`VITE_NOTIFICATION_INFO_DURATION_MS` default 2000; warning/error default 10000) are baked into the bundle; there is no runtime endpoint/mode configuration in the UI. `/tapplan-editor` is a client redirect to `/development`; `TapPlanEditorView.vue` is a hardcoded legacy placeholder not routed to any working feature.

## 4. Source module map

| Area | Files | Responsibilities |
|---|---|---|
| Shell | `main.ts`, `App.vue`, `router/index.ts`, `plugins/vuetify.ts`, `i18n.ts`, `notifications.ts`, `locales/{en,zh-CN}.ts`, `stores/appearance.ts` | App bootstrap, Pinia/router/Vuetify/i18n registration, v-app layout with footer version/build, notification host and theme watch, localized labels |
| Execution view | `views/ExecutionView.vue`, `components/StartRunDialog.vue`, `ResultTableView.vue`, `VirtualLogList.vue`, `PreferencesDialog.vue` | Operator page, run controls, start dialog, generic result/metrics tables, virtualized log list, preferences |
| Authoring view | `views/DevelopmentView.vue`, `components/AnnotationEditor.vue`, `annotationsRegistry.ts`, `AnnotationTextField.vue`, `AnnotationValueEditor.vue`, `MultiAnnotationDialog.vue`, `CollectionEditorDialog.vue`, `CollectionField.vue`, `ParameterEditor.vue`, `ParameterManagerDialog.vue`, `ParameterCreateDialog.vue`, `InputOutputPanel.vue`, `InputReferenceEditor.vue`, `OutputPickerDialog.vue`, `FilePickerDialog.vue`, `ServerFilePathField.vue`, `PageHeader.vue` | Plan tree/editing, annotation and parameter forms, I/O bindings, file selection, page header |
| Settings | `components/ComponentSettingsDialog.vue`, `ComponentSettingsManager.vue`, `stores/settings.ts`, `utils/settingsPreferences.ts`, `utils/settingParameters.ts`, `services/componentSettingsGateway.ts` | Preferences persistence and normalization, generic dynamic ComponentSettings editing via either API surface |
| Execution state | `stores/execution.ts`, `types/execution.ts`, `utils/executionResultLedger.ts`, `executionResultPresentation.ts`, `executionRunProjection.ts`, `executionPersistence.ts`, `executionStartup.ts`, `dutInfo.ts`, `duration.ts` | Run/session state machine, result ledger, presentation and verdict projection, per-tab recovery, DUT validation, formatting |
| Authoring state/utils | `types/authoring.ts`, `types/backend.ts`, `types/settings.ts`, `utils/benchProfileSwitch.ts`, `componentSettings.ts`, `planIssueBanner.ts`, `planSave.ts`, `stepApply.ts`, `annotationWrites.ts`, `annotationTree.ts`, `debugEventPoller.ts`, `debugStepPointer.ts` | Authoring guards, annotation write ordering, plan save/apply flows, debug polling |
| Services | `services/cdptApi.ts`, `authoringApi.ts`, `executionAuth.ts`, `executionLease.ts`, `executionOwnership.ts`, `executionRealtime.ts`, `executionErrors.ts` | REST clients, JWT/token handling, lease and ownership, SignalR connections, error classification |
| Diagnostics | `logging/index.ts`, `logging/http.ts`, `logging/logStore.ts`, `notifications.ts` | pino-based client logging, HTTP request logging helpers, in-app log store, snackbar/toast notification durations |

## 5. Component architecture

### 5.1 Shell, routing, appearance

- `main.ts` creates the Vue app, installs Pinia, router, Vuetify, i18n, mounts `App.vue`.
- Routes: `/` → `defaultRoute`; `/execution` → lazy `ExecutionView`; `/development` → lazy `DevelopmentView`; `/tapplan-editor` → redirect `/development`. A global guard redirects to the enabled mode when a route is disabled.
- `App.vue`: `v-app` with `router-view`, footer brand and version/build string; `NotificationHost`; watches the appearance store and applies the selected theme to Vuetify.
- Preferences dialog: language (`i18n`), theme (`stores/appearance.ts`: `cdpt-blue`, `industrial`, `fresh`, `orange`), run-log/repeat-display switches and log level (`stores/settings.ts`).

### 5.2 Settings store and browser preferences

- `stores/settings.ts` (Pinia `settings`): state is loaded from and written to `localStorage["cdpt.frontend.settings.v2"]`; deep watch persists every change; a persistence failure surfaces `Browser settings could not be saved.`; computed `defaultProfileId`; `updateSettings(patch)` merges; `setDefaultProfile(id?)`.
- `utils/settingsPreferences.ts`: `defaultRuntimeSettings = { showLogs: true, showLastCycleOnly: false, logLevel: "Information", defaultProfileId: undefined }`; `normalizeRuntimeSettings` accepts a boolean `showLastCycleOnly`, otherwise maps legacy `lastCycleResult === true`; `showLogs` defaults to `true`; invalid log level falls back to default; `defaultProfileId` kept only when a string. Unknown fields are dropped.
- `utils/settingParameters.ts`: `updateSettingParameter(parameters, name, value)` keeps resource annotations in sync (`resourceName` updated alongside `value` for `typeName === "resource"`), matching what the runner reads.

### 5.3 Dynamic ComponentSettings

Component settings are not a fixed list of checkboxes. The backend exposes loaded ComponentSettings types with generic parameter/resource descriptors:

| Piece | Behaviour |
|---|---|
| `types/settings.ts` contracts | `SettingParameterDto` (`name`, `displayName`, `typeName`, `value`, `group`, `description`, `readOnly`, `options`, optional `resourceTypeName`, `resourceName`, `resourceCandidates`), `SettingResourceDto` (`name`, `typeName`, `displayName`, `parameters`, `enabled`, `diagnostics?`), `ComponentSettingSummaryDto` (`typeName`, `displayName`, `groupName`, `isProfile`, `isList`), `ComponentSettingDto` (above + `parameters`, `items`, `diagnostics?`, `itemTypes?`, `filePath?`), `BenchProfileDto`, `SettingsOverviewDto` |
| `services/componentSettingsGateway.ts` | `ComponentSettingsGateway { list(), get(typeName), save(typeName, {parameters, items}) }`; `create('authoring')` uses `authoringApi.getComponents/getComponent/saveComponent`; `create('execution')` uses the execution API client. Same generic contract from both API surfaces |
| `utils/componentSettings.ts` | Helpers to derive editor fields/resources from the generic descriptors (grouping, resource kinds, list/item handling) |
| `ComponentSettingsManager.vue` / `ComponentSettingsDialog.vue` | Lists components from the gateway; opens a generic editor rendered from descriptors (parameters, resource selects, list items); "available" (loaded DLL types without a Settings XML file) can be added on the authoring side; warns when required resource parameters are unset; save via gateway |
| Hosts | Execution Settings dialog (execution API, locked while a run is active); Development (authoring API). Execution `GET /api/v1/settings` and Authoring `GET /api/v1/settings` supply overview/profile/component/ResultDisplayDefaults |

No component-specific UI code or hardcoded component names remain in the SPA.

### 5.4 Execution store (`stores/execution.ts`)

The pinia `execution` store is the single owner of operator state. Key state groups:

| Group | State (refs) | Notes |
|---|---|---|
| Connection/access | `backendConnection` (`unchecked`/`checking`/`connected`/`disconnected`), `connectionError`, `accessMode` (`unknown`/`LocalTrusted`/`RemoteAuthenticated`), `authenticated`, `authUsername`, `authPassword`, `authError`, `authBusy`, `restoring` | Auth state is transient; password is cleared after login |
| Session ownership | `sessionId`, `ownerToken` (not shown in UI/logs; stored only in `sessionStorage`), `locked`, `busy`, `running` | `ownerToken` never sent in URLs; used for lease claim and LocalTrusted capability header setup |
| Catalog/selection | `profiles`, `plans`, `selectedProfileId`, `selectedPlanId`, `pendingStart`, `runtimeRun`, `dutSnapshot` | `pendingStart` and `runtimeRun` are mutually exclusive start intent vs active run |
| Run presentation | `runState`, `currentRunId`, `summary`, `testItems`, `stepRuns`, `resultTables` (ledger), `defaultResultDisplay`, `legacyResultRows` (only for events lacking v2 snapshots), `logs`, `completedTestCases`, `totalTestCases`, `currentStepId`, `startedAt`, `endedAt`, `authoritativeRunDurationMs`, `finalVerdict`, `lastError`, `startupError`, `lastSequence`, `lastControlSequence`, `lastResultSequence` | `stepResults` is computed from result tables/legacy rows; `filteredLogs` filters by the settings log level; `testProgressPercent`, `activeStep`, `stateLabel`, `startupStatus` are derived |
| Timers/realtime | lease and three realtime connections, 1 s elapsed timer, status-poll timer, sequence counters | Stopped on terminal state and session teardown |

Key actions: `connect` (retry connection up to 3 attempts, read access mode, restore/sign in, restore persisted session, create session if needed, connect lease/realtime, load profiles, resume persisted execution); `login`/`logout`; `ensureSession` (create session, require owner token, acquire Web Lock and delete duplicate session on failure); `connectLease`; `connectRealtime`; `loadProfiles`; `selectProfile` (blocked while locked; updates session and global Bench profile); `searchPlans(productCode)`; `lookupDutInfo`; `startRun`; `submitPendingStart`; `retryPendingStart`; `stopRun`; `refreshStatus`; `syncSnapshot`; `applySnapshot`; `applyLogBatch`; result/step event handlers; `handleUnauthorized`; `disconnectExecutionClients`; `releaseSession`; `persistExecutionState`.

### 5.5 REST clients and authentication

- `services/cdptApi.ts` (Execution client): `request<T>` prefixes `executionApiBaseUrl`, sets `Accept: application/json`, `X-CDPT-Local-Request: 1`, JSON content type when a body exists, `Authorization: Bearer <token>` from memory, calls `loggedFetch`, uses a 30 s timeout, maps network failures to `ExecutionApiError` with code `network` and message *Cannot reach the execution backend at …*; non-OK responses (except `/health`) map to errors with status text and parsed `code`, and a 401 with a token triggers the unauthorized handler. Endpoints: `/health` (5 s), `/api/v1/execution/access`, `/api/v1/execution/access/login`, `/api/v1/catalog/profiles`, `/api/v1/catalog/plans?productCode=`, `/api/v1/settings`, `/api/v1/settings/components[/{typeName}]`, `/api/v1/settings/bench/current`, `/api/v1/dut-info/lookups`, `/api/v1/sessions` (+ profile/plan selection, runs, abort, pause-toggle, status/snapshot/results/logs).
- `services/authoringApi.ts`: login, session create/delete, settings/bench profiles/components/resource types, file browse/validate, plans, steps, parameters, input-output, annotations, profiles, debug actions, events. Attaches the authoring token; base `authoringApiBaseUrl`.
- `services/executionAuth.ts`: `sessionStorage["cdpt.execution.access.v1"]` holding `{token, username, expiresAt}`; `storeExecutionAccess`, `restoreExecutionAccess` (rejects tokens expiring within 5 s and clears them), `clearExecutionAccess`, `setLocalExecutionAccessToken` (memory only, for LocalTrusted), `getExecutionAccessToken`, unauthorized-handler registration. Tokens are never put in localStorage or in URLs.
- `services/executionErrors.ts`: classifies errors (e.g. 404 session loss, transient/network retryable start failures) used by the store's start/retry and unauthorized logic.

### 5.6 Lease, ownership and realtime

- `services/executionLease.ts`: one SignalR connection to `<base>/hubs/execution` with `accessTokenFactory` and automatic reconnect. `ClaimLease(sessionId, ownerToken)` returns `{accepted, reason?, generation, gracePeriodSeconds, serverTime}`; rejection surfaces *Execution page ownership was rejected ({reason})…*. Reconnect re-claims. Disconnect drops the connection (grace period server-side).
- `services/executionOwnership.ts`: cross-tab exclusion with the Web Locks API: `navigator.locks.request("cdpt.execution.session." + sessionId, {ifAvailable: true})`. The lock is intentionally held for the page lifetime (browser releases it when the tab dies while the API applies its shorter grace); it is released only on explicit discard. A duplicate tab gets `false`, the store deletes its newly created session and throws.
- `services/executionRealtime.ts`: three SignalR connections — Control (`/hubs/execution/events`), Results (`/hubs/execution/results`), Logs (`/hubs/execution/logs`) — each with the token factory, `X-CDPT-Local-Request: 1` header, automatic reconnect; on connected/reconnected it invokes `JoinSession(sessionId)` and `JoinRun(runId)` if a run is joined. Incoming frames: `ExecutionBatch` normalized to `{stream, startSequence, endSequence, events, dropped}` and single high-priority `ExecutionEvent` (RunCompleted/errors). `joinRun` best-effort; realtime is an accelerator and polling remains the fallback.

### 5.7 Result pipeline: generic display, ledger, repeated Steps

Result handling is split into pure helpers plus store ownership of refs:

```text
Runner result event ──> store ──> result ledger (resultTables keyed by resultId)
                                   │
  snapshots (v2) ──────────────────┤── columns/rows already shaped by the Runner
  legacy rows (pre-v2, fallback) ──┤
                                   ▼
                     executionResultPresentation (text, cells, verdict colors)
                                   ▼
                     ResultTableView (generic columns + rows)
```

- `utils/executionResultLedger.ts`: additive result snapshot ledger; v2 snapshots keep stable `resultId`s, display columns and typed cells; legacy v1 rows are converted for backward compatibility; retirement of v2 StepRuns for last-cycle mode; memory is bounded by pruning old cycles when the preference is on. `pruneRepeatedStep(stepId, ...)` removes a repeated Step's prior rows (and precomputed subtree for parent repeats) only when `showLastCycleOnly` is true, and marks Step ids whose presentation was cleared so late results for old cycles cannot be re-registered.
- `utils/executionResultPresentation.ts`: pure presentation helpers (cell text, value kind formatting, verdict identification/colors, column tooltip/labels) consumed by `ResultTableView.vue`. The table renders arbitrary `ResultDisplayColumn[]` and `Record<string, ResultCell>[]`; it has no knowledge of specific test tables.
- `utils/executionRunProjection.ts`: `resolveLatestCycleVerdict` picks the verdict of the latest cycle from leaf/step results; when `showLastCycleOnly` is on and the aggregate OpenTAP verdict is `Fail`, the store substitutes the latest-cycle verdict so an earlier failed cycle does not mask the final displayed state. Display-only.
- **Initial headers**: the store's `defaultResultDisplay` comes from request `runner` settings (`overview.resultDisplay` in Execution `GET /api/v1/settings` → `ResultDisplayDefaultsDto {defaultMode, columns}`); before any result snapshot arrives, `ExecutionView` builds header-only columns from it. After results arrive, each snapshot's own `display` layout is rendered. Runner-side `ResultDisplay` rules (default mode, per-table Source/Title) are documented in the backend manual.
- Repeat semantics: test cases are plan leaf Steps, not StepRun executions; a repeated Step keeps the same `stepId` and its Test Item row shows the latest status; result tables are keyed per published result/StepRun and pruned by preference as above. `applySnapshot` ignores late snapshot StepRuns that last-cycle mode already pruned. The preference is browser-local only and affects presentation, not backend data.

### 5.8 DUT information and start intent

- `utils/dutInfo.ts`: `SUPPORTED_DUT_SCHEMA_VERSION = "1.0"`; `parseDutContextSnapshot` validates required non-empty strings (`schemaVersion`, `snapshotId`, `serialNumber`, `productCode`, `source`), `retrievedAt`, `upstreamRevision` (string or null, blank → null), `attributes` object (default `{}`), rejects unknown schema versions and identity mismatch against the requested serial number/product code; `parseDutInfoLookupResponse` validates `{lookupId, expiresAt, snapshot}`; `formatDutAttribute` renders generic attribute values; `buildStartRunPayload(lookup, {showLogs, logLevel}, idempotencyKey)` produces `{dutLookupId, serialNumber, productCode, showLogs, logLevel, idempotencyKey}`. Only the documented contract fields are sent.
- `stores/execution.ts` `startRun(input)`: validates profile/plan/lookup, builds the display and request with a fresh idempotency key, resets presentation, stores `pendingStart` with the snapshot, persists it, then `submitPendingStart()`: ensures the session, connects lease/realtime, selects profile and plan on the session (persisting `selectionReady` before the start call to guarantee idempotent retries), calls `startRun`. Transient failures keep `pendingStart` and the same key for `Retry`; non-transient 4xx failures clear it; 404 session loss disconnects and releases ownership. On acceptance the pending intent becomes `runtimeRun` with run id, and realtime joins the run, with immediate snapshot/status sync.
- `utils/executionPersistence.ts` defines the sessionStorage recovery schema (`version: 1`) and validation invariants (pending-start XOR run; snapshot identity matches display). Only identifiers/intents/snapshots are stored — never run status, results or logs (those are re-fetched).
- `utils/executionStartup.ts` holds shared startup/restore guards used by the store.

### 5.9 Authoring utilities

| File | Responsibility |
|---|---|
| `utils/benchProfileSwitch.ts` | Guards bench-profile switching: requires no open plan, no active debug and no in-flight switch/save; coordinates closing a plan, switching the session profile then the global Bench profile, rollback on failure |
| `utils/componentSettings.ts` | Dynamic component-settings field/resource derivation |
| `utils/planIssueBanner.ts` | Dismissal state keyed by the issue signature (plan, step, resource parameter, message); a new/changed issue or reopened plan re-shows the banner |
| `utils/planSave.ts` | `planSave` success/failure orchestration; validation errors block save; auxiliary refresh failures do not undo a successful save |
| `utils/stepApply.ts` | Apply-Step preconditions: unresolved errors, in-flight annotation writes, debug pausing state; refreshes the plan only on success |
| `utils/annotationWrites.ts` | Tracker keyed by originating Step + full annotation path with pending/error status; serial queue; stale responses cannot overwrite newer state; a failed write restores the pre-write value and surfaces the error |
| `utils/annotationTree.ts`, `utils/debugStepPointer.ts` | Annotation path/tree helpers; resolving the paused/current debug Step |
| `utils/debugEventPoller.ts` | Serialized debug-event polling with generation/session guards, sequence ordering, terminal stop and one-time error reporting |
| `utils/settingsPreferences.ts`, `utils/settingParameters.ts` | See §5.2 |

### 5.10 Views and dialogs

- `ExecutionView.vue`: the operator workspace — auth card, header/state strip, run controls, start dialog, run summary, Test Items, Measurements and Run Log with collapsible/autoscroll list; Execution settings modal.
- `Devlopment view` (`DevelopmentView.vue`): the authoring workspace — login, plan toolbar, plan tree, annotation/parameter editors, Parameters dialog, Input/Output panel, Component Settings manager, Bench profiles, Debug tab with controls and poller, Measurements/Logs.
- Dialogs/components in §4 handle the Start Run flow (DUT lookup + preview + plan search + selection), file selection, output picker/input references, parameter creation, multi-annotation editing, collection editing, preferences, notifications.

## 6. Key flows

### 6.1 Boot, access and session restore

1. `ExecutionView` mounts and calls `execution.connect()`.
2. `checkConnection` retries (3 × 800 ms); failure sets a user-visible connection error and stops.
3. `GET /api/v1/execution/access` → `{mode, requiresLogin}` mapped to `accessMode`. Remote mode: restore a non-expired sessionStorage token or show the sign-in card. Local mode: mark authenticated, clear any stale token, seed the memory capability from persisted state if present.
4. `restorePersistedSession` validates the sessionStorage state, reclaims the Web Lock and lease, and either resumes the active run via snapshot/join or re-submits a pending start with the same idempotency key.
5. `ensureSession` creates a session if none; a rejected Web Lock deletes the just-created duplicate session and throws.
6. Lease and realtime connections are established (realtime best-effort); `loadProfiles` pulls profiles, current profile and settings overview; `defaultResultDisplay` is stored; the selected profile follows the persisted/default/backend-current precedence.
7. If restoring a run, the store calls the snapshot endpoint, applies state/steps/logs/result sequences, then relies on streams with polling fallback.

### 6.2 Start-test flow

```text
Operator: SN + ProductCode ──> POST /dut-info/lookups ──> {lookupId, expiresAt, snapshot}
        └─> searchPlans(productCode) ──> GET /catalog/plans?productCode= ──> plans[]
        └─> choose plan ──> startRun() ──> pendingStart persisted (key K)
                              ├─ session selectProfile + selectPlan (selectionReady persisted)
                              └─ POST /sessions/{id}/runs {dutLookupId, SN, PC, showLogs, logLevel, idempotencyKey:K}
                                    ├─ accepted ──> runtimeRun, join realtime, sync snapshot
                                    ├─ transient error ──> keep pendingStart(K); Retry resubmits K
                                    └─ validation/4xx error ──> clear pendingStart, show inline error
```

### 6.3 Result ingestion and repeat presentation

1. Realtime Results stream (or snapshot/results polling) delivers events in sequence; duplicates/out-of-order older events are ignored via the last-sequence counters; legacy events without a v2 snapshot become `legacyResultRows`.
2. `stepStarted`/`stepFinished`/`result` events update `stepRuns`, `testItems`, result tables and progress; each new StepRun for the same `stepId` triggers `pruneRepeatedStep` only when `showLastCycleOnly` is on, dropping prior rows/subtrees and marking retired runs.
3. Result snapshots retain the runner-provided `display` columns/rows and renderer; `ResultTableView` renders them generically with `executionResultPresentation` helpers.
4. The terminal `RunCompleted` event (or a terminal status poll/snapshot) stops timers, stores final verdict/duration and keeps the view; a failure event or timeout marks Failed/Abort per the terminal payload.

### 6.4 Lease and reconnect

| Event | Server/client behaviour |
|---|---|
| Page opens | Creates session (owner token) → acquires Web Lock → `ClaimLease(sessionId, ownerToken)` binds connection/generation |
| Duplicate tab with same state | Web Lock `ifAvailable` fails → duplicate session deleted → error shown; original unaffected |
| Connection drops (network blip) | SignalR automatic reconnect; reconnect re-claims the lease; server grace timer is cancelled on successful reclaim within `GracePeriodSeconds` |
| Tab closed / page unloaded | Lease connection closes; after grace the server marks lease expired and aborts only the active run; clients ignore callbacks from stale generations |
| Page reload | New SignalR connection reclaims lease using persisted owner token; run snapshot restores presentation |
| API restart | Old token rejected; store clears state, releases lock and creates a fresh session (local) or requires sign-in (remote) |
| Stop/Close Test Plan | Stop sends abort (run ends Terminated/Abort or is killed); Close deletes the session and clears local state |

### 6.5 Authoring: open plan, validate, annotation writes, apply, save

1. Open/new plan loads `AuthoringPlanDocument` (`steps` tree with lazy annotations, parameters, I/O links, issues/warnings).
2. Selecting a Step loads annotations; edits are queued per Step+annotation path by `annotationWrites` (serial; pending/error per path). Only the originating Step's response may merge; newer edits are never overwritten by older responses.
3. Resource annotations choose from compatible resources; invalid/missing references produce plan issues shown on the Step and in the dismissible banner.
4. **Apply** (when allowed: no unresolved errors, no in-flight writes, debug paused/stopped) sends annotation writes to the runner via the apply endpoint; validation errors/throws restore the prior value and surface errors; success replaces the plan returned by the backend and clears the corresponding issue. Apply does not write the file.
5. **Save** validates block-level issues; on success the backend serializes the plan XML to the TapPlan path and auxiliary refreshes (profiles/resources/step types) run without undoing the save.
6. Input/Output binding and parameter operations use dedicated endpoints returning the refreshed plan; the server computes compatible outputs and reference candidates.

### 6.6 Authoring: debug and profile switching

- Debug start creates/uses the runner debug session; `debugEventPoller` polls `/events` with serialized generations and sequence numbers, stops at terminal state, and reports errors once. Breakpoints, pause/resume/step/jump/abort map to debug endpoints. Apply to a paused Step validates against the debug runner.
- Bench-profile switching is blocked while a plan is open, debug is active or a switch/save is in flight. Closing a plan can switch the session profile then the global profile; any failure rolls back the switch and the selectors remain consistent. Saved profiles trigger refresh of the runner and resource lists.

## 7. Data ownership and state

| Data | Owner | Persistence | Notes |
|---|---|---|---|
| Run/session state, results, logs, events | Execution API | In-memory | SPA keeps a view copy; API restart loses it |
| Authoring plans, parameters, annotations | `TAP_PATH` TapPlan files | On disk via APIs/runner | SPA holds an editable document plus issue lists |
| Bench profiles, ComponentSettings, OpenTAP settings | `TAP_PATH/Settings` (+ component files) | On disk via APIs/runner | Dynamic catalog read from backend; generic editor |
| Accounts, JWT secret | `users.bin` / runtime Local config | SQLite / generated file | Never in the SPA; SPA holds only a session token |
| DUT snapshot | Execution API run state | Memory; single-use lookup ticket | SPA caches only the lookup snapshot/intent per tab |
| Preferences (`showLogs`, `showLastCycleOnly`, `logLevel`, `defaultProfileId`) | Browser | localStorage v2 | Per browser profile; not shared with other browsers or the backend |
| Remote access token | Browser tab | sessionStorage (expires) | Cleared on logout/401; LocalTrusted uses memory capability |
| Execution recovery state (`sessionId`, `ownerToken`, selections, pending start/run) | Browser tab | sessionStorage v1 | Identifiers/intent only; server rehydrates status/results/logs |
| Cross-tab ownership | Browser | Web Locks | Released on tab unload/discard |
| Language/theme, client logs | Browser | localStorage / memory | Appearance and i18n; pino log store |

Consistency notes: `pendingStart` (exclusive with `runtimeRun`) plus the idempotency key makes start retries safe across reloads without relying on server persistence; result pruning is applied locally and cannot be "undone" by stale snapshots (they are filtered); API responses for authoring plan mutations replace the document atomically; property edits that are not applied are not persisted to disk until a successful Apply + Save.

## 8. Security boundaries

| Boundary | Controls and observations |
|---|---|
| Browser ↔ APIs | JWT bearer header for REST; `accessTokenFactory` for SignalR. Tokens held in memory/sessionStorage only, not localStorage/cookies; 401 clears tokens. Session owner capability never displayed or logged |
| Remote accounts | Both modes share `users.bin` issued JWTs; Execution endpoints enforce the operator policy; Authoring endpoints require any valid JWT (role claim not enforced beyond authentication in current code) |
| LocalTrusted mode | API accepts loopback only and issues an owner capability; the SPA sends it via the lease/auth channel and never stores it outside sessionStorage. Not a substitute for network isolation in multi-user deployments |
| Cross-tab/session isolation | Web Locks plus server lease; duplicate tabs cannot share a session; sessions are owner-scoped |
| DUT data | Lookup snapshot is validated for schema and identity before display/send; attributes are rendered text-only (Vue interpolation; no HTML injection); full snapshot only in active run/session state |
| XSS/content | All user/server text is rendered through Vue templates; attributes are formatted to plain strings; no `v-html` usage for plan/DUT data in these views. Third-party scripts are not loaded at runtime (fonts/icons are bundled) |
| Reverse proxy/server | `cdptServer.mjs` performs path-traversal protection, SPA fallback, 405 for unsupported methods, host/port via env, no directory listing, no auth of its own — the APIs authenticate. TLS should terminate at a front proxy |
| Transport | Default loopback HTTP for local stations; production should use HTTPS at the reverse proxy. No secrets in query strings except the SignalR `access_token` on `/hubs*` |
| Build-time config | API base URLs/mode baked into the artifact; changing them requires rebuild; static bundles contain no credentials |

## 9. Deployment topology

| Environment | Topology |
|---|---|
| Local/station (multi) | `script\run.ps1` starts Execution API (5215), Authoring API (5225) and Node SPA server (5173), all on 127.0.0.1; browser at `http://127.0.0.1:5173` uses same-origin `/execution-api` and `/authoring-api` |
| Production station | Frontend built with `-Mode production` (Execution only). Run with `run.ps1 -Mode production` (no Authoring API) or place the built `output/frontend` behind an HTTPS reverse proxy that maps `/execution-api` to the Execution API and serves the SPA. For cross-origin API hosting set `Cors:AllowedOrigins` and build with absolute API base URLs |
| Authoring station | Frontend built `-Mode development` (or `multi`); Authoring API + Execution API both up for `multi`; Run/Authoring Runner host must match test-library runtime (see backend manual) |
| Development | `npm run dev` (Vite 6, port 5173) proxies to APIs using `CDPT_EXECUTION_API`/`CDPT_AUTHORING_API`; Vite HMR is for the SPA, not for API code |

Serving artifact: `output/frontend` (`index.html`, hashed assets, `server/cdptServer.mjs`). Environment of the Node server: `CDPT_FRONTEND_HOST`, `CDPT_FRONTEND_PORT`, `CDPT_EXECUTION_API`, `CDPT_AUTHORING_API`. The web app itself needs WebSocket-capable proxying for `/hubs/*`; without it it degrades to polling.

## 10. ADRs and rationale

| Decision | Rationale / current evidence |
|---|---|
| Vue 3 + Pinia + TypeScript + Vuetify, single SPA for both modes | One shell/i18n/theme; mode gates routes and build-time features; Pinia store as single state owner keeps result/lease/run logic testable |
| Build-time mode and API bases (`VITE_*`) | Deployments ship an artifact whose capabilities and endpoints are fixed and auditable; operators cannot retarget APIs from the UI |
| Server is the source of truth for profiles, components and display | Execution profile catalog is read-only in the SPA; both APIs expose identical generic component contracts; runner `ResultDisplay` config drives table layout |
| Generic result-table + snapshot pipeline | Runners publish arbitrary result tables; v2 snapshots carry display columns/renderer so the SPA renders generically instead of hardcoding measurement columns; legacy rows remain only as fallback |
| Initial result headers from Runner metadata | Default columns are computed server-side from `Runner:ResultDisplay` (via `ResultDisplayDefaults`) so the empty state matches what the runner will publish |
| Browser-local "show last cycle step result only" | The preference is presentation-only and stored in `localStorage` v2 (`showLastCycleOnly`, legacy `lastCycleResult` migration); pruning is done in the client ledger so backend always retains full data; avoids server per-user state |
| Explicit start intent + idempotency key persisted per tab | Enables safe retry after transient failures/reloads; pairs with server-side atomic reservation and lookup binding |
| Three SignalR streams + polling fallback + snapshot endpoint | Streams give low-latency steps/results/logs; control events (RunCompleted/errors) are high-priority; snapshot/status/results/logs polling keeps the page usable if hubs fail |
| Per-tab session + Web Locks + server lease with grace period | Prevents two tabs from driving one station session while still allowing reload recovery within the grace window; duplicate tabs create separate sessions |
| Tokens in sessionStorage, not localStorage | Limits credential lifetime to the tab and avoids persistent credential storage; project-issued short-lived JWT (hours) |
| Dynamic ComponentSettings UI | Component settings are discovered from loaded plugins/types rather than a fixed form; the generic gateway/editor handles parameters, resources and list items for both APIs without component-specific frontend code |
| Authoring uses optimistic UI guarded by serial writes and server apply | Annotation values can be rejected by the runner; Apply validates and refreshes the authoritative plan, Save persists; the write tracker prevents stale responses from overwriting newer edits |
| DUT context is read-only run data | The SPA binds a validated lookup snapshot to a run and exposes only generic DUT preview; SDK consumers read identity from documented run parameters and metadata |
| DUT lookup is single-use and expiring | Avoids stale operator input being reused across runs; identity is echoed by provider and validated by the client |

## 11. Current constraints and implementation boundaries

| Topic | Current behaviour |
|---|---|
| Result table columns | Generic columns/rows come from typed `schemaVersion=2.0` snapshots; the first `Measurement` table establishes the compact main-table column schema; initial headers come from Runner defaults; display is configured through Runner `ResultDisplay` rules; tables with different configured schemas appear in the expandable extra-table area |
| Repeat preference | Browser-local `showLastCycleOnly` in `cdpt.frontend.settings.v2`; a stored `lastCycleResult` preference is read once for migration; pruning affects display only |
| Component settings | Dynamic catalog including types discovered without a Settings file; generic editor/gateway; Execution profile catalog is read-only from backend |
| TapPlan editor entry | `TapPlanEditorView.vue` is a static placeholder; `/tapplan-editor` redirects to `/development`, which is the functional editor surface |
| Accounts storage | Runtime `output/runtime/data/users.bin` via runtime bridge; no default credentials |
| Runtimes | net8 and net48 runner executables selected by API/authoring config; both staged with SDK/Contracts DLLs |
| Test library | Optional OpenTAP plugin/package; platform starts without it; plans needing missing step types surface missing-resource issues |
| Execution pause | No pause in Execution runner (`pause-toggle` is a no-op); only Authoring Debug supports pause/resume/step/jump |
| Session scope | Recovery is per-tab sessionStorage plus the same API instance; API restart loses state; duplicate-tab conflicts are rejected |
| Authoring role checks | Authoring controllers require a valid JWT only; Execution endpoints use the operator policy |

Other current limitations: no automated accessibility/WCAG audit; browser support tested primarily via Playwright (Chromium); very large logs are virtualized but very large result tables rely on horizontal scroll rather than pagination; run history is not persisted; no offline mode.

## 12. Verification map

| Area | Tests (frontend) | Backend/contract evidence |
|---|---|---|
| Preferences, dynamic components | `tests/unit/settingsPreferences.test.ts`, `componentSettings.test.ts`, `settingParameters.test.ts` | Settings/component endpoints covered by backend tests |
| Result presentation/ledger/repeat | `executionResultPresentation.test.ts`, `executionResultLedger.test.ts`, `executionRunProjection.test.ts` | Runner ResultTableProjector tests (backend) |
| Start/retry/persistence/DUT | `executionPersistence.test.ts`, `executionStartup.test.ts`, `executionErrors.test.ts`, `dutInfo.test.ts` | Execution run/DUT lookup tests (backend) |
| Auth/lease/ownership/notifications | `executionAuth.test.ts`, `notifications.test.ts` | Hub/lease tests (backend) |
| Authoring helpers | `annotationTree.test.ts`, `annotationWrites.test.ts`, `benchProfileSwitch.test.ts`, `planIssueBanner.test.ts`, `planSave.test.ts`, `stepApply.test.ts`, `debugEventPoller.test.ts`, `debugStepPointer.test.ts`, `duration.test.ts` | Authoring unit/integration tests |
| End-to-end operator workflow | `tests/browser/operator-workflow.spec.ts` (Playwright) | APIs running in multi mode |

Run from `CDPT.Frontend`: `npm run type-check`, `npm run test:unit` (22 node:test files), `npm run test:browser`; production build `npm run build`. Current README reports 123 frontend unit tests passing together with backend Release tests.

## 14. Configuration fallback and backend message contracts (frontend view)

### 14.1 Build modes, proxy and runtime configuration

`VITE_APP_MODE` is a build-time enum: multi enables both Execution/Development; production enables only Execution; development only Development. Values are trimmed/case-insensitive; anything else becomes multi. Production disables debug logging; multi/development enable it. Mode selects route guards/default route but does **not** change server authentication. Disabled routes redirect to an enabled surface. `VITE_EXECUTION_API_BASE_URL` / `VITE_AUTHORING_API_BASE_URL` trim whitespace and blank falls back to same-origin prefix `/execution-api` / `/authoring-api`; they are inlined at build time and changing them requires rebuilding the SPA.

The production Node proxy does not read SPA-bundled config. Its four independent env vars are `CDPT_FRONTEND_HOST` (127.0.0.1), `CDPT_FRONTEND_PORT` (5173), `CDPT_EXECUTION_API` (http://127.0.0.1:5215), `CDPT_AUTHORING_API` (http://127.0.0.1:5225); run.ps1 sets host/ports/upstreams. Missing/blank Vite base uses the fixed default prefix; invalid/occupied Node port fails startup; unreachable upstream returns 502 and never falls back to the other API. Proxy prefixes must match the built-in Vite bases.

Notification durations `VITE_NOTIFICATION_{INFO,WARNING,ERROR}_DURATION_MS` default to 2000/10000/10000 ms. Only positive finite numbers take effect; absent/empty/zero/negative/NaN/Infinity use defaults. All these variables are build-time. Browser-local appearance/log/repeat preferences change at runtime and are not server config. Repeat's `showLastCycleOnly` only hides/replaces displayed periods and drops stale responses; the Runner still executes and persists all cycles and raw semantic measurements/verdicts.

### 14.2 DUT lookup to start command: JSON the SPA sends and consumes

1. Start Testing input SN/product triggers `POST /api/v1/dut-info/lookups` through the Execution API client; the browser never talks to the Runner or an upstream MES directly. The response contract is provider-neutral: the default `OperatorInput` provider echoes the operator's input, while an administrator can select the built-in backend `Http` adapter to POST the query to a configured MES/WebAPI and map that response into the same snapshot. The SPA has no provider branch; see the [backend user manual](../backend/user-manual_EN.md) for the Admin-side configuration and upstream request/response contract.
2. Request `{ "serialNumber": "SN-001", "productCode": "DEMO-1000" }`; the built-in Http adapter forwards the same JSON to `{Execution:DutInfo:Http:BaseUrl}{LookupPath}`, but that is an Execution API-to-MES call outside the browser. Both fields trim and are required nonempty, at most 256 characters. Successful HTTP 200 gives `{lookupId, expiresAt, snapshot}` held in the start intent (not written into profile/test settings); `snapshot.attributes` is read-only preview data.
3. The SPA applies a stricter shape check than the API: schemaVersion exactly `"1.0"`, nonempty snapshotId/source, identity matches input, parseable retrievedAt/expiresAt, non-null attributes object; expired/mismatched data shows an error and no start POST is sent. The API itself only enforces non-null attributes and identity echo; malformed other fields may fail later in the Runner, so both layers remain.
4. Confirmation sends `dutLookupId`, `serialNumber`, `productCode`, `showLogs`, `logLevel`, `idempotencyKey` (SN/product identical to the ticket). HTTP 200 is `{runId,state,startedAt}` and state can be starting, Running, or immediately Failed. A lost response does not mean failure: retain the same pending request/key/payload for safe replay. `session_busy` / `session_not_ready` / `session_selection_changed` / `idempotency_conflict` are 409. Network/5xx errors show inline retry with the same key; 410 ticket expiry is non-transient and requires a fresh lookup plus new key.
5. Lookup errors: 400 `dut_query_invalid`, 503 `dut_provider_unavailable`, 502 `dut_provider_invalid_response`. Start errors: 400 `dut_lookup_required` / `dut_context_mismatch`, 404 `dut_lookup_not_found`, 409 `dut_lookup_consumed`, 410 `dut_lookup_expired`. The `{error,code}` envelope becomes a readable client error. In remote auth, 401/403 cleans stale ownership/session/intent and returns to compact login; LocalTrusted401 discards stale state without showing a login card. Ordinary business errors remain separate from global notification bars. The ticket is a bearer capability: not logged in URLs, not shared across browsers/tabs.

### 14.3 End-to-end boundary of result display configuration

Each Runner reads its own `Runner:ResultDisplay` at startup. Initial headers come from the control Runner's `settings.resultDisplay`; Execution displays backend-projected `display.columns` from each result event. A typed table carries its own display renderer/columns and typed rows; at least one valid Measurement schema enters the main table. The first valid Measurement schema selects the main layout signature; tables with identical signature share the main table and differently-configured tables appear in a separate expandable region rather than merging incompatible columns. Header kind/alignment and cell kind/alignment come from the same metadata. Hiding Verdict or other columns is presentation only: raw semantic measurements remain intact, final verdict is computed independently and still drives summaries/badges. Repeat preference changes only which displayed periods the ledger replaces/hides, never this projection protocol or server results.
