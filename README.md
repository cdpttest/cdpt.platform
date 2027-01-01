# CDPT Platform

[简体中文](README_CN.md) · **English**

CDPT is a vibe coding project. It began simply as an attempt to explore the boundaries of AI programming; in practice, however, AI capabilities have exceeded our team's initial expectations. This project was thus created to work alongside the OpenTAP engine, providing an editor for test development and a user interface for test execution.

Throughout the project's development, the engineering team drew on test-development experience to define a broad framework, goals, and boundaries for the project, while providing a substantial portion of black-box tests and a limited amount of grey-box testing. The programming work was carried out entirely by AI. The main models used during development were:

- DeepSeek-V4.1-Flash
- qwen3.8-flash-next
- qwen4-35b-a3b

CDPT keeps its frontend, backend, architecture documentation, and engineering records in this repository. The frontend is a Vue 3 + Vuetify single-page application. The backend consists of .NET 8 APIs, a Runner adapter layer, and separate OpenTAP Host processes; the APIs themselves do not reference OpenTAP. Source code and documentation are released together from this repository.

## Repository layout

| Path | Purpose |
|---|---|
| [CDPT.Backend](CDPT.Backend) | ASP.NET Core APIs, authoring/execution application services, Runner adapters, OpenTAP hosts, and .NET tests |
| [CDPT.Frontend](CDPT.Frontend) | Vue 3 + Vuetify SPA, static Node proxy server, unit tests, and browser tests |
| [docs](docs) | Backend/frontend architecture and user manuals, each provided as Markdown and offline-openable HTML in Chinese and English |
| [script/build.ps1](script/build.ps1), [script/run.ps1](script/run.ps1) | Build and run entry points; implementations are under `script/internal/` |
| [README.md](README.md), [README_CN.md](README_CN.md) | English and Chinese repository overviews, documentation index, and build/run instructions |
| [LICENSE](LICENSE) | License for CDPT original source code |
| [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) | Third-party dependency attribution and OpenTAP licensing information |

## Build and run

The repository contains the frontend and backend source, tests, documentation, and two entry scripts: `script/build.ps1` and `script/run.ps1`. The scripts locate the repository root from their own location. Build artifacts and runtime state are kept under the repository-local `output/` directory:

| Path | Purpose |
|---|---|
| `script\build.ps1` | Unified build entry point: `-Target all` (default), `backend`, or `frontend`. Backend builds include the SDK NuGet packages; frontend builds include type checking and the production build |
| `script\run.ps1` | Start or stop Execution API, Authoring API, and the frontend (ports 5173 / 5215 / 5225) |
| `output\` | Generated backend, frontend, NuGet packages, and local runtime state under the repository root; ignored by `.gitignore` |

Requirements: Windows, PowerShell, an installed .NET SDK, Node.js/npm, and an available OpenTAP runtime directory. The scripts derive the repository root from their own location and do not depend on fixed drive letters or parent directory names. OpenTAP is an external dependency, supplied through the `TAP_PATH` environment variable or the `-TapPath` startup parameter; the scripts do not guess a default installation location.

```powershell
# Run from the repository root; replace the placeholder with the local OpenTAP installation directory.
$env:TAP_PATH = '<OpenTAP install directory>'

# Build the backend, frontend, and SDK NuGet packages (default -Target all; child processes inherit TAP_PATH).
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\script\build.ps1 -Configuration Release -Mode multi

# Build only one side.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\script\build.ps1 -Target backend -Configuration Release
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\script\build.ps1 -Target frontend -Mode multi

# Start already-built artifacts: multi mode exposes ports 5173 / 5215 / 5225.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\script\run.ps1 -Mode multi

