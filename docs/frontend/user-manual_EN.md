# CDPT Frontend — Operator and Authoring User Manual

**Product:** CDPT — Common Development & Production Test Platform  
**Version:** v0.0.1-alpha.1  
**Date:** 2026-12-31  
**Applies to:** the SPA in `CDPT.Frontend` (served from `output/frontend` by `server/cdptServer.mjs`, or by `vite` in development).

This is the step-by-step guide for people using the SPA: test operators on the **Execution** page and engineers on the **Development** (TapPlan authoring and debugging) page. The footer of every page shows the product version and the build commit (`v0.0.1-alpha.1 | Build: <short sha | unknown>`).

## 1. Getting to the application

| Item | Value |
|---|---|
| Default URL | `http://127.0.0.1:5173` after `powershell -File script\run.ps1` (custom port: `-FrontendPort`) |
| Prerequisites | A completed build (`script\build.ps1`), Node.js on PATH; backend services started by the same `run.ps1` call |
| Browser | Current Chromium-based browser recommended. The page uses `localStorage`, `sessionStorage`, WebSocket/SignalR and (optionally) the Web Locks API |
| API routing | The SPA calls same-origin `/execution-api` and `/authoring-api`; the Node server or a reverse proxy forwards them to the APIs. Endpoints are fixed at build/deployment time and cannot be edited in Settings |
| Mode switch | The header shows Mode only when the SPA was built for `multi`; `/execution` and `/development` are redirects when a mode is disabled at build time |

Browser storage used by the SPA (clearing site data resets these):

| Store | Key (current) | Contents |
|---|---|---|
| localStorage | `cdpt.frontend.settings.v2` | `showLogs` (bool), `showLastCycleOnly` (bool), `logLevel` (`Trace`/`Debug`/`Information`/`Warning`/`Error`/`Critical`), `defaultProfileId` (string, optional). Legacy `lastCycleResult:true` is read once as `showLastCycleOnly`; removed/unknown fields are discarded on load and save |
| sessionStorage | `cdpt.execution.access.v1` | Remote sign-in token `{token, username, expiresAt}` for the current tab only |
| sessionStorage | `cdpt.execution.runtime.v1` | Per-tab recovery state: session id, owner token, selected profile/plan ids, pending-start intent (with idempotency key and DUT lookup snapshot) or the active run identity. Status, results and logs are re-fetched from the API |
| Browser | Web Locks (`cdpt.execution.session.<sessionId>`) | Prevents two tabs from operating the same Execution session at once |

Language and theme are also browser-local preferences (see §3). Run status, results and logs are never persisted in the browser; they are owned by the Execution API and replayed through SignalR or polling.

## 2. Modes and navigation

| Build/runtime mode | Routes available | Header / behaviour |
|---|---|---|
| `multi` (default) | `/execution` and `/development`; `/` opens `/execution` | Mode selector visible; users can switch between Execution and Development |
| `production` | `/execution` only; `/development` and `/` redirect to `/execution` | Mode selector hidden; Development UI unavailable |
| `development` | `/development` only; `/execution` and `/` redirect to `/development` | Mode selector hidden; Execution UI unavailable |

`/tapplan-editor` is a legacy route that always redirects to `/development`; the old placeholder editor is not functional. The mode is chosen when the frontend is built (`build.ps1 -Mode ...`), not at runtime.

## 3. Appearance, language and Preferences

Open the **Preferences** dialog from the header (gear/theme control on the Execution and Development pages).

| Setting | Options / default | Effect |
|---|---|---|
| Language | English / Chinese (中文) | Switches UI labels via vue-i18n; stored in the browser |
| Theme | `cdpt-blue` Classic blue (default), `industrial` Industrial grey, `fresh` Sky blue, `orange` Light coral orange | Applies the Vuetify theme; stored in the browser |
| Results display → **Show last cycle step result only** | Off by default | Browser-local preference for repeated Steps; see §5.5. Persisted per browser profile, never sent to the server |
| Run logging → **Show run log** | On by default (`showLogs`) | Requests run logs from the runner; when off the Run Log area is not populated for new runs |
| Run logging → log level | `Information` default; `Trace`…`Critical` | Client-side minimum level filter for logs and the `minimumLogLevel` requested for new runs; the dropdown is disabled when Show run log is off |

