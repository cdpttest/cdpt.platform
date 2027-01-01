# CDPT 后端架构

> 产品版本：**v0.0.1-alpha.1** · 更新：2026-12-31 · 事实基线：`CDPT.Backend/src`、`script` 当前工作树。
> 文档依据：`CDPT.Backend` 当前源码与运行配置（v0.0.1-alpha.1，2026-12-31）。本文按 C4 结构描述当前上下文、容器、组件、数据流与架构决策。

## 1. 文档定位与架构目标

CDPT（Common Development & Production Test Platform）把 **Authoring（编辑/调试）** 与 **Execution（生产执行）** 分成两个独立可部署的 API，共用一套账号库与 JWT 签名约定；只有 Runner Host 进程加载 OpenTAP 与工位插件，API 进程不引用 OpenTAP 程序集。

| 架构目标 | 落地手段 |
|---|---|
| API 引擎中立、缩小信任面 | `CDPT.Execution.Api`、`CDPT.Authoring.Api` 仅依赖 Contracts/Application/Infrastructure/Adapter；构建脚本检查发布目录不得出现 `OpenTap*.dll`、`CDPT.OpenTap*.dll` |
| 编辑与生产隔离 | 两个 API 进程、两个前端代理前缀（`/authoring-api`、`/execution-api`）；`run.ps1 -Mode production` 不启动 Authoring API |
| 工位兼容与插件可插拔 | Runner 双目标 `net8.0`/`net48`；核心通过通用 DTO 返回 Step/Annotation/ComponentSettings/结果表元数据，不引用可选测试库 |
| 运行可恢复、操作可审计 | 内存态 Session/Run + 幂等启动 + 页面租约；NLog 分业务/请求/外部/异常/调试五类文件；独立 TestLog 与 Artifacts 落盘 |
| 只读 DUT 快照 | DUT 信息经 lookup 票券绑定到 Run，Runner 将快照作为运行参数和结果元数据暴露；快照不可变并由 SDK 只读访问 |

## 2. 业务上下文（Context）

### 2.1 参与者与外部系统

| 角色/系统 | 关注点 | 与 CDPT 的交互 |
|---|---|---|
| 产线操作员 | 在工位完成 DUT 身份核对、启动测试、停止/观察结果 | 浏览器 Execution 页面；账号需 `Admin` 或 `ExecutionOperator`（远程认证模式） |
| 测试开发/工艺工程师 | 编辑 TapPlan、Bench Profile、ComponentSettings、参数与 Input/Output、在线 Debug | 浏览器 Development 页面；任意 CDPT 账号登录 Authoring |
| 管理员/运维 | 账号库、JWT 密钥、反向代理/ACL、插件部署、备份排障 | 编辑运行配置、部署 OpenTAP 插件、运行 `build.ps1`/`run.ps1` |
| OpenTAP 运行时与插件 | 执行 Step、解析 TapPlan、读写 Bench/ComponentSettings XML、发布结果表/日志 | 仅在 Runner Host 进程内加载；插件由现场安装到 OpenTAP 目录 |
| DUT 信息提供方 | 按 SN/产品编码返回不可变 DUT 快照 | 通过 `IDutInfoProvider` 适配；内置 `OperatorInput`（回显操作员输入）与 `Http`（可选 POST 到 MES/WebAPI） |
| 文件系统 | TapPlan、Bench Profile/ComponentSettings XML、Artifacts、TestLogs、日志、账号库 | API 与 Runner 经路径守卫受限访问；运行数据位于仓库内被 Git 忽略的 `output/runtime`，OpenTAP 数据由 `TAP_PATH` 指定 |
| 浏览器/反向代理 | 同源静态资源、REST/SignalR 代理、HTTPS 终止 | Node 静态代理（开发/多模式）或 Nginx（生产，模板不在本仓库） |
| 测试库（可选第三方 OpenTAP 插件） | 提供自定义 TestStep/结果表；可通过 NuGet 读取 `CDPT.DutContext.Sdk` | 是否安装不影响核心；CDPT 不静态引用、不伪造其组件或字段 |

### 2.2 关键质量属性

- **正确性**：终态由仓储 CAS 唯一决定；事件持久化/发布在 `RunCompleted` 之前排空；结果 `Display` 不参与 Pass/Fail/Inconclusive 判定。
- **安全性**：默认 `RemoteAuthenticated`；`JwtKey` 至少 32 UTF-8 字节、启动 fail-fast；本地受信模式强制回环绑定与请求来源防护；路径受限到配置根目录。
- **可用性**：单机单工位；页面刷新/断线在宽限期内可恢复正在运行的 Run；Runner 崩溃不拖垮 API。
- **可维护性**：引擎/插件无关的 DTO；API 与 Runner 以 JSON-line 协议解耦；无源码内 `bin/obj` 产物。

## 3. 容器架构（Container）

```text
Browser (Vue SPA)
  │ HTTP REST + SignalR WebSocket (same-origin)
  ▼
Node cdptServer.mjs :5173 (静态 + /execution-api、/authoring-api 代理)  或   Nginx HTTPS（生产）
  ├─ /execution-api ──► CDPT.Execution.Api  :5215  (net8.0)
  │                        ├─ Controllers + SignalR Hubs
  │                        ├─ Execution.Application/Domain/Infrastructure
  │                        ├─ CDPT.Auth (共享账号库/HS256 JWT)
  │                        └─ Runner.Adapter ── JSON-line/stdio ──► Runner.Host  (每个 Run 新进程)
  │                                                                   └─ OpenTAP + 工位插件
  │                                                                        └─ Artifacts / TestLogs / 结果发布
  └─ /authoring-api ──► CDPT.Authoring.Api  :5225  (net8.0)
                           ├─ Controllers + AuthoringWorkspaceService
                           ├─ AuthoringRunnerSession ── JSON-line/stdio ──► Runner.Host --mode authoring（每 Session 常驻）
                           ├─ RunnerSettingsClient ── JSON-line/stdio ──► Runner.Host --mode authoring（每 API 常驻的控制 Runner）
                           └─ OpenTap Environment/Agent-less: 不加载 OpenTap.dll
共享：output/runtime/data/users.bin（SQLite，账号库）；OpenTAP 目录（TapPlan/Bench/Packages/Plugins）；output/runtime/{artifacts,testlogs,logs}
```

### 3.1 运行单元与端口

| 运行单元 | 默认监听/位置 | 数量生命周期 | 职责 |
|---|---|---|---|
| 前端静态/代理服务 `server/cdptServer.mjs` | `http://127.0.0.1:5173` | 每部署 1 个；生产运行不依赖 Vite | SPA 静态资源、SPA fallback、`/health`、REST 与 WebSocket 代理到两个 API |
| `CDPT.Execution.Api` | `http://127.0.0.1:5215` | 1 个 | REST + 4 个 SignalR Hub、Execution 会话/运行/租约/查询/结果流、DUT lookup、设置查询/组件保存 |
| `CDPT.Authoring.Api` | `http://127.0.0.1:5225` | 1 个（`production` 模式不启动） | 登录、Authoring 会话/计划/步骤/参数/IO/Annotation/Debug、Bench/组件设置编辑 |
| `CDPT.Runner.Host`（net8.0） | `output/backend/Runner/net8/CDPT.Runner.Host.exe` | Execution：每 Run 新进程；Authoring：每 Session 常驻；控制 Run：每 API 常驻 | OpenTAP 执行/编辑/调试、设置元数据、结果表投影、TestLog 写入 |
| `CDPT.Runner.Host.Net48`（net48） | `output/backend/Runner/net48/CDPT.Runner.Host.Net48.exe` | 同 net8，二选一（`Runner:Runtime`/`AuthoringRunner:Runtime`） | 兼容 .NET Framework 4.8 工位插件；与 net8 共享同一套 Runner 源码与 `appsettings.json` |
| OpenTAP 安装目录 | `%TAP_PATH%` 或 `-TapPath`（必需） | 每工位 1 份 | TapPlan、Bench Profile、ComponentSettings、插件/包与依赖 |
| 账号库 | `output/runtime/data/users.bin` | 1 份（两 API 共用） | SQLite `users` 表；or 通过 `Auth:DatabasePath` 指定 |

### 3.2 端口/代理矩阵

| 入口 | 目标 | 说明 |
|---|---|---|
| `http://127.0.0.1:5173/` | 静态 SPA | `/execution`、`/development` 路由；`/tapplan-editor` 重定向 `/development` |
| `5173/execution-api/*` | `http://127.0.0.1:5215/*` | 去除前缀、保留 query；含 SignalR WebSocket upgrade |
| `5173/authoring-api/*` | `http://127.0.0.1:5225/*` | 同上；Authoring 无 SignalR |
| `5173/health` | Node 自身 | 200 `{status:"ok",service:"cdpt-frontend"}` |
| `5215/health`、`5225/health` | API 自身 | ASP.NET HealthChecks；`run.ps1` 轮询 |
| `/hubs/execution`、`/hubs/execution/events`、`/hubs/execution/results`、`/hubs/execution/logs` | Execution 同进程 | 均需 `ExecutionOperator` 策略；JWT 经 `access_token`（WebSocket 限制）或 Bearer；LocalTrusted 用 ownerToken capability |

## 4. 组件架构（Component）

### 4.1 后端项目与职责

