# CDPT 平台

[English](README.md) · **简体中文**

CDPT 是一个vibe coding的项目。它的最初建立只是尝试AI编程的边界，然而事实上AI的能力已经超过的我们团队的最初预期。于是便有了这样一个工程，用于和OpenTAP引擎一起，提供了测试开发需要的编辑器以及运行测试所需要的用户界面。
整个工程的开发过程中，工程师团队只是基于测试开发的经验，对项目定义了大致的框架，目标和边界，同时提供了相当一部分的黑盒测试以及有限的灰盒测试，编程的工作完全交由AI完成。开发过程主要使用了如下模型：
DeepSeek-V4.1-Flash
qwen3.8-flash-next
qwen4-35b-a3b

CDPT 的前端、后端、架构文档和实施记录统一放在本仓库管理。前端是 Vue 3 + Vuetify 单页应用；后端由 .NET 8 API、Runner 适配层和独立的 OpenTAP Host 进程组成，API 本身不引用 OpenTAP。源码和文档从本仓库统一发布。

## 仓库目录

| 路径 | 用途 |
|---|---|
| [CDPT.Backend](CDPT.Backend) | ASP.NET Core API、编辑/执行应用服务、Runner 适配、OpenTAP Host 与 .NET 测试 |
| [CDPT.Frontend](CDPT.Frontend) | Vue 3 + Vuetify 单页应用、静态 Node 代理、单元测试与浏览器测试 |
| [docs](docs) | 后端/前端架构与使用手册，每篇同时提供中英文 Markdown 与可离线打开的 HTML |
| [script/build.ps1](script/build.ps1)、[script/run.ps1](script/run.ps1) | 构建与运行入口；内部实现在 `script/internal/` |
| [README.md](README.md)、[README_CN.md](README_CN.md) | 英文与中文仓库总览、文档入口及构建运行说明 |
| [LICENSE](LICENSE) | CDPT 自有源码的许可证 |
| [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) | 第三方依赖声明与 OpenTAP 许可信息 |

## 构建与运行

仓库保存前后端源码、测试、文档，以及 `script/build.ps1`、`script/run.ps1` 两个入口脚本。脚本按自身位置定位仓库根目录，构建与运行产物统一放在仓库内的 `output/`：

| 路径 | 用途 |
|---|---|
| `script\build.ps1` | 统一构建入口：`-Target all`（默认）、`backend` 或 `frontend`。后端包含 SDK NuGet 包，前端包含类型检查与生产构建 |
| `script\run.ps1` | 启动或停止 Execution API、Authoring API 与前端（端口 5173 / 5215 / 5225） |
| `output\` | 生成的后端、前端、NuGet 包与本机运行状态，位于仓库根且已由 `.gitignore` 忽略 |

要求：Windows、PowerShell、已安装的 .NET SDK、Node.js/npm，以及可用的 OpenTAP 运行目录。脚本从自身位置推导仓库根，不依赖固定盘符或父目录名称。OpenTAP 是外部依赖，通过环境变量 `TAP_PATH` 或启动参数 `-TapPath` 提供；脚本不猜测默认安装位置。

```powershell
# 在仓库根目录执行；将占位符替换为本机的 OpenTAP 安装目录。
$env:TAP_PATH = '<OpenTAP install directory>'

# 编译后端、前端与 SDK NuGet 包（默认 -Target all，子进程继承 TAP_PATH）。
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\script\build.ps1 -Configuration Release -Mode multi

# 只构建一端。
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\script\build.ps1 -Target backend -Configuration Release
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\script\build.ps1 -Target frontend -Mode multi

# 只启动已编译产物：multi 模式暴露 5173 / 5215 / 5225。
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\script\run.ps1 -Mode multi