Click **Close** to dismiss. Changes save immediately to the browser; there is no Apply button. Invalid stored values are normalized to defaults on load.

## 4. Execution page (operator guide)

The Execution page runs TapPlans for a selected Bench profile and shows progress, results and logs.

### 4.1 Header and state strip

- `Execute Mode | Operation Mode: <mode> | State: <state> | Backend: <connection>` — Run state values include `Ready`, `Starting`, `Running`, `Aborting`, `Completed`, `Failed`, `Terminated`; Backend shows connection progress.
- **Start Testing** — opens the Start Test dialog (disabled while a test is in progress).
- **Stop Testing** — requests abort of the active run; the runner may complete as Terminated/Abort, with a kill fallback if it does not respond in time.
- **Close Test Plan** — releases the operator session and clears the on-screen run; blocked while a test is running.
- **Settings** — opens Execution settings (profile, component settings, run-log defaults). Changing profile or component settings is locked while a test is running or starting.
- On a narrow layout the same controls may wrap; buttons are disabled according to the same rules.

### 4.2 Access and sign-in

- **RemoteAuthenticated (default from `run.ps1`)**: the page first checks `/api/v1/execution/access`. If no valid token exists in this tab, an **Execution Sign In** card appears. Enter your CDPT username and password (the same accounts as Development mode, stored in the shared `users.bin`). Invalid credentials show *Invalid username or password.* After success the token is kept in `sessionStorage` for this tab only. **Logout** clears it.
- **LocalTrusted (only when configured in `Execution:AccessMode` and via the runtime config)**: no sign-in card. The API accepts loopback requests only and issues a session ownership capability; the page reloads into a fresh local session after an API restart.
- Token expiry or API rejection of the token returns you to the sign-in card with a message such as *Your session has expired. Sign in again.*
- You cannot operate Execution with an account lacking the operator role; the API rejects the session request.

### 4.3 Session, profiles and connection

1. After sign-in the page creates or reuses its Execution session (`POST /api/v1/sessions`). Each Execution session belongs to the browser tab that created it.
2. The page loads the profile catalog and the authoritative **current profile** from the backend, plus settings overview (component settings and result-display defaults). The profile list is read-only on the Execution page.
3. Profile selection: **Settings → profile list**. Selecting a profile updates the session profile and the backend's global current Bench profile, and remembers it as your browser default (`defaultProfileId`) for next time. It is disabled while a test is running.
4. SignalR connections (`/hubs/execution`, `/hubs/execution/events`, `/hubs/execution/results`, `/hubs/execution/logs`) stream events. If they cannot connect, the page falls back to periodic status/results/logs polling and a snapshot on reconnect; transient stream failures do not invalidate a started run.

### 4.4 Starting a test