| 项目 | 层/职责 | 关键点 |
|---|---|---|
| `CDPT.Contracts` | 引擎无关 DTO：Authoring、Execution、结果表 v2、设置/资源契约、路径守卫 | `ResultTableSnapshot`/`ResultCell`/`ResultDisplayColumn`/`ResultSemanticMeasurement`；`TapPlanPathGuard`、`BenchProfilePathGuard`、`WindowsPathConfinement` |
| `CDPT.Common` | 横切：错误中间件、相关 ID、请求日志、NLog 引导、CORS | `CorrelationIdMiddleware`（`X-Correlation-Id`）、`ExceptionHandlingMiddleware`（`{error,code}`；未处理异常返回 `internal_error` 诊断体） |
| `CDPT.Auth` | 共享账号存储与 JWT 签发/验证 | `SqliteAuthAccountStore`、`CdptTokens`、`JwtKeyValidator`；PBKDF2-SHA256 120,000 次；HS256；`OnMessageReceived` 仅 `/hubs` 接受 query token |
| `CDPT.Authoring.Domain/Application/Infrastructure/Api` | Authoring 会话、计划/Profile/设置代理、Debug | `AuthoringWorkspaceService`（会话字典 + 活动计划字典）、`AuthoringRunnerSession`、`AuthoringPlanStore`、`AuthoringProfileStore`、`SqliteAuthoringAuthService`、`AuthoringController` |
| `CDPT.Execution.Domain` | `Session`、`Run`、`RunEvent`、`RunLog` 状态模型 | `RunLaunchSpec` 保存启动快照；Run 释放 DUT 上下文于终态 |
| `CDPT.Execution.Application` | 用例服务、幂等/预留、租约、DUT lookup | `ExecutionService`（scoped，静态 `StartGate`）、`ExecutionLeaseManager`、`DutInfoProviderFactory`、`InMemoryDutInfoLookupStore` |
| `CDPT.Execution.Infrastructure` | 进程桥、事件泵、内存仓储、目录、清理 | `RunnerProcessBridge`、`ExecutionEventPump`、`InMemoryExecutionRepository`、`FileSystemExecutionCatalog`、`ArtifactRetentionService`、`RunTerminalFinalizer` |
| `CDPT.Execution.Api` | REST/Hub/认证/访问模式 | 单例 `ExecutionSessionOwnership`；`ExecutionAccessConfiguration`；`SignalRExecutionEventPublisher` |
| `CDPT.Runner.Adapter` | 引擎中立协议客户端与控制面 DTO | `RunnerControlClient`（60s 超时）、`RunnerSettingsClient`（类型化外观）、`RunnerCommandOptions` |
| `CDPT.Runner.Protocol` | Runner 命令/事件常量与 `RunnerEventEnvelope` | 执行命令 `run/abort/shutdown/ping`；事件 `planLoaded/stepStarted/stepFinished/result/log/runCompleted/runFailed/pong` |
| `CDPT.Runner.Host` / `.Net48` | 唯一加载 OpenTAP 的宿主 | `RunnerLoop`（执行，常驻但每 Run 由 API 启停）、`AuthoringLoop`/`AuthoringDebugger`/`PlanEditor`/`PluginCatalog`、`OpenTapEngine`、`CdptResultListener`、`ResultTableProjector`、`TestRunLog` |
| `CDPT.OpenTap` | OpenTAP 适配服务 | `OpenTapEnvironment`（Settings 根、Bench 激活与缓存失效、插件目录/解析器）、`BenchSettingsService`（通用 ComponentSettings 读写/回滚）、`OpenTapMetadata`（反射描述参数/资源） |
| `CDPT.DutContext.Contracts` | 纯数据契约（netstandard2.0，NuGet） | `DutContextSnapshot`、`DutInfoQuery`、`DutInfoLookupRequest/Response`、`DutContextContract`（schema 1.0、Run 参数名 `DutContext`/组 `CDPT`） |
| `CDPT.DutContext.Sdk` | 只读插件 SDK（netstandard2.0，NuGet `CDPT.DutContext.Sdk`） | `RunDutContext.For(TestPlanRun)` 与 `Required<T>`/`RequiredString`/`Optional<T>`/`TryGet<T>`；依赖 OpenTAP、System.Text.Json 8.0.5 |

### 4.2 Authoring 组件链

```text
AuthoringController (:5225, [Authorize])
  ├─ AuthoringWorkspaceService
  │    ├─ AuthoringRunnerSession ──每会话常驻 Runner.--mode authoring──► AuthoringLoop
  │    │                                                               ├─ PlanEditor（懒加载 Annotation、Step/参数/IO/Auto）
  │    │                                                               ├─ PluginCatalog（Step/资源类型）
  │    │                                                               └─ AuthoringDebugger（断点/暂停/单步/跳转/中止）
  │    ├─ AuthoringPlanStore ── TapPlanPathGuard（配置的 Tapplan 根）
  │    └─ AuthoringProfileStore ── RunnerSettingsClient（OpenTAP Bench XML）
  └─ RunnerSettingsClient（控制 Runner：settings.* / components / resultDisplay）
```

- **会话**：`POST /api/v1/authoring/sessions` 创建 `Guid` 并启动 Runner；`AuthoringRunnerSession` 串行化 stdin 写入、按 `requestId` 匹配 `commandResult`（超时 `AuthoringRunner.CommandTimeoutSeconds`，最小 5s；就绪超时 `ProcessStartTimeoutSeconds`）；Runner 退出会使该会话挂起请求失败并进入 `failed`，不影响 API。
- **事件**：Runner 异步事件（`stepStarted/stepFinished/result/log/debugState/breakpointHit/...`）按递增 `sequence` 缓存在 API 内存（最多 5000 条），前端以 `GET sessions/{id}/events?after=N` 串行轮询；`debugState` 同时更新会话当前/暂停 Step。
- **计划打开/保存**：`AuthoringPlanStore` 只允许配置根目录下的顶层 `.TapPlan` 文件名；`Save` 必须指向活动计划；`Save As` 必须使用不同文件名且目标不存在，原文件不变；扩展名可省略并由 API 自动补 `.TapPlan`，显式扩展名必须为 `.TapPlan`（大小写不敏感）；New/Open 要求显式 `.TapPlan`。失败码 `InvalidTapPlanName`/`InvalidTapPlanPath`/`TapPlanNotFound`/`TapPlanAlreadyExists`（400/404/409）。
- **Annotation 与参数/IO**：Annotation 节点由 Runner 依据 OpenTAP AnnotationCollection 能力（`Kind`、`Options`、`Members`、`CollectionRows`、`IsInput/IsOutput/IsInputReference` 等）通用描述；前端按能力渲染。写入按原始 Step 与字段路径跟踪 pending/error，失败保留草稿；响应只合并回发起的 Step。参数化复用 OpenTAP 动态成员（无 CDPT 参数表），Input/Output 使用 CDPT 自有选择器（不调用原生 AssignOutputDialog）。
- **Bench Profile**：`AuthoringProfileStore` 通过 Runner 读写 OpenTAP `Settings/Bench/<name>` 下的 XML（Instruments/DUTs/Connections），不是 JSON 文件；`BenchProfileName` 限制单路径段（禁止分隔符、`..`、保留名 `Profiles`/`CurrentProfile`、尾部点/空格、设备名），Runner 最终复核，返回 `InvalidProfileName`/`InvalidProfilePath`/`ProfileNotFound`（400/404）。保存失败时 `BenchSettingsService` 回滚缓存值/列表与 XML 快照。

### 4.3 Execution 组件链

```text
Execution Controllers/Hubs (:5215, ExecutionOperator 策略)
  ├─ SessionsController/ExecutionService
  │    ├─ IExecutionRepository = InMemoryExecutionRepository（唯一状态机与 CAS）
  │    ├─ IExecutionCatalog = FileSystemExecutionCatalog（TapPlan 文件扫描 + Runner Bench 元数据）
  │    ├─ IDutInfoLookupStore（内存票券） + DutInfoProviderFactory（OperatorInput / Http）
  │    ├─ IExecutionLeaseManager（ownerToken 哈希、grace 定时器）
  │    └─ IRunnerCommandBridge = RunnerProcessBridge
  │         ├─ 每 Run 启动一个 Runner 进程（--mode execution）
  │         └─ RunnerCommandWriter（单写者门，Run/Abort/Shutdown 串行）
  ├─ ExecutionEventPump（control/results/logs 三条有界 Channel + 消费者）
  │    └─ SignalRExecutionEventPublisher → events/results/logs Hubs
  └─ ArtifactRetentionService（HostedService：启动时 + 每 6h 清理过期 artifacts 目录）
```