# 停止本脚本启动的服务。
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\script\run.ps1 -Stop
```

构建与运行产物位于仓库根下的 `output\`。`-Mode production|development|multi` 控制前端暴露的工作区。`run.ps1` 不编译源码；配置、账号、日志、测试日志、Artifacts 与 PID 位于 `output\runtime`，首次运行会生成随机 JWT 密钥和本机账号库。`output/` 已被忽略，不应提交，也不应直接包含在源码归档中。

可用启动参数调整外部路径：`build.ps1 -TapPath <OpenTAP目录> -BackendOutputDirectory <后端输出目录> -FrontendOutputDirectory <前端输出目录> -NuGetDirectory <NuGet输出目录>`；`run.ps1 -TapPath <OpenTAP目录> -BackendDirectory <后端输出目录> -FrontendDirectory <前端输出目录>`。`TapPath` 优先取 `-TapPath`，否则取 `$env:TAP_PATH`；输出目录不传时均位于当前仓库的 `output\`。

## 构建输出

| 路径 | 内容 |
|---|---|
| `output\backend\ExecutionApi`、`output\backend\AuthoringApi` | 两个 API；不包含 OpenTAP 引擎 DLL |
| `output\backend\Runner\net8`、`output\backend\Runner\net48` | 两套独立 Runner 与必要的 OpenTAP 入口程序集 |
| `output\frontend` | 编译后的 SPA 与自包含的 Node 静态/代理服务器，运行不依赖 Vite |
| `output\nuget` | 版本与后端一致的 `CDPT.DutContext.Contracts`、`CDPT.DutContext.Sdk` 包 |
| `output\runtime` | 本机密钥/配置、账号库、日志、测试日志、Artifacts 与 PID |

源码仓库不包含 `bin/obj/dist` 产物；构建通过 `--artifacts-path`、独立 Vite outDir 与输出目录完成。OpenTAP、第三方工位插件、浏览器和 Node 依赖缓存属于本机环境/工具链，不复制到源码仓库。

## 文档

| 主题 | 中文文档 | English documentation |
|---|---|---|
| 后端架构 | [Markdown](docs/backend/architecture_CN.md) · [HTML](docs/backend/architecture_CN.html) | [Markdown](docs/backend/architecture_EN.md) · [HTML](docs/backend/architecture_EN.html) |
| 后端使用手册 | [Markdown](docs/backend/user-manual_CN.md) · [HTML](docs/backend/user-manual_CN.html) | [Markdown](docs/backend/user-manual_EN.md) · [HTML](docs/backend/user-manual_EN.html) |
| 前端架构 | [Markdown](docs/frontend/architecture_CN.md) · [HTML](docs/frontend/architecture_CN.html) | [Markdown](docs/frontend/architecture_EN.md) · [HTML](docs/frontend/architecture_EN.html) |
| 前端使用手册 | [Markdown](docs/frontend/user-manual_CN.md) · [HTML](docs/frontend/user-manual_CN.html) | [Markdown](docs/frontend/user-manual_EN.md) · [HTML](docs/frontend/user-manual_EN.html) |

生成的 HTML 已随仓库保存。如需从 Markdown 重新生成：

```powershell
# 在仓库根目录执行。
python .\script\build-docs.py
```

## 许可证声明

### CDPT 自有源码

本仓库中 CDPT 自有源码采用 **Mozilla Public License 2.0（MPL-2.0）** 许可证。完整许可证文本见 [LICENSE](LICENSE)。

### OpenTAP 是独立第三方依赖

**OpenTAP 是独立的第三方项目和第三方依赖。** 它不属于 CDPT 自有源码，不由 CDPT 项目开发、维护、赞助或背书。

- 项目地址：<https://github.com/opentap/opentap/tree/main>
- 上游许可证：[Mozilla Public License 2.0（MPL-2.0）](https://github.com/opentap/opentap/blob/main/LICENSE.txt)
- OpenTAP 的版权及其他权利属于其原作者与贡献者，详见上游项目以及 [LICENSES](LICENSES) 中提供的上游许可证文本。
- CDPT **没有修改** OpenTAP 源码。构建过程只是把上游未修改的 `OpenTap.dll`、`OpenTap.Package.dll` 入口程序集复制到 Runner 输出目录，以便 Runner 加载本机安装的引擎。再分发这些二进制文件仍须遵守 OpenTAP 自身的 MPL-2.0 条款，包括保留许可与版权声明，并使接收者能够获得所分发 OpenTAP 版本的对应源码（Corresponding Source）。

最新的上游 OpenTAP 许可证文本（含其附带的其他声明）提供在 [LICENSES/OpenTAP-LICENSE.txt](LICENSES/OpenTAP-LICENSE.txt)；第三方组件归属声明见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

### 其他第三方组件

其他依赖保留各自的许可证，不会因为 CDPT 采用 MPL-2.0 而改变。OpenTAP 的版权与许可声明，以及随 CDPT 构建产物分发的第三方组件类别，见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