# Stop services started by this script.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\script\run.ps1 -Stop
```

Build and runtime artifacts are stored under the repository's `output\` directory. `-Mode production|development|multi` controls which frontend workspaces are exposed. `run.ps1` does not compile source. Configuration, accounts, logs, test logs, artifacts, and PID files are stored under `output\runtime`; the first run creates a random JWT key and local account database. `output/` is ignored and should not be committed or included in a source archive.

External paths can be changed at startup: `build.ps1 -TapPath <OpenTAP directory> -BackendOutputDirectory <backend output directory> -FrontendOutputDirectory <frontend output directory> -NuGetDirectory <NuGet output directory>`; `run.ps1 -TapPath <OpenTAP directory> -BackendDirectory <backend output directory> -FrontendDirectory <frontend output directory>`. `TapPath` comes from `-TapPath` first, otherwise `$env:TAP_PATH`. Output directories default to this repository's `output\` directory.

## Build outputs

| Path | Contents |
|---|---|
| `output\backend\ExecutionApi`, `output\backend\AuthoringApi` | The two APIs; no OpenTAP engine DLLs |
| `output\backend\Runner\net8`, `output\backend\Runner\net48` | Two independent Runners and the required OpenTAP entry assemblies |
| `output\frontend` | Built SPA and self-contained Node static/proxy server (does not require Vite at runtime) |
| `output\nuget` | `CDPT.DutContext.Contracts` and `CDPT.DutContext.Sdk` packages using the backend version |
| `output\runtime` | Local keys/configuration, account database, logs, test logs, artifacts, and PID files |

The source tree does not contain `bin/obj/dist` outputs. Builds use `--artifacts-path`, a separate Vite outDir, and output directories. OpenTAP, third-party workstation plugins, browsers, and Node dependency caches are local environment/toolchain components and are not copied into the source tree.

## Documentation

| Topic | Chinese documentation | English documentation |
|---|---|---|
| Backend architecture | [Markdown](docs/backend/architecture_CN.md) · [HTML](docs/backend/architecture_CN.html) | [Markdown](docs/backend/architecture_EN.md) · [HTML](docs/backend/architecture_EN.html) |
| Backend user manual | [Markdown](docs/backend/user-manual_CN.md) · [HTML](docs/backend/user-manual_CN.html) | [Markdown](docs/backend/user-manual_EN.md) · [HTML](docs/backend/user-manual_EN.html) |
| Frontend architecture | [Markdown](docs/frontend/architecture_CN.md) · [HTML](docs/frontend/architecture_CN.html) | [Markdown](docs/frontend/architecture_EN.md) · [HTML](docs/frontend/architecture_EN.html) |
| Frontend user manual | [Markdown](docs/frontend/user-manual_CN.md) · [HTML](docs/frontend/user-manual_CN.html) | [Markdown](docs/frontend/user-manual_EN.md) · [HTML](docs/frontend/user-manual_EN.html) |

The generated HTML is stored alongside the Markdown sources. To regenerate it from Markdown:

```powershell
# Run from the repository root.
python .\script\build-docs.py
```

## License

### CDPT original source code

The original source code of CDPT in this repository is licensed under the **Mozilla Public License 2.0 (MPL-2.0)**. The full license text is in [LICENSE](LICENSE).

### OpenTAP is an independent third-party dependency

**OpenTAP is an independent third-party project and dependency.** It is not part of CDPT's original source code and is not developed, maintained, sponsored, or endorsed by the CDPT project.

- Upstream project: <https://github.com/opentap/opentap/tree/main>
- Upstream license: [Mozilla Public License 2.0 (MPL-2.0)](https://github.com/opentap/opentap/blob/main/LICENSE.txt)
- Copyright and other rights in OpenTAP belong to the original OpenTAP authors and contributors; see the upstream project and the upstream license supplied under [LICENSES](LICENSES).
- CDPT does **not** modify OpenTAP source code. The build copies the unmodified upstream `OpenTap.dll` and `OpenTap.Package.dll` entry assemblies into the Runner output directories so the Runner can load the locally installed engine. Any redistribution of those binaries remains subject to OpenTAP's own MPL-2.0 terms, including retaining notices and making the Corresponding Source for the exact distributed OpenTAP version available to recipients.

A copy of the latest upstream OpenTAP license text, including the additional notices it contains, is supplied at [LICENSES/OpenTAP-LICENSE.txt](LICENSES/OpenTAP-LICENSE.txt). Third-party attribution is recorded in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

### Other third-party components

Other dependencies retain their own licenses and are not relicensed by CDPT's MPL-2.0 license. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for the OpenTAP notice and the categories of third-party components bundled with CDPT build outputs. 