- **每个 Run 一个 Execution Runner**：`RunnerProcessBridge` 生成 `artifacts/<sessionN>/<runN>` 目录，启动 Runner，等待 `pong`（`message=runnerReady`），再写 `run` 命令；终态后发送 `shutdown`、5s 内未退出则杀进程树。`Run` 命令携带 planPath、profileName、DutContext 快照（Runner 强制要求，缺失/非法/版本不符则 `runFailed`）、showLogs、minimumLogLevel、artifactsDirectory、selectedSteps。
- **事件通道**：Runner stdout 的 JSON-line 被分类映射为控制事件（`planLoaded/stepStarted/stepFinished` 等）、结果事件（`result`→`ResultPublished`，走结果 Hub）、日志事件（`log`→`LogLinePublished`，走日志 Hub）。`ExecutionEventPump` 三条 Channel 容量 2000/5000/5000（`FullMode=Wait`；只有日志流在写满时允许丢弃并计数 `DroppedLogs`），消费者分别按 50/75/200ms 窗口、最多 100 条批量持久化到内存仓储并发布会话/运行分组的批次；启动失败/正常终态在发布 `RunCompleted` 前 `WaitForRunDrainedAsync`（10s 屏障，超时由 `RunTerminalFinalizer` 将 Completed 降为 Failed 并写入 `EvidenceIncomplete` 说明）。
- **运行状态机**：`Created → Ready（选择 Profile+Plan 后） → Running → Completed/Failed/Terminated`（另有 `Paused`/`Aborting` 枚举）；`TryReserveRunAsync` 原子检查 session 存在、active run、selection version、幂等键/指纹；`TryMarkAbortingAsync` 保证操作员 Abort 与租约过期竞态只有先到者产生一次 Abort 日志/进度；`TryCompleteRunAsync` CAS 终态并释放 DUT 上下文。
- **暂停**：`POST .../pause-toggle` 对 OpenTAP Runner 是 no-op（`RunnerProcessBridge.TogglePauseAsync` 仅记录日志），不会改变 Run；UI 不提供 Execution 暂停控制。
- **重启语义**：API 重启后内存 Session/Run/事件/日志/幂等记录/租约/DUT 票券全部消失；正在运行的 Runner 因 stdin 关闭或 API 触发 Shutdown/Kill 而终止；`output/runtime/artifacts`、`testlogs`、NLog 与账号库保留。

### 4.4 结果表投影组件

| 组件 | 职责 |
|---|---|
| `CdptResultListener`（Runner Host） | OpenTAP `ResultListener`：Step 起止事件、`OnResultPublished` 发布**一张结果表一个事件**（避免逐行刷屏）；以 `resultId` 作为幂等标识；列空或行空则跳过；警告写入 TestLog 并随日志流发送 |
| `ResultTableProjector` | 把原生 `ResultTable` 投影为 v2 `ResultTableSnapshot`：`sourceColumns/sourceRows`（原始列、类型化单元）、`semanticMeasurements`（仅当存在 `Result name`+`Result value` 列时生成，按角色提取 Name/Value/Low/High/Unit/Verdict/Comment）、`display`（按 `Runner:ResultDisplay` 规则裁剪/重排后的列与行）；同时生成兼容字段 `LegacyResultRow` 列表与源列名 |
| `ResultDisplayOptionsLoader` | 仅在 Runner Host 进程读取 `appsettings.json` 的 `Runner:ResultDisplay`（严格校验：Default 仅 `standard-measurement`/`all`；表名/列名唯一、Source 必填非空、Title 非空等）；配置在 Runner 进程启动时加载 |
| `ResultTableProjector.DescribeDefaults` | 在任何结果表发布前向 API/前端描述“初始表头”：`Default=standard-measurement` 且配置了 `StandardMeasurement` 规则时按规则返回可识别标准列；否则默认六列（Name/Value/LowerLimit/UpperLimit/Unit/Verdict，省略 Comment）；`all` 模式返回空 Columns |
| `ExecutionView` 主表选择 | 首选第一张 `Display.Renderer=Measurement` 的 v2 表作为主表；否则使用 `settings.resultDisplay.columns`（来自 Runner 元数据）；再否则使用本地化旧六列兜底。其他非主表 schema 进入独立可展开通用结果区 |
| 前端 `executionResultLedger` | 以 `StepRunId`/`ResultId` 管理结果表；Repeat“仅显示最后周期”开启时以同一 Step 新 `StepRun` 退役旧 StepRun 及子树并拒绝迟到结果；关闭时保留全部历史；不修改后端、不做 value-hash 去重 |

**语义与显示分离**：隐藏 `Verdict` 列、重排列、给表或列改标题都不改变 `semanticMeasurements`、测量行 Pass/Fail、Step 终态或最终判定；`Display` 只是视图。标准表默认紧凑展示六列；自定义表按原生 `ResultTable.Name` 规则优先，标准测量表（OpenTAP 内每运行生成的 `StdResult<GUID>` 名）可被保留键 `StandardMeasurement` 命中；缺列产生警告并跳过，全部列缺失/规则无效时回退为显示全部源列。兼容字段 `result.rows` 仍由前端归一器处理；v2 事件以 `schemaVersion` 区分，禁止 v2 回退到兼容字段拼键。

### 4.5 设置/组件发现链

`RunnerSettingsClient` 是两 API 共享的强类型外观；每个 API 持有单例，惰性启动一个长驻控制 Runner（`--mode authoring`），以 `settings.*` 命令访问同一 `BenchSettingsService`。该服务通过 `PluginManager.GetPlugins<ComponentSettings>()` 动态枚举非抽象、非泛型打开的组件类型，排除 `Bench` 分组与 `OpenTap.AuthenticationSettings`；`ListComponents` 只列已有 XML 存档文件且可实例化的类型，`ListAvailableComponents` 列已加载 DLL 发现但尚无 XML 存档的类型（供 Development “添加组件”）。`GetComponent` 用反射返回通用 `Parameters/Items/ItemTypes/Diagnostics/FilePath`；列表型组件支持项增删与资源引用；保存时对缓存与 XML 做快照并在失败时回滚。Execution API 只暴露 `GET /settings/components`、`GET/PUT components/{typeName}`；Authoring API 额外提供 available/create/delete/bench 增删。可选测试库的 ComponentSettings 与其他插件组件一样由通用目录发现，由用户显式编辑或保存；未安装时不出现在菜单中，其余功能不受影响。

## 5. 关键流程

### 5.1 Authoring：登录 → 会话 → 计划编辑/保存

1. `POST /api/v1/auth/login`（Authoring API，匿名）校验共享 SQLite 账号，签发 `aud=cdpt-authoring`、`iss=Auth:Issuer`、`role` 声明的 HS256 JWT（有效期 `Auth:TokenHours`，最小 1h，ClockSkew 1 分钟）。
2. 前端创建 Authoring Session（`POST /api/v1/authoring/sessions`），API 启动该会话的 Runner（`--mode authoring`，含 `--tapplan-dir`、可选的 `--plugin-dir`（`PackageDirectory` 与 `PluginDirectories` 中存在的目录）），等待 `ready` 后返回。
3. 列表/概览：`GET plans` 读取目录内顶层 `.TapPlan`（跳过越界条目）；`GET settings` 经控制 Runner 返回当前 Bench Profile、Profile 列表、组件摘要、结果表默认列。
4. 打开计划：前端只发 `fileName`；API 先 `TapPlanPathGuard.ResolveExistingPath` 复核，再经 Runner `loadPlan` 得到 `AuthoringPlanDocument`（含 Steps 树、懒加载的 annotations、parameters、inputOutput、issues/warnings）。若计划引用当前未安装插件的 Step，返回非致命 issues/warnings 并在 UI 提示。
5. 编辑：Step 增删/移动/复制粘贴（Ctrl+C/V/Delete）走 Runner 命令；Step 属性与参数在点击“应用 Step”后经 `applyStep` 提交（`setParameter` 也可直接调用）；Annotation 写入走 `setAnnotation`/`setMultiAnnotation`，按 Step+字段串行；参数化/解绑/删除走 `parameters*`；Input/Output 绑定/解绑/Input<T> 引用走 `input-output/*`。所有写操作返回最新 `AuthoringPlanDocument`，前端按 Step 合并并标脏。
6. 保存/另存：API 复核路径后转发 Runner `savePlan`；保存失败保持 dirty，Debug 启动前若 dirty 会先保存且保存失败不启动；Debug 必须针对当前活动计划文件。

### 5.2 Authoring Debug 与 DUT 上下文

`POST sessions/{id}/debug/start` 接受 `fileName/profileId/breakpoints/mode(run|single)/stepId`；API 校验计划为活动文件后经 Runner `debugStart`。Runner 的 `AuthoringDebugger` 使用 OpenTAP `TestPlan.BreakOffered` 同步回调实现断点/暂停/继续/单步/跳转/中止，并通过 `debugState`/`breakpointHit`/`stepStarted`/`stepFinished`/`result`/`log`/`runCompleted` 事件回报。Debug 上下文来自 Runner 部署级 `Runner:RunContext:AuthoringDebug`：仅当 `UseConfiguredContext=true` 时，Runner 在 Debug 启动时解析并校验 `Context`（要求 `schemaVersion=1.0`、非空 `snapshotId/serialNumber/productCode/source`、ISO-8601 `retrievedAt`、`upstreamRevision` 为字符串或 null、`attributes` 为对象），校验失败仅阻止 Debug 启动，不影响普通执行；启用后该快照通过 `RunContextApplier.ApplyRunParameters(planRun, ctx)` 写入 `TestPlanRun.Parameters`（键 `DutContext`/组 `CDPT` 及 `SerialNumber`/`ProductCode`），不写入任何 DUT 资源、Bench XML 或 ComponentSettings。默认 `UseConfiguredContext=false`，不注入任何 DUT 信息。Execution 始终从 lookup 绑定快照，不读取 Authoring Debug 配置。

### 5.3 Execution：DUT lookup → 幂等启动 → 三路流