1. Click **Start Testing**.
2. Enter **Serial Number** and **Product Code**, then click **Search TapPlans for Product** (or the dialog's DUT lookup action). The page calls `POST /api/v1/dut-info/lookups` and consumes the standard single-use, immutable **DUT snapshot** response. With the default `OperatorInput` provider the snapshot reflects operator input (`Source: OperatorInput`); if an administrator configured the built-in `Http` adapter, the Execution API fetches that snapshot from the configured MES/WebAPI instead. The browser does not know or contact the upstream and uses the same preview, error codes and one-time ticket flow. The ticket expires after `Execution:DutInfo:LookupTtlSeconds` (default 300 s); configure the backend using the [backend user manual](../backend/user-manual_EN.md).
3. Review the read-only **DUT information preview**: Source, Retrieved At, Upstream Revision, Lookup Expires At, and all Attributes (missing attributes render as `null`; arrays/objects as JSON). *No attributes were returned.* appears for an empty attribute bag. The preview states that starting the test references this lookup only.
4. Click **Search TapPlans for Product** to list matching plans. Matching is server-side: every plan whose file name, plan name or ProductCodes metadata contains the product code (case-insensitive), limited by `RequireProductCodeInFileName`/`ProductCodePattern`. If nothing matches, the dialog suggests the demo code `DEMO-1000` where the demo plan is installed.
5. Select a plan from the list. The dialog shows its file/name/step count as supplied by the catalog.
6. Click **Run Selected TapPlan**. The page creates an idempotency key for this start intent. If the profile is missing it asks you to select one in Settings first.
7. The Start Test dialog closes as soon as the API accepts the run; the run table on the page becomes the live view. A 5xx/network failure keeps an inline error with **Retry**: retrying reuses the same start intent and idempotency key so the run cannot be started twice. Expired/consumed lookups require a fresh lookup. A previous pending start must be retried or discarded before a different test can be started.

Behind the scenes the API atomically reserves the run, binds the lookup to it, applies the selected profile, selects the plan (and optionally selected steps), starts a fresh Runner process and returns the run. If the Runner cannot start, the run is finalized as failed but the Execution session remains usable.

### 4.5 While a test runs

| Area | What you see |
|---|---|
| Elapsed testing time | `mm:ss`-style elapsed time from the run's start; refreshed every second while the run is active |
| Test-case progress | `{completed} / {total} test cases executed` (the total can be unknown until the plan metadata arrives). Test cases are plan leaf Steps, not StepRun executions |
| Test Items | Table of Steps: Step, Step Type, Status, Latest Result, result count; nested steps show indentation/depth. Statuses: Idle, Running, Pass, Fail, Abort, Inconclusive, NotSet. If no items are loaded yet: *No test items loaded yet. Start a test to import the TapPlan steps.* |
| Measurements / Results | Generic result table rendered from the latest result snapshot (columns and rows come from the runner; see §5.5). Empty state: *No measurements yet.* |
| Run Log | Virtualized log list for the current run, filtered by the selected log level. Collapse/Expand log and Autoscroll toggles; empty state: *No log messages at the selected level.* |
| Stop Testing | Requests abort (`POST /sessions/{id}/runs/{runId}/abort`); the run ends Terminated/Abort once the runner acknowledges or is killed |

Pausing is **not supported** by the Execution runner. There is no pause control in the Execution UI; the backend's pause-toggle endpoint is a no-op that leaves the run unchanged.

### 4.6 Finishing, retrying, restoring and ownership

- A terminal run shows the final **Verdict** and **Duration** in the run summary. The same page keeps the last run's Test Items, results and logs visible until you start another run or close the test plan. If the Start dialog reports an inline failure before acceptance, use **Retry**.
- **Page reload / temporary disconnect**: the tab keeps `sessionId`, owner token, selected ids and (when accepted) the run id in `sessionStorage`. On reload it reclaims the session lease, joins the run and calls a snapshot endpoint for state, Steps, recent logs and the last result sequence before resuming the stream. This works for the same browser tab on the same station while the Execution API still holds the in-memory session.
- **Closing the tab**: the SignalR lease drops; after `ExecutionLease:GracePeriodSeconds` (default 8 s) the API aborts the active run (if the page did not return) — the run ends Terminated/Abort and the session returns to Ready. A new session is created next time the page is opened without a recoverable owner token.
- **Second tab / window**: opening the Execution page in another tab creates a different session, so it does not disturb the first tab. Reusing/duplicating a tab that carries the same `sessionStorage` session is blocked by the Web Lock/lease: the duplicate cannot take ownership and shows *Execution page ownership was rejected…* or *Unable to establish exclusive ownership of this execution page*; the original tab keeps the session. Use one Execution tab per station.
- **API restart**: all sessions and runs are in-memory and are lost. The page detects the invalidation (401/local-token rejection), clears its stored state and either returns to sign-in (remote) or provisions a fresh local session. Plans, accounts, artifacts and logs remain on disk.
- **Close Test Plan**: aborts any active run of this session, deletes the session on the API and clears browser recovery state; it is disabled while the run is active until it stops.

## 5. Results, logs and settings reference

### 5.1 Initial result headers

Before the first result snapshot of a run arrives, the Results table shows the runner-derived default headers from `GET /api/v1/settings` (`resultDisplay`), which is computed from `Runner:ResultDisplay` in the runner's `appsettings.json`. With the default configuration these are **Result Name, Result, Low, High, Unit, Verdict**; a custom `StandardMeasurement` rule or `Default: "all"` is reflected automatically. The SPA does not hardcode measurement columns for live results.

### 5.2 Generic result-table display

When a result snapshot arrives it carries its renderer (`Measurement` or `Table`), display columns `{key, title, valueKind, unit?, role?}` and rows of typed cells. The table renders whatever comes: column titles, tooltips with units, numeric/text/date formatting, `—` for missing values, and colored verdict chips (pass/fail/abort/inconclusive). Wide tables scroll horizontally and long cell text is ellipsized with a title tooltip. The display configuration lives in the backend (§Backend manual §11) and is not editable in the SPA.

### 5.3 Run log level preference

The Run Log shows only lines at or above the preference's level when Show run log is enabled. The preference is also sent to the runner when starting a run (`showLogs`, `minimumLogLevel`); it does not change NLog file logging on the server.

### 5.4 Execution settings dialog

| Section | Behaviour |
|---|---|
| Bench Profile | List/detail of profiles returned by the backend (instruments, DUTs, connections; read-only in Execution). Selecting a profile is disabled while a test is running; "Settings and profile selection are disabled while a test is running. Stop the test to change them." |
| Component Settings | Dynamic list from `GET /api/v1/settings/components` — whichever ComponentSettings types the loaded plugins expose (including types without a Settings XML file, when available). Each opens a generic editor built from the backend's parameter/resource descriptors and saves through `PUT /api/v1/settings/components/{typeName}`. *Loading component settings…* / *No component settings are available.* Empty state if none. |
| Reload Settings | Re-fetches profiles, overview, components and result display defaults |
| Result defaults / logging | The Results display and Run Logging preferences from Preferences also apply here (see §3) |

The Execution API endpoint is displayed as fixed configuration and cannot be edited in the UI.

### 5.5 Repeated Steps and "Show last cycle step result only"

- Test-case progress and the Test Items table are keyed by **TapPlan Step** (leaf steps); a Step that runs several times (e.g. inside a loop or retry) keeps one item with its latest result.
- The **Measurements** tables are additive per published result/StepRun. When the preference is **on**, each new StepRun for the same Step removes the previously displayed rows for that Step before adding its new rows; if a parent Step repeats, the whole subtree's previous results are removed. Late snapshots/results for old cycles cannot resurrect pruned rows. When **off**, rows accumulate for every cycle.
- With the preference **on**, the final verdict also uses the latest cycle when OpenTAP reports `Fail` from an earlier execution of a repeated Step. This only changes what is displayed; raw OpenTAP results and plan verdict semantics are unchanged.
- The preference is **browser-local** (`showLastCycleOnly` in `cdpt.frontend.settings.v2`); other browsers keep their own setting, and the backend always publishes every cycle.

### 5.6 DUT preview rendering

Attributes are shown generically as key/value pairs: strings as-is, numbers and booleans as text, arrays/objects as compact JSON, `null` as `null`, in alphabetical/key order as returned by the backend. The preview is a snapshot; it is never edited. Unknown schema versions or a snapshot whose identity (serial number/product code) does not match the requested DUT are rejected and shown as errors.

## 6. Development page (authoring and debugging)

Open **Development** from the header (available in `multi` and `development` builds). A **Development Mode Sign In** card appears; sign in with a CDPT account. The hint states that accounts are stored in the SQLite file shipped with the Authoring API, and that Execution mode remains available without login (when the API is in LocalTrusted mode). On success the page creates an Authoring session and loads step types, resource types, profiles, plans and settings.

### 6.1 TapPlan lifecycle

| Action | Notes |
|---|---|
| New Plan | Asks for file name/location in the plan directory; creates and saves an empty TapPlan via the API |
| Open | Opens a server-side `.TapPlan` from the configured roots; lists files exposed by the file browser |
| Save / Save As | Saves the plan to `%TAP_PATH%\Tapplans` (or the configured `AuthoringPaths:TapplanDirectory`); validating header errors blocks saving and shows the issues banner |
| Validate | Re-checks the plan and reports issues/warnings |
| Close | If unsaved changes exist the prompt reads: *This TapPlan has unsaved changes. OK = save and close; Cancel = close without saving*; closing may switch the active session/global Bench profile |
| Issue banner | A red banner lists Steps with missing/invalid resource references; the banner's large X dismisses it for that plan/step/parameter/message signature only. The Step's red icon clears only after a valid resource selection and Apply; only a successful Apply (not Save) removes the issue and refreshes IssuesRevision |

### 6.2 Editing Steps and settings

- The plan tree lists Steps (name, type, indentation). Add Steps from the loaded step-type list, delete, move up/down or move-to, copy/paste XML, and expand to edit annotations.
- Selecting a Step shows its annotations grouped by category. The generic annotation editor handles text, numeric, boolean, enum, list, resource selection (`Instrument`, `Dut`, `Connection`), collection and multi-object fields.
- Resource selects show only compatible resources for the annotation's resource kind. Missing/unset resources appear as plan issues. Parameter annotations marked as resources keep both the serialized value and the resource reference in sync.
- Multi-step edit: select two or more Steps to open **Multi-step Annotation Edit**, which merges fields via OpenTAP multi-object annotations and flags where values differ.
- **Apply Step** sends the edited annotations to the runner for validation (get/set annotations); the runner may reject unknown values or throw — the UI then restores the pre-write value and shows the error. Apply also refreshes the plan returned by the backend; edits are not persisted to the TapPlan until Save. Save is the only action that persists annotations/parameters to the plan XML.
- TapPlan-level parameters: create/edit/delete, and bind them to Step annotation parameters via the parameter manager (bind/unbind). Input/Output binding: I/O members expose available compatible outputs (scope/type filtered; incompatible outputs are hidden by the server); assign/unassign, and link `Input<T>` references. Both parameter and I/O annotations live in the plan XML.
- The legacy "Export"/"Import" labels on old editor surfaces are not part of the current Development page.

### 6.3 Component Settings manager (Development)

- **Component Settings** lists the dynamic ComponentSettings catalog from the Authoring API: loaded types with XML files and types discovered in loaded DLLs without a Settings file. Component settings are dynamically managed, not a fixed list.
- Add Component lists types available without a Settings XML file; edit opens a generic parameter editor (§5.4) and saves via `PUT /api/v1/authoring/settings/components/{typeName}` with `{parameters, items}`.
- Saving a component with required resource parameters unset warns: *{count} required resource parameter(s) are not configured… Save anyway?* — unconfigured result listeners are skipped at run/debug time with a warning.
- The dialog shows the component's Settings file path when one exists.

### 6.4 Bench profiles (Development)

- Bench profiles (name, instruments, DUTs, connections) are stored as native OpenTAP settings under `%TAP_PATH%\Settings\Bench`; the UI lets you create, rename/copy, edit members, delete and set the current profile.
- Switching profile is guarded: it requires no open plan, no active debug session and no in-flight save; otherwise the selectors are disabled. Closing an open plan offers to switch the session profile and then the global Bench profile, with rollback if the switch fails.
- Saving a profile refreshes both the authoring runner and resource lists.

### 6.5 Debug tab

The debug area runs the selected plan in the runner under debug control. Controls: Run, Run Selected, Pause, Resume, Step, Jump (to a chosen Step), Abort, plus breakpoint toggles and clearing breakpoints via right-click on a Step. **Debug Status** polls the runner periodically; measurements and logs show in their tables. Pausing shows the paused-at-Step marker. Apply is allowed when the debug run is paused or stopped and the Step passes annotation validation; Apply writes into the running debug session (not to the file) and reports *Step applied to runner (save the TapPlan to persist it).*

Debug DUT context comes from `Runner:RunContext:AuthoringDebug` in the runner's `appsettings.json`: if `UseConfiguredContext` is `false` (default shipped) debug runs have **no** DUT snapshot; if `true`, the configured `Context` is validated and passed to the plan. The UI does not edit this configuration.

The debug log viewer uses the same Run Logging preferences as Execution. Unsupported engines show *Authoring engine {engine} is configured. This build provides the OpenTAP editor and debugger only.* Debug can be aborted; its state is independent of the Execution page.

## 7. Messages and troubleshooting

| Message / symptom | Cause and action |
|---|---|
| *Unable to connect to the execution backend after 3 attempts…* | Execution API unreachable via `/execution-api` or `VITE_EXECUTION_API_BASE_URL`; check API process/port/proxy and refresh |
| *Invalid username or password.* | Wrong account, or accounts DB not shared/populated; check `users.bin` settings and credentials |
| *Your session has expired. Sign in again.* / *Your account cannot operate Execution. Sign in again.* | Token invalid/expired or account lacks Execution operator role; sign in again |
| *Unable to establish exclusive ownership of this execution page.* / *Execution page ownership is rejected…* | Same session is already owned by another tab; close duplicates and reload one tab |
| *Select a profile in Settings before starting the test.* / *Select a TapPlan before starting the test.* | Choose a profile and a plan in the Start Test dialog |
| *Serial number and product code are required.* | Fill both fields before DUT lookup |
| *DUT lookup has expired / is already bound / was not found…* (404/409/410) | Lookup TTL elapsed or was consumed by a run; perform a new lookup |
| *A previous start is awaiting confirmation. Retry it from the execution page before starting another test.* | An earlier start was accepted-but-unconfirmed or failed transiently; click Retry (or close the plan) before starting a different test |
| *No TapPlan contains this product code…* | Check plan `ProductCodes` metadata/file name, or use `DEMO-1000` with the demo plan |
| *No profile selected. Open Settings first.* | Select a Bench profile in Settings |
| *The profile cannot be changed while a test is running.* | Stop the active run first |
| *Authoring engine {engine} is configured…* | Runner engine is not `opentap`; fix `AuthoringRunner:Engine`/runner configuration |
| *{count} TapPlan Step(s) have missing or invalid resource references…* | Select valid resources (or confirm on save); unconfigured resource annotations are skipped by the runner |
| Profile switch controls disabled | Close the open plan, end debugging and wait for any save to finish |
| Results headers/columns look different from before | Runner `Runner:ResultDisplay` config changed or a table-specific rule applied; the SPA renders the incoming layout |
| Run log empty | Show run log preference off, or log level filter hides messages, or runner not sending logs |
| Old-cycle rows disappear when a Step repeats | "Show last cycle step result only" is on; turn it off in Preferences to accumulate all cycles |
| Start button/Stop disabled | A start or stop operation is busy; wait for the state to settle. Stop is disabled when no active run id exists |

## 8. FAQ and limitations

- **One station per tab.** Parallel runs from one browser are not supported; each tab owns its session, and recovering a run only works in the tab/station that created it while the API still holds the session.
- **No client-side result display editing.** Column layout is backend configuration; the SPA is a generic renderer. Repeat behavior is browser-local and affects display only.
- **No pause for Execution runs.** Only Authoring debug supports pause/resume/step/jump.
- **No API endpoint configuration.** Endpoints and modes are fixed at build/deploy time; the footer shows version and build commit.
- **Result rendering is presentation-only.** The SPA never recalculates verdicts; the only repeat-related verdict adjustment is the latest-cycle display described in §5.5.
- **In-memory server state.** Reloading the browser recovers an active run only while the Execution API session survives; API restarts lose sessions/runs.
- **Screenshots / accessibility.** Layout is responsive and labels are localized, but no formal WCAG audit is recorded for this alpha.

## 9. Verification

Automated (from `CDPT.Frontend`):

```powershell
npm run type-check      # vue-tsc type check
npm run test:unit       # node --test tests/unit/*.test.ts (result presentation, ledger, repeat preference, lease/auth, DUT parsing, settings, etc.)
npm run test:browser    # Playwright operator workflow (requires the built frontend and running backend)
```

Manual operator checklist:

1. Open `http://127.0.0.1:5173` in a `multi` build: header has Execution/Development, footer shows `v0.0.1-alpha.1` and a build id; in `production`/`development` builds the disabled route redirects.
2. Sign in on Execution, select a profile in Settings, confirm component settings load/refresh; the selected profile persists as default after reload.
3. Start Testing with serial number and product code; confirm the DUT preview shows Source/Retrieved At/Upstream Revision/Lookup Expires At/Attributes and a lookup expiry; search plans and run the demo plan.
4. Observe elapsed time, progress, Test Items statuses, Measurements, and Run Log (toggle the log level and Show run log preference). Confirm the initial Results headers match the runner-derived defaults before results arrive.
5. Turn on "Show last cycle step result only" and run a plan with a repeated Step: previous rows/subtree rows are replaced by the latest cycle; turn it off and confirm accumulation; reload the browser and confirm the preference persists.
6. Stop a running test: state ends Terminated/Abort and Stop/Close are usable again. Reload the page mid-run and confirm the run is recovered; close the tab mid-run and confirm the API aborts it after the grace period.
7. Open a second tab and confirm it creates a separate session; duplicate the tab with the same session and confirm ownership rejection. Sign out and confirm the sign-in card returns.
8. In Development, sign in, create/open a TapPlan, add Steps, edit annotations, Apply, Save, validate issues; create/edit a component setting and save a Bench profile; run debug with breakpoint/pause/step/resume/abort and inspect measurements/logs; confirm `UseConfiguredContext` behavior for DUT context.

## 10. Frontend configuration options, fallback behavior and examples

Frontend configuration has three independent layers: build-time Vite variables select SPA mode/API bases/notification durations; packaged Node server environment variables select listen/proxy targets; browser-local preferences hold appearance, language, log visibility and repeat display. Changing server variables alone cannot rewrite VITE values embedded in built assets: rebuild the frontend for those.

### 10.1 Build-time variables

| Variable | Accepted values/examples | Default, coercion and effects |
|---|---|---|
| `VITE_APP_MODE` | multi, production, development (trimmed, case-insensitive) | Empty or any other value becomes multi. production enables only Execution; development only Development; multi enables both. Default route is /execution when Execution is enabled, else /development |
| `VITE_EXECUTION_API_BASE_URL` | URL prefix or absolute http(s) base such as /execution-api | Empty/whitespace defaults to /execution-api. The Node server proxies REST and WebSocket under that prefix. An absolute cross-origin URL requires compatible API CORS/TLS/SignalR and must not contain query parameters |
| `VITE_AUTHORING_API_BASE_URL` | Same, e.g. /authoring-api | Empty/whitespace defaults to /authoring-api. The frontend never substitutes the execution API when authoring is unavailable; Development shows a connection failure |
| `VITE_NOTIFICATION_INFO_DURATION_MS` | Positive finite milliseconds, e.g. 2000 | Default 2000. Empty/0/negative/NaN/Infinity falls back to default |
| `VITE_NOTIFICATION_WARNING_DURATION_MS` | Positive finite milliseconds, e.g. 10000 | Default 10000; invalid/absent uses default |
| `VITE_NOTIFICATION_ERROR_DURATION_MS` | Positive finite milliseconds, e.g. 10000 | Default 10000; invalid/absent uses default. Authentication transitions clear stale global error toasts; the compact login card keeps its inline reason |

`script/build.ps1 -Mode multi|production|development`, `-ExecutionApiBaseUrl`, `-AuthoringApiBaseUrl` turn into these VITE variables. `build-frontend.ps1` also honours `-Configuration`. From the repository root:

```powershell
# Production surface: only execution API upstream + execution surface
.\script\build.ps1 -Target frontend -Mode production `
  -ExecutionApiBaseUrl 'https://cdpt.example.com/execution-api' `
  -AuthoringApiBaseUrl 'https://cdpt.example.com/authoring-api'

# Development-only surface
.\script\build.ps1 -Target frontend -Mode development

# Both surfaces using the same-origin proxy defaults
.\script\build.ps1 -Target frontend -Mode multi
```

### 10.2 Packaged Node server variables

`CDPT.Frontend/server/cdptServer.mjs` does not read JSON config; it reads only these four environment variables. The normal `script/run.ps1` sets the host/port defaults and upstream addresses.

| Variable | Default | Values / behavior | Missing or upstream failure |
|---|---|---|---|
| `CDPT_FRONTEND_HOST` | 127.0.0.1 | Local bind IP/hostname. Production commonly terminates TLS at a controlled reverse proxy and keeps this listener on loopback | Blank uses default; an invalid address makes Node fail to bind |
| `CDPT_FRONTEND_PORT` | 5173 | Numeric TCP port 1–65535; pair with `run.ps1 -FrontendPort` | Non-numeric/occupied/unauthorized port fails startup |
| `CDPT_EXECUTION_API` | http://127.0.0.1:5215 | http(s) base target for `/execution-api/*` REST and WebSocket reverse proxy | Unreachable upstream yields HTTP 502 `{"error":"CDPT backend is unavailable."}`; no fallback port |
| `CDPT_AUTHORING_API` | http://127.0.0.1:5225 | http(s) target for `/authoring-api/*` REST and WebSocket proxy | Same proxy error; invalid target surfaces at Development sign-in/loading |

Example after setting deployment values (the placeholders are supplied by the deployment; the path is derived from the repository in normal scripts):

```powershell
$env:CDPT_FRONTEND_HOST = '127.0.0.1'
$env:CDPT_FRONTEND_PORT = '5173'
$env:CDPT_EXECUTION_API = 'https://cdpt.example.com/execution-api'
$env:CDPT_AUTHORING_API = 'https://cdpt.example.com/authoring-api'
node '<repo>\CDPT.Frontend\server\cdptServer.mjs'
```

The server exposes `GET/HEAD /health` as `{"status":"ok","service":"cdpt-frontend"}`, returns 405 for non-GET/HEAD non-proxy paths, 404 for unknown WebSocket upgrades, serves SPA routes with index fallback. Proxy prefixes and VITE bases must agree: changing only one makes the SPA request a route with no API upstream or have the proxy wait for requests that are never sent. HTTPS termination/certificates/Nginx routing are deployment responsibilities; this Node listener is HTTP and defaults to loopback, it does not terminate TLS.

### 10.3 Browser-local preferences versus server configuration

| Preference | Scope | Values/fallback | Effect |
|---|---|---|---|
| Language | Local browser storage | Supported UI language code; missing/invalid uses default | Current browser only |
| Theme | Local browser storage | Preset theme list; invalid falls back | Current browser only |
| Show run log / log level | Local browser, and sent as the run's showLogs/logLevel | Boolean and server-recognized levels; unknown uses default | Affects visible log stream; does not change NLog file rules |
| Show last cycle step result only | Local browser | Boolean default false; legacy key migrates | Changes only repeated-Step result presentation and stale-event handling. Runner still executes and persists every repeat; verdicts and other tabs are unaffected |

Preferences are not server-wide settings. Different tabs may use different appearance/display preferences. Use build-time/Node variables above and the backend manual for actual API/proxy/logging/runtime configuration; browser preferences cannot change them.