1. **启动前查询**：`POST /api/v1/dut-info/lookups` 要求 `SerialNumber`/`ProductCode` 非空且各 ≤256 字符，经 `DutInfoProviderFactory` 解析 `Execution:DutInfo:Provider`（内置 `OperatorInput` 与可选 `Http`）；快照需回显一致的 SN/ProductCode；票券 TTL 为 `LookupTtlSeconds`（钳制 1..86400s）。失败码：`dut_provider_unavailable`(503)、`dut_provider_invalid_response`(502)、`dut_query_invalid`(400)。
2. **启动请求**：`POST /api/v1/sessions/{id}/runs` 要求携带 `DutLookupId`（HTTP 宿主始终启用 provider 栈；缺失返回 400 `dut_lookup_required`）。API 先校验票券存在/未过期/未被绑定；若请求同时带 SN/ProductCode 且与快照不一致返回 400 `dut_context_mismatch`；票券被消费返回 409 `dut_lookup_consumed`，过期返回 410 `dut_lookup_expired`，不存在 404 `dut_lookup_not_found`。`StartRunRequest` 还包含 `IdempotencyKey`、`ShowLogs`、`LogLevel`、可选 DUT 属性（LotNo/StationType/TesterId/ProductRevision/WorkOrderNo/SwVersion/SlotId/Comment）。
3. **规范化与指纹**：文本 Trim；空 LogLevel→`Information`；空的 ProductRevision/WorkOrderNo/SwVersion/SlotId→`N/A`；指纹 SHA256 覆盖 session 当前 planId/profileId、SN/ProductCode、DUT 属性、showLogs、logLevel、dutLookupId、selectedSteps 列表（不包含 idempotencyKey 本身）。相同 session+key+指纹重放返回原 Run；同 key 不同指纹或 Run 丢失返回 409 `idempotency_conflict`。
4. **预留与绑定**：静态 `StartGate` 串行所有启动；`TryReserveRunAsync` 在仓储锁内检查 Session 就绪（需已选 Plan 和 Profile）、无 active run、SelectionVersion 一致；成功后把 Run（`RunLaunchSpec` 含 DUT 快照）写入仓储并 `session.BeginRun`，再 `dutLookups.Bind(lookupId, runId)`（票券仅保留身份，清空 attributes/upstreamRevision，完整快照只存在活动 Run）。selection 在解析期间变化最多重试一次，否则 409 `session_selection_changed`。
5. **启动 Runner**：`LaunchReservedRunAsync` 写入“Run started…”日志、发布 `RunStarted`，调用 `RunnerProcessBridge.StartRunAsync`。若启动失败，经 `ExecutionEventPump.TryFailStartAsync` 以 CAS 将 Run 置为 Failed/Fail，追加 Error 日志并发布 `ErrorRaised`/`RunCompleted`；`StartRunAsync` 不因请求的 CancellationToken 取消已接受启动（内部使用 `CancellationToken.None`）。
6. **执行**：Runner `OpenTapEngine` 先 `ActivateBenchProfile(profileName)`（写 `CurrentProfile` 并强制失效 Instrument/DUT/Connection 缓存以读取最新 XML），加载 TapPlan，应用 `selectedSteps`（按稳定 Step Id 或精确规范路径匹配；复合 Step 自动包含后代；祖先保留为容器；未选中分支禁用；原始禁用 Step 不会因选择而启用；匹配 0 个则 `runFailed`），发布 `planLoaded`（总数=叶子 Step 数）；组装监听器：`RunContextPreparationListener`（校验/发布只读快照）、`CdptResultListener`（Step 事件与结果表）、`ResultSettings.Current` 中已启用且资源属性齐全的监听器（缺失资源的监听器跳过并告警）；`TestPlanRun` 带 `CDPT` SerialNumber/ProductCode 结果元数据；`plan.ExecuteAsync` 成功后按 `Verdict` 映射：Pass→Completed/Pass，Fail→Failed/Fail，Aborted→Terminated/Abort，Error→Terminated/Abort，Inconclusive→Completed/Inconclusive；取消→Terminated/Abort；异常→`runFailed`。
7. **事件/终态**：Runner 完成事件/运行失败进入桥的 `CompleteRunAsync`；它调用 `TryCompleteRunAsync` CAS 唯一终态，发布 `RunCompleted` 前等待事件泵排空（10s），否则改写错误；若没有 Runner 完成事件（stdin/进程意外退出、异常终止），`OnRunnerExitedAsync` 补齐 `ErrorRaised` 并以 Terminated/Abort 结束。
8. **运行看门狗**：`RunTimeoutSeconds` 是“无 Runner 活动”的最长间隔（不是总时长上限）；超时后强制失败（Failed/Fail，`Run timed out after N seconds without runner activity.`）并杀 Runner。`ProcessStartTimeoutSeconds` 控制就绪等待；`CommandTimeoutSeconds` 仅 Authoring Runner 用；`AbortTimeoutSeconds` 控制优雅中止等待后强杀。

### 5.4 页面租约、所有权与断线

- **创建 Session**：`POST /api/v1/sessions` 在 RemoteAuthenticated 下要求已认证且为 operator，返回 `sessionId` 与一次性显示的 `ownerToken`（32 随机字节 Base64Url）；后端保存其 **SHA256 哈希**。`ExecutionSessionOwnership` 以 JWT `sub` 映射 Session；后续 REST 请求（SessionsController 过滤器）要求该 sub 为 owner（LocalTrusted 则校验本地 capability 中的 `cdpt:session_id`）。
- **所有权**：前端为每个 Session 获取浏览器 Web Lock（`cdpt.execution.session.<sessionId>`），避免重复标签页争抢；SignalR `ExecutionHub.ClaimLease(sessionId, ownerToken)` 用常量时间哈希比较认领连接；重连时同 token 重新认领会递增 generation 并取消旧宽限计时器，旧连接之后断开不会误触发中止。
- **宽限中止**：`ExecutionLease:GracePeriodSeconds`（默认 8，内部钳制最小 0.1s）内重连可恢复；超时后仅对当前活动 Run 执行 `TryMarkAbortingAsync`（若尚未终态），发布 `RunProgress{state:"Aborting",reason:"lease-expired"}` 并追加 Warning 日志，然后 `AbortAsync` 该 Run。显式 `DELETE /sessions/{id}`（退出登录/Close）会 `ShutdownAsync` 该 session 的所有 Run 后删除状态；`AbortRun` 仅中止指定 Run；二者与断线宽限语义不同。
- **显式停止**：`AbortRunAsync` 先 CAS 标记 Aborting（重复调用幂等，重试仍向 Runner 发送 abort），再 `RunnerProcessBridge.AbortAsync`：若 run 命令尚未写出则直接杀启动器并终止；否则写 `abort` 命令并等待完成，超时则杀进程并以 Terminated/Abort 结束。Runner `OpenTapEngine` 取消后发出 Terminated/Abort 的 `runCompleted`。
- **断线恢复**：前端持久化（sessionStorage）session/ownerToken/pending start/runtime run；SignalR 断线期间/之后通过 `status`、`snapshot`、`results`、`logs` REST 轮询补齐；`RunSnapshotResponse` 重放 `PlanLoaded/StepStarted/StepFinished` 事件重建步骤状态，并返回 `lastControlSequence/lastResultSequence/lastLogSequence` 及最近 100 条日志。执行期间前端每秒轮询 status，SignalR 重连后同步 snapshot。

## 6. 数据所有权与状态

| 状态/数据 | 所有者 | 生命周期/存储 | 重启/丢失影响 |
|---|---|---|---|
| 用户账号（username/password_hash/salt/role/created_at） | `CDPT.Auth.SqliteAuthAccountStore`（两 API 共享） | `Auth:DatabasePath` 指定文件；`run.ps1` 默认 `output/runtime/data/users.bin`；首次缺失时由启动器初始化 | 持久；删除/替换文件即替换账号；源仓不发布运行库（构建输出可能复制源目录遗留 `users.bin`，运行应依赖 `Auth__DatabasePath`） |
| Authoring Session + 常驻 Runner | `AuthoringWorkspaceService`（进程内 `ConcurrentDictionary`） | API 生命周期；`DELETE` 或 API 停止时结束 Runner；页面卸载时前端尽力 `DELETE` | API 重启后全部失效，需重新创建会话/打开计划 |
| Authoring 活动计划指针、事件缓冲（≤5000） | `AuthoringWorkspaceService` / `AuthoringRunnerSession` | 进程内；事件仅当前会话 | 重启后丢失，磁盘 TapPlan 保留 |
| Execution Session、Run、idempotency 记录、RunEvent、RunLog | `InMemoryExecutionRepository`（锁保护、脱离副本） | 进程内；`DeleteSession` 级联删除；Run 不自动过期 | API 重启丢失全部运行历史/结果/日志/幂等状态；磁盘 Artifacts/TestLogs 仍可人工查阅 |
| 活动 Run 的 DUT 上下文快照 | `Run`（`RunLaunchSpec`），终态 `ReleaseDutContext` | 仅活动 Run 内存中；lookup 票券绑定后只留身份；`InMemoryDutInfoLookupStore` 的未绑定票券按 TTL 过期清理 | API 重启后 lookup 票券与 Run 均失效；需重新 lookup |
| 租约 ownerToken 哈希、连接 generation、Session 所有者映射 | `ExecutionLeaseManager` / `ExecutionSessionOwnership` | 进程内；Session 删除时移除 | 重启后旧 token 失效；页面收到 401/拒绝后重建 |
| Runner 进程 | `RunnerProcessBridge`（每 Run）/ `AuthoringRunnerSession`（每 Authoring 会话）/ `RunnerSettingsClient`（每 API 的控制 Runner） | 子进程；Run 终态后销毁；API 停止时尽力 Shutdown/Kill | 孤立 Runner 可能被下一次? 后端无重连；由 API 退出钩子处理 |
| TapPlan 文件 | 文件系统 `%TAP_PATH%\Tapplans`（配置可改） | 顶层 `.TapPlan`；保存/另存原子性由 OpenTAP 保存；不受 API 重启影响 | 磁盘持久；路径守卫阻止越界/链接/非顶层 |
| Bench Profile 与 ComponentSettings | OpenTAP `%TAP_PATH%\Settings\Bench\<name>`（XML）与 `%TAP_PATH%\Settings\*.xml` 等 | 由 OpenTAP 组件保存；控制 Runner 每次读取最新；Bench 保存失败回滚 XML/缓存 | 磁盘持久；修改后现有 Execution Runner 在下一次激活 Profile 时 `Invalidate` 读取新值 |
| 结果 Artifacts | Runner 按 `Runner:ArtifactsDirectory` + `<sessionN>/<runN>` 目录产生（执行附带的引擎/OpenTAP 文件） | 磁盘；`ArtifactRetentionService` 启动时与每 6h 删除“目录内最新写入时间”早于 `ArtifactsRetentionDays` 的**一级子目录**；≤0 禁用 | 持久（受保留期清理）；不影响内存结果读取 |
| 每个 Run 的 TestLog | Runner `TestRunLog`（`Runner:TestLogDirectory` + 文件名模式） | 每次运行一个独立 UTF-8 文件；header 写 Session/Run/SN/Product/Plan/Profile/PID；含 engine/step/result/OpenTAP 日志；无扩展名时自动补 `.log`；同名自动追加 `_2.._999` 或 GUID | 持久；文件名 token：`{SN}`/`{SerialNumber}`、`{ProductCode}`/`{Product}`、`{RunId}`、`{SessionId}`、`{Timestamp}`/`{Time}`（`yyyyMMdd_HHmmss_fff`），未知 token 原样保留，SN 等中的非法文件名字符替换为 `_`；目录不可写时静默降级（stderr 提示） |
| NLog 服务日志 | 每进程 nlog.config（源码 `${basedir}/../Logs/<服务>`，构建改写为 `output/runtime/logs/<authoring / execution / runner>`） | 每日 `business-*`/`request-*`/`external-*`/`exception-*`/`debug-*` 五类文件；`archive/` 按 2 MiB 或按日滚动，Sequence 编号，最多 10 个归档 | 持久；runner 两 runtime 共用日志目录 |
| 前端状态 | 浏览器 `sessionStorage`/`localStorage`/Pinia | 见前端架构文档；JWT/ownerToken/Authoring token 每标签页；Repeat 偏好每浏览器 | 不参与后端状态；Repeat 仅本地显示 |

**一致性**：仓储单一锁 + CAS 保证 Session/Run 状态迁移线性化；事件顺序由泵分配的全局递增 `Sequence` 标识（不是跨流全局排序保证）；`RunCompleted` 发布在所属 run 的已接受事件排空之后（有界 10s）。幂等记录与 Run 同锁写入，删除 Session 时一并清理。

## 7. 安全与信任边界

```text
[浏览器] --HTTPS/同源--> [反向代理/Nginx 或 Node 代理] --HTTP 回环--> [Execution API :5215] --stdio--> [Runner 子进程] --进程内--> [OpenTAP/插件]
[浏览器] --HTTPS/同源--> [反向代理/Nginx 或 Node 代理] --HTTP 回环--> [Authoring API :5225] --stdio--> [Authoring/控制 Runner] --进程内--> [OpenTAP/插件]
```

| 边界/控制 | 实现 |
|---|---|
| 默认远程认证 | `Execution:AccessMode=RemoteAuthenticated`：Execution 的 `/api/v1/*`、四个 Hub 均要求 `Admin`/`ExecutionOperator`；`/api/v1/execution/access` 与 `/access/login`、`POST /api/v1/sessions` 为匿名入口（CreateSession 内部校验认证/角色）；Authoring 全部接口（除登录）要求任意有效 JWT |
| 本地受信模式（仅 Execution） | 必须显式 `Execution:AccessMode=LocalTrusted`；启动时校验全部 Kestrel 端点（含 `urls`）为回环、CORS 白名单仅回环 origin，否则抛异常拒绝启动；此模式不签发用户 JWT，不读用户账号；`GET /access` 对外仅回环；页面以每会话 32 字节随机 ownerToken 作为能力；中间件校验对端 IP 回环、Host 回环、Origin（若有）回环、`Sec-Fetch-Site != cross-site`，非只读 `/api`、`/hubs` 请求必须带 `X-CDPT-Local-Request: 1`（或 `/hubs` 的 `X-Requested-With: XMLHttpRequest`），否则 403 `LocalTrusted request rejected by the loopback request guard.`；前端 SignalR 与调度请求自动带对应标记；Authoring 无 LocalTrusted |
| JWT | HS256；`Auth:JwtKey` 至少 32 UTF-8 字节，Authoring 启动即校验，Execution 在非 LocalTrusted 认证注册时校验；`Issuer` 默认 `CDPT`；audience 分别为 `cdpt-authoring`/`cdpt-execution`（两 API token 不可混用）；过期/签名/算法/签发者/受众均校验；ClockSkew 1 分钟；claims `sub/name/role/jti`；`MapInboundClaims=false` |
| 令牌存储 | 浏览器 Execution JWT 存 `sessionStorage`（键 `cdpt.execution.access.v1`）；Authoring token 存 `sessionStorage`（`cdpt.authoring.token`）；LocalTrusted 能力仅内存/恢复用 sessionStorage 运行态；不写日志/URL；登出清理本地并调用 DELETE session（Execution） |
| 账号存储 | SQLite（`users` 表），PBKDF2-SHA256 120,000 次、16 字节随机盐、32 字节哈希、固定时间比较；账号库由运维在运行目录维护（本仓库无用户管理 UI/API）；`users.bin` 为本地运行资产，不随源码发布 |
| 代理信任边界 | Node 代理仅监听 `CDPT_FRONTEND_HOST` 默认 `127.0.0.1`；代理只转发 `/execution-api`、`/authoring-api` 前缀；静态路径 URL 解码后必须落在 SPA 根内（否则 403）；生产由 Nginx 仅暴露前端与两个 API 前缀并施加 ACL；API 默认只绑定回环 |
| CORS/AllowedHosts | `Cors:AllowedOrigins` 为空表示不允许跨源浏览器访问（同源不受影响）；配置必须是无路径/查询/片段的绝对 http(s) origin，否则启动抛 `Cors:AllowedOrigins contains an invalid origin '...'`；`AllowedHosts` 为 ASP.NET Core HostFiltering 设置（默认 `*`，生产建议收紧） |
| 文件与路径边界 | `TapPlanPathGuard`：仅配置 Tapplan 根下**顶层** `.TapPlan` 文件，拒绝目录分隔符/绝对路径/`..`/非法字符/Windows 保留设备名/尾部点或空格；使用 Win32 `GetFinalPathNameByHandle` 规范化并拒绝 reparse point/junction 与指向根外的链接；保存/另存/打开/运行前分别校验。`BenchProfilePathGuard`：Profile 名必须是 `Settings/Bench` 的直接子目录的单段名称，拒绝保留名 `Profiles`/`CurrentProfile`、链接/重解析点及越界路径；列表跳过非法旧条目。Runner 自身再次用 `TapPlanPathGuard` 校验收到的绝对计划路径。`AuthoringPaths:FilePathRoots` 限制服务端文件/目录浏览器的可枚举根（默认仅 `%TAP_PATH%`），但路径参数校验不限于这些根 |
| DUT/上下文边界 | DUT 查找结果只以不可变 `DutContextSnapshot` 传递；运行参数与结果元数据承载标识，快照在 Run 终态释放；插件经只读 SDK 读取 `TestPlanRun.Parameters`（`DutContext`/`CDPT`）；Debug 上下文同样只写运行参数，且默认禁用 |
| 运行/日志边界 | Runner stdout 独占为 JSON-line 协议，OpenTAP/插件写入控制台的任何内容被重定向到 stderr（由 API 桥以 Debug 级记录）；Runner 由 API 拉起的子进程树在终态/Abort 超时/启动失败时被 Kill(entireProcessTree) |
| 观测/错误 | 每个 HTTP 响应回写/透传 `X-Correlation-Id`；未处理异常返回 `{error,errorCode?,code,detail,correlationId,timestamp}`（预期业务异常为 `{error,code}` 并由全局中间件映射状态码）；认证失效在前端降级为紧凑登录卡片，不弹原始错误大横幅 |

## 8. 部署拓扑

### 8.1 仓库与产物布局

下图中 `<repo>` 表示 CDPT 源码仓库，`<TAP_PATH>` 表示独立安装的 OpenTAP；具体盘符和目录名由检出位置与部署环境决定。`output` 位于仓库内并被 `.gitignore` 排除，脚本按自身位置推导仓库根，也支持在启动时用 `-TapPath`、`-BackendDirectory`、`-FrontendDirectory` 和输出参数覆盖。

```text
<repo>\
├─ CDPT.Backend\                后端源码
├─ CDPT.Frontend\               前端源码
├─ docs\                        中文/英文架构与使用文档
├─ script\                      构建、启动与发布脚本
├─ README.md                     英文仓库总览
├─ README_CN.md                  中文仓库总览
├─ LICENSE                       CDPT 自有源码许可证（MPL-2.0）
├─ LICENSES\                     OpenTAP 等第三方许可证副本
├─ THIRD_PARTY_NOTICES.md        第三方组件声明
└─ output\                      Git 忽略的构建与运行产物
    ├─ backend\ExecutionApi\    net8 API+配置+nlog.config（不得含 OpenTap*.dll / CDPT.OpenTap*.dll）
    ├─ backend\AuthoringApi\
    ├─ backend\Runner\net8\     执行/编辑/控制 Runner，appsettings.json（与 net48 同源）、nlog.config、DutContext DLLs
    ├─ backend\Runner\net48\
    ├─ frontend\                编译后的 SPA + server\cdptServer.mjs
    ├─ nuget\                   CDPT.DutContext.Contracts.<ver>.nupkg、CDPT.DutContext.Sdk.<ver>.nupkg（版本取 Directory.Build.props 的 Version）
    └─ runtime\                 本机状态：appsettings.Local.json（JWT 密钥等）、data\users.bin、artifacts\、testlogs\、logs\{authoring,execution,runner}\、pids\

<TAP_PATH>\                   外部 OpenTAP 运行时：OpenTap.dll、OpenTap.Package.dll、Settings\Bench、Packages、Tapplans、Dependencies
```

### 8.2 环境划分

| 环境 | 启动方式 | 暴露进程 | 说明 |
|---|---|---|---|
| 本机开发/多模式（默认） | `script\run.ps1 -Mode multi` | Execution 5215、Authoring 5225、前端 5173 | 仅回环；适合开发/演示；不编译源码 |
| 生产（Execution-only） | `run.ps1 -Mode production` | Execution 5215（若配置）+ 前端 5173；**Authoring API 不启动** | 前端 `VITE_APP_MODE=production` 隐藏 Development 入口并重定向 `/development` |
| 开发（Authoring-only） | `run.ps1 -Mode development` | Authoring 5225 + 前端 5173；Execution 不启动 | 前端 `VITE_APP_MODE=development` 重定向 `/execution` |
| 现场 HTTPS | 运维部署 Nginx（不在本仓库） | Nginx 443 → 前端/静态或 Node 代理；两 API 仅回环/受控内网 | 需运维提供证书、ACL、服务托管、日志轮转；`LocalTrusted` 只允许回环访问并必须由 ACL 阻止远程 |
| Runner runtime 选择 | `Runner:Runtime`、`AuthoringRunner:Runtime` 固定为 `net8` 或 `net48` | 二者必须与已构建的 Runner 目录一致 | 切换后需重启 API 进程；`net48` 与 `net8` 共用 `Runner.Host/appsettings.json`（linked 复制）与同一 `nlog.config` 结构（构建复制到 net48 输出） |

部署注意：两 API 使用的 `TAP_PATH`/`CDPT_PATH` 必须指向同一运行布局（`CDPT_PATH` 指向 `output/backend`，`Runner:Runtimes` 与之一致）；`ExecutionPaths` 与 `AuthoringPaths` 的 Tapplan/Profile/Package/Settings 根应指向同一套 OpenTAP 目录，否则 Execution 看不到 Authoring 保存的文件；`run.ps1` 通过进程环境把同一份 `Auth:JwtKey` 注入两个 API，手工启动时必须自行保证一致（否则跨 API 令牌不可用）。

## 9. 架构决策（ADR）与理由

| ADR | 决策 | 理由 | 代价/后果 |
|---|---|---|---|
| ADR-001 | API 引擎中立，OpenTAP 只在 Runner 进程 | API 崩溃/升级与工位插件解耦；缩小攻击面；API 输出不得含引擎 DLL（构建校验） | 所有设置/结果元数据必须经 JSON-line 控制/执行 Runner 往返，多一层进程与超时；控制 Runner 每 API 常驻 |
| ADR-002 | 编辑器由 Annotation 能力驱动，而非按 Step 类型硬编码 | 任意 OpenTAP 插件自动可编辑；新增插件不需改前端/API | 前端必须忠实渲染通用 annotation 模型；复杂插件自定义控件退化为通用集合/菜单 |
| ADR-003 | 参数复用 OpenTAP 动态成员，不建设 CDPT 参数表 | 与 TapPlan 保存语义、作用域和类型一致；避免双向同步 | 参数/绑定信息来自 Runner；参数化逻辑依赖 OpenTAP 版本行为 |
| ADR-004 | 执行流拆为 Control/Results/Logs 三路 | 高吞吐结果/日志不阻塞控制事件；不同订阅者互不拖累；日志允许丢弃而控制/结果不丢 | 需全局序列号与每流 lastSequence；跨流顺序不严格；`RunCompleted` 需排空屏障（10s） |
| ADR-005 | Execution 运行状态使用进程内仓储 + CAS | 单机低延迟、实现简单、状态迁移原子；重启即清空符合工位临时状态 | 不跨实例/不持久化；API 重启丢运行历史；扩展多实例需外部存储（未实现） |
| ADR-006 | Authoring 始终 JWT；Execution 默认 JWT，可选 `LocalTrusted` | 远程生产必须具备身份；单机离线工位可在无账号体系时运行 | LocalTrusted 需严格回环+来源防护与 ACL；两种模式前端流程不同；不支持跨标签接管 |
| ADR-007 | 同时支持 `net8.0` 与 `net48` Runner，共享源码 | 兼容遗留 .NET Framework 工位插件，同时支持现代 NuGet 插件 | 双份发布与依赖差异（net48 需显式 System.Text.Json）；共享配置文件；net48 兼容性需现场验证 |
| ADR-008 | Input/Output 使用 CDPT 自有选择器与绑定命令，不调用原生 AssignOutputDialog | 可在浏览器中跨插件提供一致、可诊断的候选/作用域/类型兼容信息 | 与 OpenTAP UI 不同的交互；绑定逻辑需 Runner 端 InputOutputSupport 维护 |
| ADR-009 | TapPlan 仅允许配置根目录顶层文件名与受控 Save As | 防路径穿越、junction/链接逃逸与误覆盖；明确 Save/Save As 语义 | 不支持子目录计划；Save As 不能覆盖；非法文件名被拒绝而非修正；仅 Windows 路径守卫 |
| ADR-010 | Bench Profile 单路径段名称 + 规范化目录 containment | 阻塞路径穿越/保留名/链接；API 与 Runner 共用同一目录解析 | 名称限制较多；旧非法目录在列表中隐藏；运营需按规则迁移 |
| ADR-011 | DUT 上下文用“不可变快照 + 一次性 lookup 票券 + Run 绑定” | 操作员确认过的 DUT 数据在启动时不被篡改、可审计、单次使用；插件只读消费；与可选测试库/ComponentSettings 无关 | lookup 需先于启动且默认 300s 过期；API 重启票券丢失；内置 OperatorInput/Http，其他来源需注册 IDutInfoProvider |
| ADR-012 | 结果表 v2：保留原始列/行 + 语义测量 + 可配置显示投影，并过渡性保留旧 rows | 显示列变化不能改变业务判定；任意插件表都能通用展示；前端初始表头来自 Runner 元数据 | 事件体更大；需维护 v2+legacy 兼容；ResultDisplay 配置错误会阻止 Runner 启动（严格校验） |
| ADR-013 | 组件设置与测试库完全动态、由插件元数据驱动 | 可选测试库可独立安装/卸载；核心可独立构建运行；避免把站点私有类型写进核心 | 未安装对应测试库时，其组件不出现在 Settings 菜单中，其他功能不受影响 |
| ADR-014 | 每 Run 独立 Runner 进程（Authoring 每会话常驻、控制面单独常驻） | 运行隔离、崩溃不污染其他 Run、参数/资源状态干净；Authoring 常驻保障低延迟编辑 | 每 Run 有进程启动/OpenTAP 初始化开销；控制 Runner 常驻占用；资源占用与进程清理需监控 |
| ADR-015 | 账号会话库共享 SQLite；密码 PBKDF2；JWT HS256 | 单机零外部依赖；两 API 共享账号但 audiences 隔离；密钥可放本地运行配置 | 无集中账号管理/轮换 API；多实例写 SQLite 需谨慎；JWT 撤销依赖过期与本地清理（无黑名单） |

## 10. 约束、已知限制与风险

| 领域 | 约束/限制 | 缓解/建议 |
|---|---|---|
| 平台 | 路径守卫使用 Win32 API，非 Windows 平台抛出 `PlatformNotSupportedException`；Runner 目标为 net8/net48，部署面向 Windows | 仅在 Windows 工位运行；跨平台需重写路径 containment |
| 状态持久性 | Session/Run/RunEvent/RunLog/idempotency/lease/DUT 票券仅在 API 进程内存；API 重启丢失；多实例无法共享 | 单实例部署；重启前等待运行结束；长期审计依赖 TestLogs/NLog/OpenTAP 报告（若有） |
| 并发 | 全进程静态 `StartGate` 串行启动；每 Session 同时至多 1 个活动 Run；每 Run 独立 Runner；无队列/优先级/调度 | 单工位顺序执行；高并发需重构仓储/网关 |
| 暂停 | OpenTAP 执行 Runner 不支持 pause；`pause-toggle` 仅返回当前状态（no-op） | 使用 Abort 停止；勿在 UI 承诺暂停 |
| 超时语义 | `Runner:RunTimeoutSeconds` 为无事件活动超时，不是总时长硬上限；长静默步骤可能被判定超时；启动等待/中止等待分别受 ProcessStart/Abort 超时控制 | 调整 `RunTimeoutSeconds` 或设为 0；长步骤定期由插件/监听器产生事件 |
| 事件证据 | 事件泵结果为内存持久化，`WaitForRunDrained` 10s 超时会降级 Completed→Failed 并标记证据不完整；日志流写满时允许丢弃（控制/结果不丢） | 提高日志消费能力；关注 `DroppedLogs`；避免 Runner 产生海量日志 |
| 结果显示 | `Runner:ResultDisplay` 在 Runner 进程启动时读取；改配置后需重启对应进程/API（每 Run 新进程会重新读取，但控制 Runner/初始默认表头需 API 重启或重新获取元数据）；严格 JSON 校验错误会导致 Runner 参数/运行失败 | 先用示例校验；保存配置备份；改后重启 `run.ps1`；缺列仅告警并回退 |
| 结果兼容 | 标准测量表原生名 `StdResult<GUID>` 每运行变化，不能用原生名作为部署键，需用 `StandardMeasurement`；v2/旧 rows 双格式过渡 | 自定义表用稳定原生表名；新消费者只读 v2；旧消费者迁移后再移除 legacy |
| 可选测试库/插件 | 插件未安装时相关 Step/ComponentSettings 不可用（计划可打开但显示资源/加载 issue，Step 可能被跳过）；CDPT 不自动安装插件、不复制第三方插件 | 现场通过 OpenTAP 包管理安装到 `%TAP_PATH%`；发布前确认 `Packages\CDPT`、`Dependencies` 与所选 Runner 匹配 |
| DUT 提供方 | 内置 `OperatorInput` 与 `Http`；Http 上游需实现 `/api/v1/dut-info/lookups` 请求/响应契约；未注册 Provider 返回 503；内置 Http 暂不支持上游认证、重试或轮询 | 可信内网可用 HTTP，跨网络使用 HTTPS 与受控出口；上游认证可先由受控网关承担，复杂协议需注册自定义 `IDutInfoProvider`；单次查询超时默认 5s、范围 1–120s，与票券 TTL 独立 |
| 账号/角色 | 仅 Admin/ExecutionOperator 可操作 Execution；Authoring 对任意已认证账号开放；无用户创建/改密/角色管理 API；JWT 无服务端吊销列表；LocalTrusted 无用户身份 | 在运行目录维护 `users.bin`（用受控工具写入/替换）；迁移到集中身份前限制网络访问；按需缩短 `TokenHours` |
| 部署 | 仓库不包含 Nginx 模板、证书、Windows 服务安装或进程守护；`run.ps1` 仅管理 `output/runtime/pids` 记录的进程；`-Stop` 强杀；崩溃遗留的 Runner 子进程不一定自动清理 | 运维以服务包装/进程守护并限制端口；使用脚本启停；监控 Runner 进程与端口 |
| 日志 | NLog 配置路径在构建时按 `${basedir}` 改写，直接 `dotnet run` 源码项目不会写 `output/runtime`；`Logging:LogLevel` 仅影响 .NET 日志过滤器，NLog 文件规则独立；Runner 的 `Logging` 段不参与 NLog；日志文件按 2 MiB/10 归档轮转 | 用仓库脚本发布运行；通过 `nlog.config` 调整；生产外置收集/备份 `output/runtime/logs` |
| 前端/浏览器 | 运行依赖 SignalR WebSocket 与浏览器 API（Web Locks、Clipboard、sessionStorage）；页面刷新/关闭后恢复依赖宽限期；Repeat 偏好仅本浏览器 | 使用现代 Chromium/Edge；保持默认 8s 宽限期与稳定网络；关键结果查看 TestLogs/OpenTAP 报告 |
| 构建 | 源码内不产生 `bin/obj`；`build.ps1` 要求 `OpenTap.dll`/`OpenTap.Package.dll` 在 `-TapPath`；NuGet 版本取自 `Directory.Build.props`；失败保留上一份 `output/backend`（staging/原子替换） | 先安装 OpenTAP 并传入 `-TapPath`；检查退出码与 staging 日志 |
| 版本/文档 | 当前产品版本为 v0.0.1-alpha.1；架构、配置与行为以当前源码和本套文档为准 | 修改代码后同步更新架构和运维文档；版本号统一从项目构建属性与 package.json 读取 |

## 11. 相关文档与源码索引

| 主题 | 位置 |
|---|---|
| 后端操作/配置参考 | [后端使用手册](user-manual_CN.md) |
| 前端架构与操作 | [前端架构](../frontend/architecture_CN.md)、[前端使用手册](../frontend/user-manual_CN.md) |
| 上下文/契约/路径守卫 | `CDPT.Backend/src/CDPT.Contracts/{Authoring,Execution,Settings,TapPlan,Paths}` |
| 认证与账号 | `CDPT.Backend/src/CDPT.Auth/Auth.cs`、`CDPT.Backend/src/CDPT.Common/Security/JwtKeyValidator.cs`、`CDPT.Backend/src/CDPT.Execution.Api/Access/ExecutionAccess.cs` |
| Authoring 链 | `CDPT.Backend/src/CDPT.Authoring.Infrastructure/{Workspace,Runner,Plans,Profiles}`、`CDPT.Backend/src/CDPT.Runner.Host/Authoring/*` |
| Execution 链 | `CDPT.Backend/src/CDPT.Execution.Application/Services/{ExecutionService,ExecutionLeaseManager}.cs`、`CDPT.Backend/src/CDPT.Execution.Infrastructure/{Runner,Persistence,Catalog}` |
| 结果投影 | `CDPT.Backend/src/CDPT.Runner.Host/Engine/Results/{ResultTableProjector,ResultDisplayOptions}.cs`、`CDPT.Backend/src/CDPT.Runner.Host/Engine/CdptResultListener.cs` |
| Runner 引擎/配置 | `CDPT.Backend/src/CDPT.Runner.Host/{Program,RunnerLoop,RunnerHostOptions,TestRunLog}.cs`、`CDPT.Backend/src/CDPT.Runner.Host/Engine/{OpenTapEngine,RunContextApplier,AuthoringDebugDutContext}.cs` |
| 脚本/构建 | `script/{build,run}.ps1`、`script/internal/{build-backend,build-frontend,Cdpt.Runtime}.ps1` |
| 架构表达 | 采用 C4 的上下文、容器、组件和代码视图组织当前实现；内容以本仓库源码与运行配置为准 |

## 12. 配置模型与 DUT 接口消息契约

### 12.1 配置分层与失效边界

后端配置分成三种加载语义，不能假设所有 `appsettings.json` 都由同一种 `IConfiguration` 绑定：

| 宿主 | 加载内容 | 生效/失败边界 |
|---|---|---|
| Authoring API、Execution API | 标准 ASP.NET Core `appsettings*.json`、环境变量、命令行，最后加载输出目录旁可选 `appsettings.Local.json`；`OpenTapPaths` 在启动早期设置进程 `TAP_PATH`/`CDPT_PATH` | `Execution:AccessMode`、JWT 密钥、`LocalTrusted` 回环监听/CORS、非法 CORS 等在构建/启动时失败；`Provider=Http` 时缺失/非法 BaseUrl、LookupPath、TimeoutSeconds 启动失败；`Execution:DutInfo:Provider` 的未知名称在 lookup 时才返回 503；`ProductCodePattern` 的正则在目录对象首次构造时触发错误 |
| Runner Host | 命令行参数 + 手动读取同目录 `appsettings.json` 的 `Runner:ResultDisplay`、`Runner:RunContext:AuthoringDebug` | 配置 JSON/模式无效时 Runner 启动失败（stderr `Runner options error`，退出码通常 2）；Authoring/Execution 的 API 配置不能代替 Runner 文件。`Runner:Engine` 无效在 Runner 启动后失败，不静默回退 |
| 前端生产 Node 服务与 Vite | Node 服务和构建脚本读取各自环境变量；浏览器偏好在本机存储 | 服务端未知/缺失变量使用默认值，构建期 `VITE_APP_MODE` 非法值降为 `multi`；API 不可达由代理返回 502。配置细节见前端架构文档 |

API 配置更改须重建/重启进程；环境变量优先于 JSON；`run.ps1` 生成的 runtime JSON 只是启动器的中间格式，只有它映射的字段会转为子进程环境变量。运行时生成的路径/密钥属于本机部署数据，不提交。正式文档中的路径示例使用 `<repo>`、`%TAP_PATH%`、`%CDPT_PATH%` 等占位符，不以某台机器的盘符作为默认值。

### 12.2 查询 DUT：`POST /api/v1/dut-info/lookups`

调用者须通过 Execution 的操作员策略（远程 `Admin`/`ExecutionOperator` 角色，或 LocalTrusted 的会话能力）。查询不绑定 session/操作员，票券是受控的短期能力；不要把它当持久资产。

请求 `Content-Type: application/json`：

```json
{ "serialNumber": "SN-001", "productCode": "DEMO-1000" }
```

两个字段均为 `string | null`；服务先 Trim，再要求非空且各不超过 256 个 UTF‑16 字符。缺失/空白/超长返回 400 `dut_query_invalid`，精确消息分别为 `SerialNumber and ProductCode are required.` 和 `SerialNumber and ProductCode must be at most 256 characters.`。格式错误 JSON/类型由 ASP.NET Core 返回 400，错误 Content-Type 返回 415。

成功返回 HTTP 200（不是 201）：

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

`lookupId` 由框架生成；`expiresAt = lookup 完成时间 + clamp(Execution:DutInfo:LookupTtlSeconds, 1, 86400)`，默认 300 秒，是绝对过期、非滑动。每次 POST 都产生新票券，票券只存 API 进程内存，重启后不可用；不提供公共 GET 票券接口。内置 `OperatorInput` 仅回显 Trim 后身份、`source="OperatorInput"`、新 GUID、当前 UTC、`upstreamRevision=null`、`attributes={}`，不访问外部系统。

错误 envelope 统一为 `{ "error": "<message>", "code": "<code>" }`：

| HTTP / code | 触发条件 |
|---|---|
| 400 `dut_query_invalid` | 身份缺失、Trim 后为空或超过 256 字符 |
| 503 `dut_provider_unavailable` | `Provider` 未注册：`The configured DUT information provider '<name>' is not available.`；或 provider 抛普通异常/内部超时：`DUT information lookup failed: <message>`。内置 Http：连接失败/超时/非 2xx/3xx 重定向为 503，消息为 `DUT information provider could not be reached.`、`DUT information lookup timed out after N seconds.` 或 `DUT information provider returned HTTP <status> (<reason>).`；调用方取消传播 |
| 502 `dut_provider_invalid_response` | 通用：`attributes == null` 或无 attributes；身份不一致回显 502。Http：非法 JSON、非 1 MiB 内可解析、schemaVersion 非 `1.0`、snapshotId/source 空、retrievedAt 缺失/默认、attributes 非对象或回显身份不一致均为 502；只消费 `snapshot`，忽略上游 lookupId/expiresAt |

`DutInfoProviderFactory` 每次按 trim、忽略大小写匹配第一个 DI 注册的 `IDutInfoProvider.Name`；内置 `OperatorInput`、`Http` 与自定义 provider 列表都在 API 组合根注册，配置不能反射加载 DLL。切换 Provider、修改 Http 配置或注册实现后须重启 API。

#### 12.2.1 内置 HTTP 适配器配置与 MES 消息契约

`Execution:DutInfo:Provider` 设为 `Http` 后，CDPT 作为客户端主动调用外部 MES/WebAPI；操作员仍通过同一个 `POST /api/v1/dut-info/lookups` 查询，不接触上游地址或凭证。配置段位于 `CDPT.Execution.Api/appsettings.json` 或本机运行覆盖文件：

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

`BaseUrl` 必填、绝对 `http://` 或 `https://` URL，不允许用户名/密码、查询或片段；可含部署路径前缀，适配器在其后拼 `LookupPath`。`LookupPath` 默认 `/api/v1/dut-info/lookups`，必须 `/` 开头且无查询、片段或反斜杠。`TimeoutSeconds` 默认 5，整数范围 1–120；只约束单次上游 HTTP 调用。`LookupTtlSeconds` 只约束 CDPT 签发票券，二者相互独立。`Provider=Http` 时非法配置在 API 启动校验阶段直接失败，不自动回退 `OperatorInput`。

**上游请求**与 CDPT lookup 的请求体相同，`POST {BaseUrl}{LookupPath}`、`Content-Type: application/json`：

```json
{ "serialNumber": "SN-001", "productCode": "DEMO-1000" }
```

**上游成功响应**为 HTTP 2xx JSON `{ "snapshot": ... }`。`snapshot.schemaVersion` 必须为 `"1.0"`；`snapshotId`、`source` 非空白；`serialNumber`/`productCode` 按 ordinal 精确回显请求；`retrievedAt` 为可解析且非默认 `DateTimeOffset` 的 ISO‑8601 时间；`upstreamRevision` 可省略/null/字符串；`attributes` 必须为对象（可为空，不支持 null/数组）。示例：

```json
{
  "snapshot": {
    "schemaVersion": "1.0",
    "snapshotId": "mes-record-2026-0001",
    "serialNumber": "SN-001",
    "productCode": "DEMO-1000",
    "source": "Http",
    "upstreamRevision": "REV-42",
    "retrievedAt": "2026-12-31T12:00:00+08:00",
    "attributes": { "lotNo": "L001", "stationType": "ICT" }
  }
}
```

适配器只读取 `snapshot`，不使用上游的 lookupId/expiresAt；外部系统无需知道 CDPT 票券模型。CDPT 校验成功后把同一快照列为 `source`（建议标识上游，如 `Http` 或 `MES`）、包装成自身 `{lookupId,expiresAt,snapshot}` 响应，按 `LookupTtlSeconds` 签发一次性票券并执行后续身份/权限/属性处理。上游 HTTP 非 2xx、3xx（不自动跟随重定向）、超时或传输错误映射 503 `dut_provider_unavailable`；响应体上限 1 MiB，超限/坏 JSON/缺字段/错身份/attributes 不合法映射 502 `dut_provider_invalid_response`，不回传上游响应体。不重试、不轮询，不修改 DUT/Bench/ComponentSettings。基础实现不发送上游自定义认证头；需要认证时使用受控 HTTPS 网关或注册自定义 provider。

### 12.3 启动 Run 时消费票券：`POST /api/v1/sessions/{sessionId}/runs`

这是创建 Run 的幂等命令。最少请求只携带票券（前端常规路径）：

```json
{ "dutLookupId": "00000000-0000-0000-0000-000000000000" }
```

服务端支持的相关字段（camelCase JSON）：`dutLookupId` 为有效 GUID 字符串；`serialNumber`、`productCode` 为可选，非空白时必须与票券快照按 ordinal 精确一致，否则 400 `dut_context_mismatch`，成功后以快照身份为准；`lotNo`、`stationType`、`testerId`、`comment` 可选字符串（Trim）；`productRevision`、`workOrderNo`、`swVersion`、`slotId` 可选字符串缺省 `N/A`；`showLogs` 默认 true；`logLevel` 默认 Information；`idempotencyKey` 可选字符串（Trim 空白视为 null，大小写敏感）；未知字段忽略。前端正常发送 lookupId、serialNumber、productCode、showLogs、logLevel、idempotencyKey。

绑定顺序与容量语义：

1. 校验 session 归属/可访问性和操作员策略，再检查 `DutLookupId` 必填，缺失 400 `dut_lookup_required`。
2. 读取票券：不存在/过期/已绑定分别 404 `dut_lookup_not_found`、410 `dut_lookup_expired`、409 `dut_lookup_consumed`；身份不匹配 400 `dut_context_mismatch`。
3. 规范化请求并用 ticket 的完整快照替换/固定 SN、ProductCode；计算归一化 payload 的 SHA‑256 指纹（不含幂等键，不含 TTL）。同一 session + key + 指纹重放返回原 Run（包括终态），同 key 不同指纹 409 `idempotency_conflict`。幂等记录随 session 在内存中，不跨 API 重启。
4. 原子保留 session 的 Run 槽位；已有活动 Run 时返回 409 `session_busy`（相同幂等键先查幂等重放），选择版本发生变化 409 `session_selection_changed`，session 未 Ready 409 `session_not_ready`。
5. 保留成功后 `Bind` 票券（一次性）：保留的快照剥除 attributes/upstreamRevision，只携带身份进入 `RunLaunchSpec`；完整快照仍在 Run 对象，供报告元数据与插件 SDK 只读访问。绑定成功即消耗票券；保留前的验证/容量错误不消耗仍有效票券。保留后启动失败仍返回 HTTP 200、Run 为 Failed，票券仍已消耗。

启动成功返回 HTTP 200：

```json
{ "runId": "…", "state": "Running", "startedAt": "2026-12-31T12:00:01+00:00" }
```

`state` 也可能为 `starting` 或立即 `Failed`；客户端应继续查询 snapshot/status 或订阅 Hub，不能凭 POST 是否抛异常推断 Run 不存在。客户端取消 HTTP 请求不会取消已被服务器接受的 Run，也不会自动释放票券。票券 TTL 到期后即使同一幂等键仍在也返回 410；需要新票券并换新幂等键。票券不按操作员隔离，任何有 session 访问权的已认证执行者拿到 ticket 即可绑定，应作为 bearer 能力保护。

### 12.4 Provider 扩展合同与 Authoring Debug 快照

`IDutInfoProvider` 只承担数据获取：`Name { get; }` 与 `Task<DutContextSnapshot> LookupAsync(DutInfoQuery query, CancellationToken cancellationToken)`。它不生成 lookupId/TTL、不保存票券。实现应返回 schemaVersion `"1.0"`、非空 snapshotId/source、当前 retrievedAt、非 null attributes、按请求 ordinal 回显 SN/product；可选 upstreamRevision。通用自定义 provider 的普通异常→503，取消→传播。内置 `Http` 已用 `IHttpClientFactory` 和专用选项实现超时、边界与严格快照校验；系统不提供通用限流或后台轮询，SDK 也不自动访问网络。

Authoring Debug 的可选 `Runner:RunContext:AuthoringDebug.UseConfiguredContext=true` 使用同形快照，但来自 Runner `appsettings.json` 静态配置。`schemaVersion` 必须精确 `"1.0"`；`snapshotId`/`serialNumber`/`productCode`/`source` 非空字符串；`retrievedAt` 为 ISO‑8601 可解析时间；`attributes` 对象；`upstreamRevision` 字符串或 null。字段读取大小写不敏感；错误统一 `Authoring debug DUT context is invalid: ...`。Use=false 时 Context 不解析。两种来源互不替代：Execution 只能由 lookup 票券绑定，Authoring Debug 只能由显式 Debug 配置。

### 12.5 关键结果/投影配置的边界

`Runner:ResultDisplay` 是 Runner 端的展示投影策略，不是业务结果筛选：规则可按原生 `ResultTable.Name` 或保留 `StandardMeasurement` 选/排/改名源列；缺失列警告跳过，全缺则回退原始全列；默认值只允许 `standard-measurement` / `all`。原始 Columns/Rows/SemanticMeasurements 和最终 Verdict 仍完整保留并在 v2 结果事件中发布；显示投影不参与判定。长驻控制 Runner 启动时读取，Execution 新 Run 启动各自 Runner 时读取，因此修改后需按运行角色重启。完整选项/示例见后端使用手册配置深入章节。
