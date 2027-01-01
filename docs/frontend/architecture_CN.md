# CDPT 前端架构

> 产品版本：**v0.0.1-alpha.1** · 更新：2026-12-31 · 事实基线：`CDPT.Frontend/src`、`CDPT.Frontend/server`、`CDPT.Frontend/vite.config.ts` 与 `script` 当前工作树（未提交）。
> 架构上下文与 ADR 参见 [后端架构](../backend/architecture_CN.md)；操作步骤见 [前端使用手册](user-manual_CN.md)。

## 1. 定位与边界

CDPT 前端是 Vue 3 + TypeScript + Vuetify 3 的单页应用（SPA），面向两个工作区：**Execution**（产线操作：DUT 查询、选计划/配置、启动/停止、实时结果与日志）与 **Development**（测试开发：TapPlan 编辑、Bench/组件设置、参数/Input-Output/Annotation、在线 Debug）。前端不包含业务数据持久化，不直接访问文件系统或 OpenTAP；所有能力经两个 HTTP/SignalR API 与通用 DTO 获得。

| 约束 | 设计后果 |
|---|---|
| 组件/结果/Step 完全通用 | 视图不 import 或判断任何插件类型名/字段；新增可选测试库或结果表插件只通过后端 DTO 自动呈现；测试库提供的组件设置也只是普通 ComponentSettings 菜单项 |
| 双 API 隔离 | Execution 使用 `/execution-api` → `:5215`；Authoring 使用 `/authoring-api` → `:5225`；各自独立鉴权入口，互不推断 token |
| 页面刷新/断线可恢复 | Execution 运行态只把标识与用户“启动意图”写入 `sessionStorage`，状态/结果/日志始终以后端为准；SignalR 是加速器，REST 轮询/快照是兜底 |
| 显示偏好仅本机 | Repeat“仅显示最后周期”、日志显示/级别/主题/语言存于 `localStorage`，不写后端、不影响其他浏览器、Authoring Debug、OpenTAP 报告或服务端结果 |
| 离线可部署 | 资源全部打包（含 MDI 图标字体与 Vuetify 样式），不加载外部 CDN；API 基址构建期固定或走同源代理；文档/页面无外链依赖 |
| 类型契约对齐 | `src/types/{backend,execution,authoring,settings}.ts` 与后端 REST DTO（camelCase JSON、枚举字符串化）手工对齐；运行时对关键结构做归一/校验 |

## 2. 业务上下文与参与者

| 参与者 | 使用工作区 | 关键前端能力 |
|---|---|---|
| 产线操作员 | Execution | 账号登录（远程认证）、DUT 查询只读预览、产品编码搜索 TapPlan、选择 Profile、启动/停止、进度/结果/日志 |
| 测试开发/工艺工程师 | Development | 登录 Authoring、编辑/保存 TapPlan、Bench Profile/ComponentSettings、参数化、Input/Output、Annotation、Debug 断点/单步/跳转 |
| 管理员/运维 | 两者（受后端配置约束） | 决定构建 Mode（multi/production/development）、代理/HTTPS、账号与角色；前端仅呈现后端允许的入口 |
| 外部依赖 | — | 浏览器（sessionStorage/localStorage/Web Locks/Clipboard/WebSocket/SignalR）、Node 静态代理或 Nginx、Execution API + 4 Hubs、Authoring API、OpenTAP 派生的通用元数据（经 API） |

## 3. 运行容器与部署拓扑

```text
浏览器
  │ 同源加载 index.html / assets（缓存：index no-cache，assets immutable 1 年）
  ▼
Node server/cdptServer.mjs（生产/多模式，无第三方依赖，默认 127.0.0.1:5173）
  ├─ GET /health → {status:"ok",service:"cdpt-frontend"}
  ├─ 静态资源 + SPA fallback（非 GET/HEAD 且非代理 → 405；路径须在静态根内）
  ├─ /execution-api/*  → CDPT_EXECUTION_API（默认 http://127.0.0.1:5215），REST + WebSocket upgrade
  └─ /authoring-api/*  → CDPT_AUTHORING_API（默认 http://127.0.0.1:5225），REST + WebSocket upgrade
```

| 部署形态 | 前端来源 | 说明 |
|---|---|---|
| 生产/多模式运行 | `output/frontend/`（SPA + `server/cdptServer.mjs`） | `build.ps1 -Target frontend -Mode multi\|production\|development` 生成；运行不依赖 Vite/源码；`run.ps1` 以 `node server\cdptServer.mjs` 启动并通过环境变量给出 API 目标与端口 |
| 开发调试（Vite） | `CDPT.Frontend` 源码 + `npm run dev` | `vite.config.ts` 开发服务器 :5173，内置 `/execution-api`、`/authoring-api` 代理（`ws:true`、`changeOrigin:true`、重写去前缀），目标读 `CDPT_EXECUTION_API`/`CDPT_AUTHORING_API`；仅开发使用 |
| 现场 HTTPS | Nginx 或等价反向代理 → 静态 SPA + `/execution-api`/`/authoring-api` | 需终止 TLS、透传 Host/Origin/WebSocket 与 API 自定义头；`LocalTrusted` 下代理必须保持回环访问与回环 Host/Origin，禁止远程暴露 |
| Playwright | Vite 开发服务器 :5175（`webServer` 自启） | 浏览器用例 mock REST/SignalR，见 `tests/browser/operator-workflow.spec.ts` |

Node 服务器行为细节（`server/cdptServer.mjs`）：解析请求 URL 与 query；对匹配前缀代理所有 HTTP 方法（设 `host` 为目标 `host`，错误返回 502 `{error:"CDPT backend is unavailable."}`）；WebSocket upgrade 只转发两前缀，非代理路径 404；静态路径 `decodeURIComponent` 失败 400，路径越出静态根 403，文件不存在回退 `index.html`；MIME 表覆盖 html/js/mjs/css/json/svg/png/jpg/jpeg/ico/woff/woff2/ttf/map；`index.html` `Cache-Control: no-cache`，其余 `public, max-age=31536000, immutable`；HEAD 只回头；SIGINT/SIGTERM 优雅关闭。环境变量：`CDPT_FRONTEND_HOST`（默认 `127.0.0.1`）、`CDPT_FRONTEND_PORT`（5173）、`CDPT_EXECUTION_API`、`CDPT_AUTHORING_API`。

## 4. 模块分层

| 层 | 模块/文件 | 职责 |
|---|---|---|
| 入口/装配 | `src/main.ts`、`App.vue`、`plugins/vuetify.ts`、`i18n.ts`、`router/index.ts`、`config.ts` | 注册 Pinia/router/Vuetify/i18n；安装全局操作/错误日志与路由日志；路由 `/execution`、`/development`（`/` 按 Mode 选默认，`/tapplan-editor` 重定向 `/development`）；Mode 守卫重定向被禁路由；App.vue 页脚显示 `v<package版本>` 与 `Build: <git短提交>`，挂载 `NotificationHost` |
| 工作区视图 | `views/ExecutionView.vue`、`views/DevelopmentView.vue`、`views/TapPlanEditorView.vue`（静态占位组件，未配置为可用路由，`/tapplan-editor` 重定向 `/development`） | 页面编排与模板；不直接依赖具体插件；Execution 主表/额外表/水印/日志面板/启动对话框；Development 工具栏/计划树/属性面板/调试面板/全部对话框 |
| 通用 UI 组件 | `components/*` | `PageHeader`（标题、状态/后端、Mode 菜单、Preferences、Settings、Logout）、`PreferencesDialog`、`StartRunDialog`、`ResultTableView`、`VirtualLogList`、`ComponentSettingsManager/Dialog`、`ParameterEditor/Manager/CreateDialog`、`AnnotationEditor/TextField/ValueEditor`、`CollectionEditorDialog/CollectionField`、`InputOutputPanel`、`InputReferenceEditor`、`OutputPickerDialog`、`FilePickerDialog/ServerFilePathField`、`NotificationHost`、`PageHeader` 等 |
| 状态（Pinia） | `stores/execution.ts`（约 1560 行）、`stores/settings.ts`、`stores/appearance.ts` | Execution 的认证/会话/租约/实时/运行投影/结果账本/持久化；浏览器运行时偏好；外观主题 |
| API 服务层 | `services/cdptApi.ts`、`authoringApi.ts`、`componentSettingsGateway.ts`、`executionAuth.ts`、`executionLease.ts`、`executionOwnership.ts`、`executionRealtime.ts`、`executionErrors.ts` | 统一 fetch 包装（30s 超时、JSON、`X-CDPT-Local-Request: 1` 仅 Execution、Bearer 注入）；Authoring 请求与 401 清 token；组件设置双源网关；token/租约/所有权/三条 SignalR 连接；错误分类（瞬时/认证/授权/不可恢复会话） |
| 纯函数/领域逻辑 | `utils/executionResultPresentation.ts`、`executionResultLedger.ts`、`executionRunProjection.ts`、`executionPersistence.ts`、`executionStartup.ts`、`dutInfo.ts`、`duration.ts`、`debugEventPoller.ts`、`debugStepPointer.ts`、`annotationWrites.ts`、`annotationTree.ts`、`benchProfileSwitch.ts`、`stepApply.ts`、`settingParameters.ts`、`settingsPreferences.ts`、`componentSettings.ts`、`planSave.ts`、`planIssueBanner.ts` | 显示归一与单元格渲染、结果账本（StepRunId/ResultId 退役）、终态投影、sessionStorage 结构与校验、启动阶段、DUT 请求/响应校验、时长格式、Debug 串行轮询/generation/sequence 去重与指针、Annotation 写入队列、Profile 切换状态机、Step 应用参数构造、偏好迁移、资源缺失确认等 |
| 类型 | `types/backend.ts`、`execution.ts`、`authoring.ts`、`settings.ts` | 与 API camelCase DTO 对齐；`normalizeLifecycleState` 支持数字或字符串生命周期状态；`ResultTableSnapshot` v2、`ResultCell` 值联合类型、`ResultDisplayColumn`、`ResultDisplayDefaultsDto` |
| 观测 | `logging/index.ts`、`logging/http.ts`、`logging/logStore.ts` | pino 浏览器日志写入本地分类缓冲（execution/development × operation/api/exception/debug），`loggedFetch` 记录方法/URL/状态/耗时/相关 ID（不记录 body/凭据）；`installGlobalOperationLogging` 捕获按钮/链接/角色控件点击标签；全局 Vue/window 错误捕获；上传接口占位且禁用；生产 Mode 关闭 debug 级 |

## 5. 状态与数据归属

### 5.1 浏览器持久化键

| 存储 | 键 | 内容/生命周期 | 备注 |
|---|---|---|---|
| `sessionStorage` | `cdpt.execution.access.v1` | RemoteAuthenticated 的 Execution JWT、username、expiresAt（每标签页） | `restoreExecutionAccess` 在刷新时校验未过期（剩余 >5s 才恢复），否则清除；登出/401 清除；LocalTrusted 不写此键 |
| `sessionStorage` | `cdpt.execution.runtime.v1` | `{version:1, sessionId, ownerToken?, selectedProfileId, selectedPlanId, pendingStart, run}`：待确认启动意图（含 `idempotencyKey`、`display`、`selectionReady`、可选只读 DUT 快照）或已接受运行标识（runId/sessionId/startedAt/display/可选快照） | 严格解析（schemaVersion=1.0 快照才能恢复）；`pendingStart` 与 `run` 互斥；标签页隔离；刷新/切换返回后恢复；`releaseSession`/`handleUnauthorized` 清除 |
| `sessionStorage` | `cdpt.authoring.token` | Authoring JWT | `authoringApi.ts` 读写；Development 登出/401 清除；所有 Authoring 请求通过 Bearer 携带 |
| `localStorage` | `cdpt.frontend.settings.v2` | `RuntimeSettings{showLogs, showLastCycleOnly, logLevel, defaultProfileId?}`；默认 `showLogs=true`、`showLastCycleOnly=false`、`logLevel='Information'` | `settingsPreferences.normalizeRuntimeSettings` 校验；兼容迁移旧键 `lastCycleResult=true`→`showLastCycleOnly`；未知/删除字段丢弃；存储失败仅展示持久化错误不阻断运行 |
| `localStorage` | `cdpt.frontend.theme` | `cdpt-blue`（默认）/`industrial`/`fresh`/`orange` | `stores/appearance.ts` 校验合法值；主题即时应用到 Vuetify |
| `localStorage` | `cdpt.frontend.locale` | `en` 或 `zh-CN` | `i18n.ts` 初始化：已存值优先，否则按浏览器语言（zh→zh-CN，其它→en），回退 en；切换即时生效并持久化 |

业务运行状态（状态/事件/结果/日志）**不写入浏览器存储**；`runtime.v1` 只保存恢复所需的 ID、显示元数据与幂等启动意图。页面每次加载都经 API 拉取 Catalog/Settings/Session/Run 的真实状态。

### 5.2 Pinia Store 状态（内存）

- `stores/execution.ts`：`backendConnection('unchecked'|'checking'|'connected'|'disconnected')`、`connectionError/Attempts`、`connectionState('connected'|'disconnected'|'reconnecting')`、`accessMode('unknown'|'LocalTrusted'|'RemoteAuthenticated')`、`authenticated/authUsername/authPassword/authError/authBusy`；`sessionId/ownerToken`（`ownerToken` 不进 UI/日志）；`profiles/selectedProfileId/selectedPlanId/pendingStart/runtimeRun/dutSnapshot`；`runState/currentRunId/running/busy/restoring/locked`；`summary/testItems/stepRuns/resultTables/defaultResultDisplay/legacyResultRows/stepResults/logs`；`completedTestCases/totalTestCases/currentStepId/startedAt/endedAt/authoritativeRunDurationMs/finalVerdict`；内部单飞 `refreshing`、三流序 `lastSequence/lastControlSequence/lastResultSequence`、`pendingEvents`（run 未接受前缓存事件）、`seenLogLines`（日志去重）。
- `stores/settings.ts`：`settings`、`persistenceError`、`hasStoredSettings`、`defaultProfileId`、`updateSettings`、`setDefaultProfile`；deep watch 写回 `localStorage`。
- `stores/appearance.ts`：`theme`、`gradient`、`themes`、`setTheme`。
- `ExecutionView` 局部状态：`showStartDialog`、`autoscroll`（默认开）、`logsExpanded`（默认开）、日志面板高度（默认 170px，拖拽范围 80..视口-260）、`nowMs` 每秒刷新用于运行中 Step 时长。
- `DevelopmentView` 局部状态：`sessionId`、`authoringEngine`、`plan`、`selectedStepId`、`stepDraft`、`dirty/stepDirty/busy`、`plans`、`bench/profileDraft`、`settingsOverview`、`stepTypes`（懒加载）、`breakpoints`、`debugState/currentStepId/pausedAtStepId`、`debugResultTables/results/logs`、`annotationWrites`（独立写入队列）等。

### 5.3 状态机与恢复

**Execution 启动/恢复**（`connectInternal`）：检查连接 `/health` 最多 3 次、间隔 800ms → `GET /execution/access` 获取模式 → RemoteAuthenticated 恢复 sessionStorage JWT（缺失/过期则停登录卡片）或 LocalTrusted 从持久运行态取 ownerToken 作为能力 → `restorePersistedSession()`（存在保存的 session 则验证并恢复；失败仅丢弃本地恢复数据，不弹错）→ `ensureSession()`（无 session 则 `POST /sessions` 拿 sessionId+ownerToken，获取 Web Lock 独占失败则删除新 session）→ `connectLease()`（`/hubs/execution` + `ClaimLease`）→ `connectRealtime()`（三条流连接并 JoinSession/JoinRun）→ `loadProfiles()`（Catalog profiles + Settings overview 取 `currentProfile/components/resultDisplay`，默认 Profile 选择优先级：本地 `defaultProfileId` → 后端当前 Profile → 列表首个）→ `resumePersistedExecution()`（有 pending start 且指纹匹配则停在 loading/错误+重试；有已接受 run 则恢复状态轮询与快照）。`busy/restoring/pendingStart/running` 使 `locked` 为真，期间禁用 Start/Settings 等。

**运行启动（可恢复）**：StartRunDialog 点击 `Run Selected TapPlan` 后立即关闭对话框，`startRun(input)` 生成 `RunDisplay`、用 `crypto.randomUUID()` 生成幂等键、构造 StartRunRequest（只发送 `{dutLookupId, serialNumber, productCode, showLogs, logLevel, idempotencyKey}`，其中 SN/ProductCode 为已查快照的回显；只发送 lookup 与运行显示/日志偏好所需的字段），将 pending 意图持久化到 sessionStorage 后 `submitPendingStart()`：连接租约/SignalR → 首次选择 session profile/plan（在 Start 调用前持久化 `selectionReady=true`，避免重试时改选）→ `POST /sessions/{id}/runs`。响应成功才把 pending 转为 `runtimeRun`；可恢复的瞬时失败（网络/5xx/超时等）保留 pending 与相同幂等键并在进度区显示红色 error+重试；不可恢复失败（如 400/409/404）清 pending、Run 置 Failed、摘要标记 Abort（404 同时释放旧 session），随后抛出错误。启动失败不弹全局 snackbar，错误在进度状态内联显示。

**运行事件处理**：SignalR 三条 Hub 分别接收 `ExecutionBatch`/`ExecutionEvent`（事件/批均按 `stream` 归一）；`handleBatch` 对 Logs 批量去重合并（按 level+时间+消息去重，避免 REST 重放重复），对 control/results 逐事件消费并按流记录最大 sequence（不因较小 sequence 丢弃乱序到达的事件；跨流独立）。`consumeEnvelope`：`planLoaded` 导入测试项树（保留已有 live 状态/最新结果，不因 REST 重放重置）；`stepStarted` 注册 `StepRun` 并更新步骤状态/当前步骤；`stepFinished` 写状态/判定/时长/已完成数；`result` 解析 v2 `ResultTableSnapshot` 或旧 `rows`，写入结果账本与 `resultTables`/`legacyResultRows`；`log` 追加日志；`runCompleted` 用终态/判定/错误/endedAt/durationMs 调 `finishRun()`；`error` 置 `lastError`。`RunCompleted` 可合法超车已排队的 `StepFinished`，前端不以 sequence 丢弃。
- **REST 兜底**：启动后每秒 `refreshStatus()`（单飞 `refreshing`）；终态 status 轮询也会触发 `finishRun()`，不依赖实时事件到达；`syncSnapshot()` 在重连/启动后拉取并应用 `RunSnapshotResponse`（重建 Run 步骤状态/补全 StepRun、Late snapshot 不得复活被 Repeat 退役的 StepRun，缺 PlanLoaded 时先以扁平 fallback 行显示）；断线/重连时 `appendResultsFromApi()`/`appendLogsFromApi()` 从内存事件/日志重放（结果/日志先持久化再发布于实时流，故可补偿）。所有异步回调在 `runId/sessionId` 变化后忽略迟到结果。
- **终态投影**：`finishRun()` 停止计时器、清理 `dutSnapshot`（DUT 属性可能含与展示无关的 provider 数据）、保留 runtime run 显示字段、以 `authoritativeRunDurationMs` 计算计划时长，调用 `projectFinishedRun()` 得最终 verdict、摘要 verdict、仍处于 Running 的项状态，清空当前步骤并持久化；`RunSummary` 保留启动展示信息（SN/产品/计划/配置/起止/时长/状态）。
- **错误与认证**：`cdptApi.request` 经 `loggedFetch`；网络失败包装为 `ExecutionApiError(...,'network')`；401 且当前有 token 时调用 `notifyExecutionUnauthorized()` → 清 token/关闭连接/清恢复态/release Web Lock，RemoteAuthenticated 回到紧凑登录卡片并给 `authError`，LocalTrusted 自动清理旧能力并异步 `connect()` 重建新 session；`isRemoteAuthorizationFailure`/`isUnrecoverableExecutionSession` 用于区分权限与已丢失会话（如 API 重启导致 404 → 提示并重新建立 session）。StartDialog 的 lookup 错误保留在对话框内（不改 token/不弹全局错误）；`executionStartup` 把 pending/error 映射为 `loading`/`error`/`idle`，用于进度条与水印判定。

**页面所有权与生命周期**：`executionOwnership` 用 `navigator.locks.request('cdpt.execution.session.<id>', {ifAvailable:true})` 获取并 **不随刷新/卸载主动释放** 的 Web Lock（浏览器销毁页面自动释放）；`releaseExecutionOwnership` 仅在显式释放会话/登出/失败切换时调用。`executionLease` 用 `@microsoft/signalr` 连接 `/hubs/execution`（自动重连，`withAutomaticReconnect`），`ClaimLease(sessionId, ownerToken)` 失败触发 `onRejected('forbidden'/'invalid-token'/'unknown-session')` → 界面标记 `Execution page ownership is no longer valid...` 并可重建；重连成功后重新 ClaimLease。`executionRealtime` 维护三条独立 `HubConnection`（events/results/logs），带 `accessTokenFactory` 与 `headers:{'X-CDPT-Local-Request':'1'}`（SignalR 客户端在 negotiate 时可能不带该头，而服务端 LocalTrusted 允许 Hub 请求的 `X-Requested-With: XMLHttpRequest` 标记）；重连后重新 `JoinSession`/`JoinRun`。Execution 页卸载只 `cancelPending()` 停止本地计时，**不** 删除 session/run；显式 Logout 或 401 清理会删除 session。

## 6. 关键流程与模块协作

### 6.1 登录与访问模式

| 流程 | 行为 |
|---|---|
| Execution RemoteAuthenticated | 页面加载先 `GET /api/v1/execution/access`；无有效 sessionStorage JWT → 显示紧凑登录卡片（`accessMode='unknown'` 时显示检查中/连接错误+重试；远端未认证不显示全局红色告警）。提交账号密码 → `POST /api/v1/execution/access/login`，成功写 `cdpt.execution.access.v1`、置 `authenticated` 并 `connect()`；401 显示 `Invalid username or password.`；其他错误显示消息。Header 显示 Logout，Settings 在未认证/锁定时禁用 |
| Execution LocalTrusted | 无登录卡片/无 Logout；从恢复运行态取 ownerToken 设为 API 能力；API 重启导致 401/403 时自动清理并重建；`requiresExecutionLogin` 仅当 `accessMode !== 'LocalTrusted' && !authenticated` |
| Authoring | `DevelopmentView` 检查 `cdpt.authoring.token`：存在则 `bootstrap()`（创建 session、加载计划/设置、选择当前 Profile、加载 Bench）；不存在则显示开发登录卡片；`login()` 调 `/api/v1/auth/login` 写 token 再 bootstrap；任何 Authoring 请求 401 → `handleError` 清 token、重置 debug、回登录页并提示 `Login expired. Please sign in again.`；`onPageHide`/卸载发送 `DELETE session`（keepalive）释放 Runner；Logout 同样删除 session/清状态 |
| 授权失败 | Execution API 返回 403 且为远程认证时 `handleUnauthorized('Your account cannot operate Execution. Sign in again.')` 回登录卡片；`ExecutionApiError` 保留状态/错误码供 UI 分支 |

### 6.2 页面 Header 与全局交互

`PageHeader`（两页共用）左侧 `CDPT Platform`；状态区 `State: <stateLabel>` 与 `Backend: <connectionState>`；右侧在 multi 模式显示 Mode 菜单（Execution/Development）；Preferences 打开 `PreferencesDialog`（语言/主题/Results display/运行日志）；Settings 为 `ComponentSettingsManager` 下拉（由页面传入 `source` 与 `disabled`）；可选 Logout（Execution 已认证远程模式）。`NotificationHost` 管理 info/warning/error 浮动通知（时长可由 `VITE_NOTIFICATION_*_DURATION_MS` 配置，info 默认 2000ms、warning/error 默认 10000ms；错误还可来自 `lastError` watch，但认证失效/启动错误会抑制全局错误）。`executionErrors.ts` 分类错误为瞬时网络/5xx/409 等 vs 不可恢复会话；`notifications.ts` 只按 level/message 入队。

### 6.3 Preferences（浏览器本地）

`PreferencesDialog` 绑定 `settingsStore.settings`：语言下拉（en/zh-CN，写 `cdpt.frontend.locale`）、主题卡片（4 主题，写 `cdpt.frontend.theme` 并即时切换 Vuetify 主题）、Results display（`showLastCycleOnly` 开关，默认关；提示“重复执行的 Step 会替换之前显示的结果；父 Step 重复时会替换整个子树”）、Run logging（`showLogs` 开关，默认开；关闭时 Log level 选择禁用；级别列表 Trace/Debug/Information/Warning/Error/Critical，默认 Information）。开关即时生效并 deep-watch 写入 `cdpt.frontend.settings.v2`，没有保存按钮（关闭对话框即可）。偏好只影响当前浏览器；Execution 的启动请求会把当前 `showLogs/logLevel` 随 StartRun 发送（`buildStartRunPayload`），但 Repeat 偏好从不发送后端。`showLogs=false` 时 Execution 不渲染/请求日志面板？前端仍可能接收日志流但面板隐藏；服务端 `ShowLogs=false` 时 Runner 不发送/记录 OpenTAP 实时日志（仍写 TestLog），`logLevel` 作为 `minimumLogLevel` 过滤。

### 6.4 Execution 视图数据流

1. `onMounted` → `executionStore.connect()`；`onUnmounted` → `cancelPending()`；页面高度固定（`calc(100vh - 24px)`）保证主表占满、日志面板紧贴页脚。
2. 操作区：`Start Testing` 在 `locked`、后端未连接时禁用；`Stop Testing` 仅在 `running` 且非 `busy` 时可用，调 `stopRun()` → API abort，`onStopRun` 清除 `lastError` 并捕获错误到 `lastError`（认证失效时不弹）。进度区：`elapsedText` 由 `elapsedSeconds` 格式化为 `mm:ss`；进度状态按 `startupStatus` 显示不定进度圆环+`loading` / 红色 `error`+错误文本+（pending 存在时）`Retry` 按钮 / 文本“已执行 x / y 个测试用例（或总数未知）”；进度条 `indeterminate` 在 startup loading 或运行中总数未知时启用；颜色随 startup error 变红。
3. 摘要面板（有 `summary` 才显示）：SN、产品编码、Profile、开始时间、结束时间、Duration（计划时长）、Status（startup error/loading 时显示对应文案，否则最终 verdict：Pass/Fail/Abort/Inconclusive/NotSet 本地化）。结束时主表区域叠加半透明大 verdict 水印（非运行、非 startup 状态且最终 verdict 明确时显示）。
4. 合并主表：面板标题 `Test Plan: <name> | Test Items: <count> | Measurements: <stepResults.length>`；右侧 Autoscroll 开关与 run-state chip。`testRows` 把 `testItems`（来自 PlanLoaded 的树，带 depth/isLeaf）与 `stepRuns`、`stepResults`（v2 语义/旧行投影）拼装：同一 Step 多个 StepRun 时为每个 run 生成行（STEP/结果列/时长/时间戳）；无 run 时按结果或仅步骤占位；同一 plan 中重复 GUID 的 Step 按出现序号与 run 配对；结果无对应 Step（orphan）仍显示；每行 `resultKey` 指向 `v2:<resultId>:<rowIndex>` 或 legacy key；运行中行每秒本地更新时长。
5. 主表列（`mainColumns`）：`selectMainResultSchema(resultTables)` 选主表 schema（第一张 v2 `Display.Renderer === 'Measurement'`）；若尚无（首次/仅 legacy）则用 `executionStore.defaultResultDisplay.columns`（来自 `GET /api/v1/settings` 的 `resultDisplay`，即 Runner 元数据 `settings.resultDisplay`）；再否则用本地旧六列（本地化 Result Name/Result/Low/High/Unit/Verdict）。固定列还有 `#`、Step、Duration、Timestamp；列按 `column.role`/`title` 渲染，数值列右对齐，Verdict 角色列用 chip 颜色（Pass success/Fail error/Abort warning/Inconclusive secondary/NotSet 空白），非 Verdict 列用 `resultCellText`（null/空显示 `—`，布尔/数字/整数/文本按通用格式）。单元格取值优先 `v2DisplayRow` 的 display 行；v2 display 缺列或 legacy 行回退到旧测量字段（含 `legacyRowCell` 映射 role↔字段）。
6. 额外结果表：`extraResultTables = resultTables` 中不在 `mainTableIds` 的表（非 Measurement schema 的表，例如 Spectrum/自定义插件表）；以 `v-expansion-panels multiple` 独立面板渲染，标题为 `tableName || stepName || resultId`，meta 显示 `stepName · renderer · 行数`，内容 `<ResultTableView :columns="table.display.columns" :rows="table.display.rows"/>`，完全按 `Display` 动态表头/类型值渲染，不含任何 OpenTAP 原生列名或插件判断。主表 `stepResults` 仅绘制主表 schema 的 v2 行；语义测量（来自 v2 `semanticMeasurements`）仍用于 `latestResult/resultCount/finalVerdict/Step 状态`，即使列被隐藏。
7. 日志面板：`showLogs` 为真时渲染；头部有折叠/展开按钮（默认展开）、`Run log (filtered count)`、`Log level: <level>`；展开时高度可拖拽（pointer events，范围 80..window.innerHeight-260）并有分隔条；`VirtualLogList` 虚拟滚动显示 `filteredLogs`（按 level 数值 ≥ 设置级别过滤，顺序 Trace<Debug<Information<Warning<Error<Critical）；空时显示本地化提示“当前日志等级下没有日志”。日志流仍随事件批次进入 store，REST 重放时按 `seenLogLines` 去重。
8. StartRunDialog（详见 6.5）作为子组件由 `showStartDialog` 控制；运行启动后即时关闭，主页面以 loading/error 进度与摘要反馈。

### 6.5 StartRunDialog 流程与 DUT 上下文

- 打开时重置 SN/产品编码/计划/查询错误并 `loadProfiles()`，自动聚焦 SN；`invalidatePlans` 监听 SN/ProductCode（sync flush），任一输入变化即清空 lookup、计划列表、`fetched` 与错误，避免复用过期查询。
- 表单提交（按钮文案 `Search TapPlans for Product`，查询失败后变 `Retry DUT Lookup`）：要求 SN 与产品编码非空；调用 `executionStore.lookupDutInfo({serialNumber,productCode})` → `POST /api/v1/dut-info/lookups`；前端 `parseDutInfoLookupResponse` 校验响应结构（`lookupId`、`expiresAt`、快照必填字段与 schemaVersion=1.0、快照 SN/产品编码与输入一致、attributes 为对象），失败抛错。前端不感知 Execution API 的实际提供方：默认 `OperatorInput` 回显输入，管理员也可配置后端内置 `Http` 适配器（MES/WebAPI POST，见[后端架构](../backend/architecture_CN.md)与[后端使用手册](../backend/user-manual_CN.md)）；两种情况都返回同一 `{lookupId,expiresAt,snapshot}`，因此预览、重试、错误码与票券逻辑无需分支。成功后 `lookup` 保存并调用 `searchPlans(lookup.snapshot.productCode)` → `GET /api/v1/catalog/plans?productCode=`；第一个结果自动选中；若查询失败（lookup 未成功）则显示对话框内红色 alert `DUT information lookup failed` + 错误 + 重试提示，不关闭；若 lookup 成功但计划查询失败则通过全局错误通知（非认证失效时）并保留预览。
- 只读预览（`lookup` 存在才显示）：标题 `DUT Information (read-only)`；网格显示 SerialNumber、ProductCode、Source、RetrievedAt；`upstreamRevision` 非空时显示 Upstream Revision；`expiresAt` 显示 Lookup Expires At；`attributes` 以键值列表显示（空时 `No attributes were returned.`），底部提示“This preview comes from an immutable lookup snapshot. Starting the test references this lookup only.”；不提供任何编辑/写回控件。
- 计划选择：`fetched && plans.length` 显示 TapPlan 下拉（选项显示 `name (version)`？实际 `planItems` title=`plan.name`，值=`plan.id`；当前 `selectedPlan` 详情 chip 显示 fileName 与 stepCount steps）；无匹配显示 warning（中文提示演示计划用 `DEMO-1000`）。后端默认 `RequireProductCodeInFileName=true` 时匹配规则是计划**文件名**包含产品编码（大小写不敏感）；配置为 false 时才按计划名/文件名/ProductCodes 元数据搜索。
- Profile 选择：Start 按钮所在卡片的 Profile 下拉绑定 `executionStore.selectedProfileId`，更改即调用 store 的 `selectProfile(profileId)`（`POST /sessions/{id}/profile/select`，若当前尚无 Session 则把错误显示在对话框内；Start 对话框仅在已登录/已连接后可用）。`canStart` 要求身份有效、lookup 存在、计划已 fetched 且选中、非 loading/busy/restoring、未锁定或 pending 匹配、当前 Profile 存在；不满足时按钮禁用。
- 启动：`start()` 在 canStart 时构造 `{serialNumber, productCode, planId, profileId, dutLookup}`，关闭对话框后 `await executionStore.startRun(input)`；启动失败错误由进度状态内联显示，避免重复 toast；`pendingStartMatches` 允许在启动未确认时用相同身份/计划/Profile 重试。

### 6.6 结果表格与 Repeat 显示

- **类型/解析**：`types/execution.ts` 定义 `ResultCell{kind,number?,integerText?,boolean?,text?,typeName?}`、`ResultColumn{key,title,valueKind,unit?,role?,sourceName?,typeName?}`、`ResultDisplayColumn{key,title,valueKind,unit?,role?}`、`ResultDisplayDefaultsDto{defaultMode,columns}`、`ResultSemanticMeasurement{name,value,low?,high?,unit,verdict,comment?,sourceRowIndex}`、`ResultTableSnapshot{schemaVersion,resultId,stepRunId,stepId?,stepName,tableName,timestamp,sourceColumns,sourceRows,semanticMeasurements,display}`。`executionResultPresentation.parseResultEventPayload` 区分 v2（`schemaVersion`/`display`/`sourceColumns` 存在）与 legacy `rows`；v2 不按旧值拼键，以 `resultId` 幂等（同一 `resultId` 重复发布只处理一次）；旧 `rows` 继续归一为 `ExecutionStepResult`。`resultCellText`/`legacyRowCell`/`parseExecutionVerdict`/`columnTextAlign`/`isVerdictColumn` 只按通用 `role`/`kind` 工作。
- **账本**：`executionResultLedger` 状态含 `tables`（按 resultId 去重）、`stepResults`（v2 行 key=`v2:<resultId>:<index>`；legacy key=`legacy:<index>`/等）、`stepRuns`（含 status/startedAtMs/durationMs）、`retiredStepRuns`（已退役 StepRun 集合）。`registerActiveStepRun`/`retireStepRunsInSteps`/`isStepRunRetired` 支撑 Repeat：同一 Step 新 `StepRun` 到达且 `showLastCycleOnly=true` 时，将旧 StepRun（该 Step 及其后代）标为 retired 并移除其 StepRun/结果行/表，后续迟到的 StepStarted/Finished/Result/Snapshot 对该 StepRun 一律忽略，不能复活旧周期；`showLastCycleOnly=false` 时不退役，全部周期按到达顺序显示。`showLastCycleOnly` 从 `settingsStore.settings.showLastCycleOnly` 响应式读取（watch 切换后立即重算/重建展示）；不改后端、不修改共享设置。Step 进度（`completedTestCases`）按 **计划叶子 Step 数** 计算，不按 StepRun 次数（重复 Step 只算一个测试用例）。
- **主表选择与额外表**：`selectMainResultSchema` 返回 `{mainTableIds, columns}`；主表为第一张 `display.renderer==='Measurement'` 的 v2 表；其 `display.columns` 决定主表列；无表时 fallback 到 Runner 默认列 → 本地旧六列。非主表（`display.renderer==='Table'` 或非 Measurement）全部进入额外可展开表，不混入主表。`executionResultPresentation` 还负责 `deriveStepResults`、`parseExecutionVerdict`、`columnTextAlign`、`resultCellText` 等纯函数。
- **默认表头来自 Runner 元数据**：`ExecutionView.mainColumns` 在首张 v2 Measurement 表发布前，读取 `executionStore.defaultResultDisplay.columns`（`GET /api/v1/settings` 响应中的 `resultDisplay`，由控制 Runner 的 `ResultTableProjector.DescribeDefaults` 生成）；`defaultResultDisplay=null` 或 columns 为空时才使用本地旧六列。这样隐藏/自定义 Verdict 列在首个结果到达前即保持与后端配置一致；结果到达后由该表 `display` 接管列。Authoring Debug 面板复用同一 `selectMainResultSchema` + `defaultResultDisplay` 逻辑（见 `DevelopmentView.debugMainSchema` 注释：“Debug uses the same heading source as Execution”）。
- **语义独立**：`stepResults` 的 `verdict`、`latestResult`、`resultCount`、最终判定/水印、`showLastCycleOnly` 判定来自 v2 `semanticMeasurements`（或旧行字段），与 display 列被隐藏/重排/改标题无关；主表 Verdict 列若非 display 或值 NotSet 时回退 Step/行终态以保持兼容显示。

### 6.7 Development 计划编辑/调试流程

- **启动**：`DevelopmentView` 根据 `tokenPresent` 决定登录/主界面；`bootstrap()` 调 `authoringApi.createSession()`，加载 `listPlans()` 与 `getSettingsOverview()`（不预先加载 stepTypes 目录），应用 overview 得到当前 Profile 与默认选中的组件（`OpenTap.EngineSettings` 优先），调用 `selectSessionProfile(sessionId, profileName)` 绑定会话到当前 Bench，加载 Bench；默认选中第一个计划文件但不自动打开（需点击 Open）。页面 `onPageHide` 删除 session；`logout()` 删除 session、清 token/计划/Bench/stepTypes；`refreshAll()` 若有未保存修改先确认保存，随后删除旧 session、新建 session、重新加载计划列表/设置/Bench、清空类型缓存与 debug 状态，并尝试重新打开当前计划（若无当前计划但有计划列表则打开第一个）；`refreshAfterProfileSave()` 在计划仍打开且保存的是当前 Profile 时重载 Profile/类型/overview 并重开当前计划；Bench Profile 切换（`selectProfile`）受 `canSwitchBenchProfile` 限制：有活动计划、Debug 活跃或 busy 时不允许；`switchBenchProfile` 串行执行切换 Runner 会话 Profile 与全局 Profile、失败回滚（`benchProfileSwitch.ts`）；保存 Profile 后若未打开计划则不重开旧计划。
- **计划工具栏**：计划下拉（`planFiles`，item-title fileName）、Open（disabled 条件：无选中/忙/Debug 活跃/已有 plan）、Close（!plan/忙/Debug 活跃）、New（tab plan 且 !plan、非忙）、Save/Save As（tab plan、!plan 禁用；忙禁用）、Refresh（!忙/非 Debug 活跃）、Bench Profile 下拉（忙/Debug 活跃/已有 plan 禁用）、Bench Details（tab plan 且 bench 存在、非忙、!plan）、组件下拉与 Edit Component（!plan、非忙）、Add Component（!plan、非忙）。计划打开后 dirty/saved chip 显示 `TapPlan unsaved`/`Saved`（i18n 文案），同时锁定 Profile/组件切换，防止状态丢失。
- **计划保存/另存/关闭/刷新**：`persistPlan(silent)` 若存在问题集合（`planValue.issues` 非空）且非静默保存，先 `window.confirm('该 TapPlan 有 N 个缺失或无效的资源引用。保存会保留当前已解析的值，并清除无法解析的引用。是否继续？')`；调 `authoringApi.savePlan(sessionId, fileName)`，成功后 `applyPlan(saved)`、dirty=false，再异步 `refreshPlans()`（辅助刷新失败不改变已确认保存结果）；`savePlanAs()` 前端先校验新名与当前名（忽略大小写）不同，省略扩展时补 `.TapPlan`，有问题需确认，调 `savePlan(..., true)`；成功清 dirty、更新 `selectedPlanFile`、关闭对话框；`closePlan()` 若 dirty 用 `window.confirm('当前 TapPlan 有未保存修改。\n\n确定：保存并关闭\n取消：不保存直接关闭')`——确定则 `persistPlan(true)`，保存失败不关闭；取消则不保存直接关闭；关闭后清空 plan/step/Debug/警告等并可切换 Profile/组件；`refreshAll` 有未保存修改时 `window.confirm('The current plan has unsaved changes. Save it before refreshing?')` 后按结果决定是否继续。`startDebug()` 前若 dirty 先静默保存（保存失败不启动），无 fileName/无 Profile 报错。
- **Step 树与编辑**：`flatSteps` 递归展开 Plan 步骤（含 depth）；支持右键菜单（复制/剪切/粘贴/删除/设置或清除断点/运行此 Step/跳转到这里/清除所有断点）、工具栏按钮、Ctrl+C/V/Delete（焦点在输入/覆盖层时忽略）、拖拽移动（前/后/子位置，仅容器可接受子节点，禁止拖到自身/后代）；添加 Step 对话框懒加载 `getStepTypes`、可按组/搜索过滤、可选父 Step（`canAcceptChildren`）或插入到选中 Step 之后，添加后保持对话框打开可继续添加；删除/复制/粘贴/Escape 等与后端同步，所有修改返回新的 `AuthoringPlanDocument` 并标 dirty，**保存 TapPlan 才持久化**（UI 状态提示“Step 已应用到 Runner（保存 TapPlan 后持久化）”）。
- **Step 属性与应用**：选中 Step 后 `syncStepDraft()` 复制 name/enabled/params 重置 `stepDirty` 与 `userSelectedResources`；输入变更置 `stepDirty`，资源参数被选择时记入 `userSelectedResources`；`stepDisplayParams` 对未解析且未被用户选择的资源参数显示为空/`[]` 以提示（后端问题 issues 决定）。点击 `Apply Step`：先 blur 当前输入、`waitForAnnotationWrites()` 等待所有 Annotation 写入完成（最多约 60s，每 50ms 检查），若有 annotation 错误则不应用；构造 `buildApplyStepParameters(node.parameters, draft.params, selectedResources, unresolvedResourceNames)`（只提交变化或新选中的字段；未解决且未选择的参数不覆盖已有值），调 `authoringApi.applyStep`；响应仅合并回该 Step（`applyStepPatch`，避免覆盖用户在其他 Step 的草稿）；成功后 `dirty=true`、`stepDirty=false`。Annotation 写入串行队列（`annotationWrites.ts`）按原始 Step + 字段追踪 pending/error；失败在字段旁显示 tooltip 并保留草稿，其他字段成功不清除该错误；响应只合并发起 Step 的 annotations/issues/warnings（`applyAnnotationPatch`）；多步编辑使用 `getMultiAnnotations`/`setMultiAnnotation` 合并预览并写入每个选中 Step，多步更新后 plan dirty。
- **Annotation 渲染**：`AnnotationEditor.vue` 按后端 `AuthoringAnnotationNode.Kind` 能力及元数据选择渲染器（`annotationRegistry.ts`）；`AnnotationTextField`、`AnnotationValueEditor`、`AnnotationValueEditor`/`CollectionEditorDialog`/`CollectionField`/`MultiAnnotationDialog` 处理标量、枚举/多选、flags `Values`、列表/表格（增删行/列）、嵌套成员、菜单操作、资源候选、只读/禁用/可见/错误/帮助；未知值/类型不硬编码。目录/文件参数可打开 `FilePickerDialog`/`ServerFilePathField`（浏览限制在 `AuthoringPaths:FilePathRoots`，根显示为 `TAP_PATH`，可选服务器路径并校验 `files/validate`，目录/文件期望提示）。资源问题集合驱动顶部红色横幅与 Step 红图标（见 6.8）。
- **参数化（TapPlan Parameters）**：Step 参数菜单（`AnnotationEditor` 的 Parameter 菜单/`ParameterEditor` 集成）可“参数化...”到当前 Step 或 TapPlan 作用域（`ParameterCreateDialog` 选作用域/名称，空名用默认名；同名且类型兼容已有参数会被合并）；`ParameterManagerDialog` 由 `openParameterManager` 打开，显示搜索、参数值编辑、绑定成员表（定位 Step/取消绑定）、删除确认（`deleteParameterConfirm`）等；操作走 `authoringApi.createParameter/updateParameter/deleteParameter/unbindParameter` 返回最新 plan 并 `onParameterChanged` 标 dirty/提示“参数已更新，保存 TapPlan 后持久化”；参数数值编辑后仍需保存 TapPlan。`ParameterEditor` 同时用于 Step 属性与组件设置的动态字段渲染（标量、只读、资源选择/候选列表、诊断警告、obsolete 提示）。
- **Input/Output**：`InputOutputPanel` 打开通过 `getInputOutput(sessionId)` 显示 Links（普通 Output 绑定）与 References（Input<T> 引用）；从节点上的 Input 操作触发 `authoringApi.getAvailableOutputs(sessionId, stepId, member)` 打开 `OutputPickerDialog`（搜索 Step/成员/类型；不兼容/跨作用域候选被隐藏并显示“另有 N 个输出因作用域或类型不兼容而隐藏”；无候选提示“没有找到可用于该输入的输出”）；选中后 `assignInputOutput`；解绑 `unassignInputOutput`；`InputReference` 通过 `setInputReference` 设置/清除源（`InputReferenceEditor`）；所有变更更新 plan 并标 dirty，提示“输入/输出绑定已更新，保存 TapPlan 后持久化”；定位按钮关闭面板并选中关联 Step。
- **Bench/组件（Development 内）**：Bench Details 打开三栏编辑（左侧 Profile 列表/新建/删除；中间 Instruments/DUT/Connections 分组资源增删改名；右侧参数编辑），`ProfileDraft` 深拷贝自 `getBenchProfile`；新增资源通过 `getSettingResourceTypes(kind)` 懒加载类型列表并搜索/分组；保存 `saveBenchProfile(profileName,{instruments,duts,connections})`，若 XML 含 obsolete 值先确认移除，成功后重新读取/同步 overview，当前 Profile 且无未保存计划时 `refreshAfterProfileSave()`，否则仅提示保存到 XML/不重开；新建 Profile 通过 `createBenchProfile` 写默认 XML 并编辑；删除确认后删除并切换当前/首个 Profile。Add Component 对话框调 `getAvailableComponents()`（控制 Runner 发现的无 XML 存档组件类型），选中后 `createComponent(typeName)` 写默认值并刷新 overview/选中；`Edit Component` 打开 `ComponentSettingsDialog`（同 Settings 菜单的通用编辑器）。工具栏下方的组件下拉只列出 `settingsOverview.components`（`ListComponents` 结果）；`PageHeader` 的 Settings 菜单则独立刷新列表（`ComponentSettingsManager`）点击后打开同一通用对话框。
- **Debug 面板**：`tab === 'debug'` 时右侧显示调试计划标题/Profile、提示“右键点击 Step 可设置断点、运行或跳转”、控制按钮：Run（运行中/空闲时按 `startDebug('run')`；若已 paused 则 `resumeDebug()`）、Run Selected Step（`startDebug('single')`，需选中 Step）、Pause（仅 running 可用）、Step（仅 paused）、Jump（仅 paused 且有选中 Step）、Abort（活跃时可用）；`breakpoints` 通过右键/工具栏 toggle，Debug 活跃时 `setDebugBreakpoints` 同步，开始前清空 results/debugResultTables/logs/时长；`resetDebugState()` 重置全部。Debug 输出面板：状态 chip（idle/running/paused/completed/terminated 等颜色），状态文本（`pausedAt`、`runningStep`、`lastStep`、`runFinished`、`noActiveDebug`），测量结果表（与 Execution 同一 schema 源：首张 v2 Measurement 表 `display.columns` → `defaultResultDisplay.columns` → 本地旧六列），语义行来自 v2 表（`semanticMeasurements` + display 行）或 legacy rows；日志区（最多 500 行，100ms 批量刷新，虚拟化可折叠），调试日志面板高度可拖拽（100..视口-260）；单箭头指针由 `debugStepPointer.resolveDebugStepPointerId` 计算（优先 pausedAt，其次 current，终态清空），`debugStepText` 显示当前/最后 Step；事件由 `DebugEventPoller` 串行轮询：完成当前页后再调度下一次，generation 隔离、按 sequence 单调去重；活动态轮询，终态/刷新/重连后收敛为非运行；`debugEventPoller` 收到 `runCompleted` 置状态并停止（poll 在终态自停）；`handleError` 处理 401/其他错误并显示。
- **资源问题横幅**：`planIssues` 按 Step 聚合 `AuthoringPlanIssue`（后端 `PlanEditor` 对缺失/无效资源携带 stepId 与可选 parameter）；`planIssueBannerVisible` 基于 `buildPlanIssueBannerSignature(fileName, issues)` 与 `dismissedPlanIssueSignature`：关闭按钮仅记录当前签名的 dismissed；同一问题集合/仅重新选择但未 Apply 不会重显；问题集合变化、打开受影响计划或重新打开计划会重新显示。`unresolvedResourceNames(issues, stepId)` 用于 Step 过滤未解决参数；`buildApplyStepParameters` 只在用户选择有效候选并 Apply 后才让后端清除对应 issue；保存时如仍有 issue 会确认（可能清除无法解析引用）。横幅文案为 `stepIssues`/`dismissResourceIssues` 等 i18n 键。

## 7. 通用组件设置（Settings）前端架构

`ComponentSettingsManager.vue` 是 Header 的 Settings 按钮：点击打开下拉并按来源刷新 `list()`（`gateway.list`）；加载中/空列表提示；点击某组件记录 `typeName` 并打开 `ComponentSettingsDialog`；保存后 `@saved` 通知页面并刷新列表；`disabled`（Execution 需登录/锁定；Development 计划打开/Debug 活跃/忙）时禁用并关闭菜单。`componentSettingsGateway.ts` 把 Authoring 与 Execution 两个 API 适配为同一 `ComponentSettingsGateway{list,get,save}` 接口（Authoring 使用 `/api/v1/authoring/settings/components*`，Execution 使用 `/api/v1/settings/components*`），前端不识别组件类型名。

`ComponentSettingsDialog.vue`：打开后按 `source`+`typeName` 取 `ComponentSettingDto`，显示 `displayName` 与 `filePath`；`diagnostics`（XML/DLL 不匹配）以 warning alert 列出；`isList` 为真时显示左列表项（`name`/`typeName`，可增删，项内编辑 `name`、`enabled`、用 `ParameterEditor` 渲染通用参数），`Add` 打开 `itemTypes` 选择对话框（由后端从 `ContainedType` 反射得到插件类型列表）；非列表组件直接 `ParameterEditor` 渲染 `draft.parameters`；保存前检查 `unconfiguredComponentResources`：对启用项（列表项）或组件本身，若 `typeName==='resource'` 且 `value` 为空白，收集 `owner.displayName` 列表并 `window.confirm`（提示未配置 Result Listener 执行时会被跳过）；确认后 `gateway.save(typeName,{parameters,items})`，后端有校验/回滚；成功后 emit saved。保存后页面刷新/重新读取 overview，不自行推导其他组件详情；未安装的测试库组件从列表中消失、其他功能不受影响。所有可选测试库组件均为普通条目，前端无专用字段或类型判断；DUT 信息在 Execution 由 StartRunDialog 显式经 lookup 获取，不从组件设置读取。

## 8. 安全与信任边界（前端视角）

| 边界 | 措施/行为 |
|---|---|
| token 与凭据 | JWT 仅在 sessionStorage（Execution）/内存（Authoring 请求时读取）；LocalTrusted ownerToken 仅内存/sessionStorage runtime；不渲染/不写日志；`loggedFetch` 只记录 URL path+query、状态、耗时、相关 ID；不记录请求体/响应体/Authorization；密码仅提交后清空字段 |
| 请求头 | Execution REST 固定 `Accept: application/json`、`X-CDPT-Local-Request: 1`（满足 LocalTrusted 来源约束）、按需 `Authorization`；SignalR 使用 `accessTokenFactory`（WebSocket query `access_token`）+ LocalTrusted 自定义头/协商标记；Authoring REST 仅 Bearer + JSON |
| 访问控制 | 前端按 `accessMode` 控制入口：RemoteAuthenticated 未登录仅显示紧凑登录卡片+业务连接错误重试；不把认证失效、403、过期转成全局大红条；LocalTrusted 无登录/无 Logout/无账号界面，但拥有后端全部校验；Execution Start/Settings 在未认证/锁定时禁用；Authoring 无 token 只显示登录卡片 |
| 配置注入 | API 基址来自构建期 `VITE_*_API_BASE_URL` 或默认同源代理，不在 UI 可编辑；Settings 对话框展示固定 API 地址提示；不加载远端脚本/字体/CDN；页面文本经 Vue 转义，API 返回的路径仅展示/作为请求参数（由后端校验），不在前端拼接文件路径 |
| 本地存储 | sessionStorage/localStorage 仅存非敏感/必要能力与偏好；schema 解析严格校验版本/类型，损坏/过期/不匹配时安全丢弃（不阻断运行）；存储配额/隐私模式失败不破坏在线会话（仅给出 store 错误/静默） |
| 所有权/重放 | 每标签页 Web Lock 独占 session；ownerToken 仅创建该 session 的标签页获得；刷新/切换通过宽限期恢复；显式 Logout/401 删除 session 与本地恢复态；幂等键让启动重试返回原 Run；前端不伪造运行结果，最终状态以 API/REST 轮询为准 |
| 页面注入面 | No `v-html` 渲染后端文本（通用字段使用文本节点/chip）；结果/日志按文本展示；输入经过 trim/校验（DUT 查询必填、后端另有长度/字符校验）；组件设置资源缺失必须显式确认；Annotation 写入失败保留草稿并由后端/本地校验提示 |
| 依赖安全 | `@microsoft/signalr`、Vue/Vuetify/Pinia 等均为本地 npm 依赖并打包；`npm ci` 锁定 `package-lock.json`；构建需 Node/npm；Playwright 使用本机 Edge/Chromium |

后端强制约束见 [后端架构](../backend/architecture_CN.md) 第 7 节与 [后端使用手册](../backend/user-manual_CN.md) 第 5 节；前端措施是纵深防御，不替代后端鉴权/路径守卫/请求来源校验。

## 9. 构建、部署与运行配置

### 9.1 构建与脚本

- `script\build.ps1 -Target frontend -Mode <multi|production|development>` 调用 `internal\build-frontend.ps1`：校验 `npm.cmd`/`package-lock.json`；`!NoInstall` 且缺 `node_modules\vite\package.json` 时 `npm ci --no-audit --no-fund`；设置 `VITE_APP_MODE=<Mode>`；按 `-ExecutionApiBaseUrl`/`-AuthoringApiBaseUrl` 设置或清除 `VITE_EXECUTION_API_BASE_URL`/`VITE_AUTHORING_API_BASE_URL`；运行 `npm run type-check`（`vue-tsc --noEmit -p tsconfig.app.json`）与 `npm run build -- --outDir <staging> --emptyOutDir`（脚本 `build`: `vue-tsc -b && vite build`）；断言 `index.html` 与 `assets` 非空；替换 `output\frontend` 并复制 `server\cdptServer.mjs`。
- `run.ps1 -Mode <multi|production|development>` 启动 Node 静态/代理（不编译）；`CDPT_FRONTEND_HOST=127.0.0.1`、`CDPT_FRONTEND_PORT`、`CDPT_EXECUTION_API`、`CDPT_AUTHORING_API` 由脚本注入；`multi` 三进程、`production` 仅 Execution API+前端、`development` 仅 Authoring API+前端（若前端构建 Mode 与运行 Mode 不匹配，页面可能指向未启动 API，需对应重构建）。
- 直接开发：在 `CDPT.Frontend` 运行 `npm run dev`（Vite :5173，开发代理可配 `CDPT_EXECUTION_API`/`CDPT_AUTHORING_API`）或 `npm run preview`；生产运行不使用 Vite。`vite.config.ts` 的 `define` 注入 `__APP_VERSION__`（`package.json` version）与 `__GIT_COMMIT__`（`process.env.CDPT_GIT_COMMIT?.trim()`，否则 `git rev-parse --short HEAD`，失败则 `'unknown'`）；页脚显示 `v<version> | Build: <commit>`。

### 9.2 前端环境变量（构建期/Vite）

| 变量 | 类型/默认 | 作用 |
|---|---|---|
| `VITE_APP_MODE` | `multi`（默认）/`production`/`development`；大小写不敏感、trim；非 production/development 一律按 multi | 决定 `appConfig.appMode`、`productionMode`、`executionEnabled`（multi/production）、`developmentEnabled`（multi/development）、`defaultRoute`（execution 可用则 `/execution`，否则 `/development`）、`debugLogging`（production=false，其他=true）；router 守卫重定向被禁路由：`/development`→`/execution`（非 developmentEnabled），`/execution`→`/development`（非 executionEnabled）；`PageHeader` 的 Mode 菜单仅 `multiMode` 显示 |
| `VITE_EXECUTION_API_BASE_URL` | 空（默认 `/execution-api`） | 覆盖 Execution API 基址（trim 后为空使用默认相对前缀）；由 `build.ps1 -ExecutionApiBaseUrl` 设置；仅构建期生效，运行时不可改 |
| `VITE_AUTHORING_API_BASE_URL` | 空（默认 `/authoring-api`） | 覆盖 Authoring API 基址；同上 |
| `VITE_NOTIFICATION_INFO_DURATION_MS` | `2000`（ms） | info 浮动通知自动消失时长（`notifications.ts` 读取；非法/缺失回退默认） |
| `VITE_NOTIFICATION_WARNING_DURATION_MS` | `10000`（ms） | warning 通知时长 |
| `VITE_NOTIFICATION_ERROR_DURATION_MS` | `10000`（ms） | error 通知时长 |
| `CDPT_GIT_COMMIT` | 未设置 | `vite.config.ts` 构建期优先使用；设置后页脚 Build 显示该显式值；未设置且无 git 仓库/无提交时为 `unknown`（未提交/无 git 的源码树正常现象） |
| `CDPT_EXECUTION_API`、`CDPT_AUTHORING_API` | Vite 开发代理目标 `http://127.0.0.1:5215` / `:5225`；也是 `cdptServer.mjs` 的运行期代理目标（默认同上） | 开发代理（`vite.config.ts` server.proxy）与运行时代理（`cdptServer.mjs`）分别读取；`run.ps1` 用端口参数覆盖 |
| `CDPT_FRONTEND_HOST`、`CDPT_FRONTEND_PORT` | `127.0.0.1`、`5173` | `cdptServer.mjs` 监听地址/端口（运行期）；仅 `run.ps1`/手工启动 Node 生效 |

`appConfig` 还固定：`connectionAttempts=3`、`connectionRetryDelayMs=800`（`/health` 重试）；`debugLogging = appMode !== 'production'`（控制 debug 级浏览器日志）。所有 `VITE_*` 在 `npm run build` 时被内联到打包产物；改变 API 基址/Mode 通知时长需重新构建，不能经 `run.ps1` 环境变量在运行时更改（除 Node 代理目标/端口外）。

## 10. 常见流程时的错误与通知策略

| 场景 | 处理 |
|---|---|
| Execution 启动/刷新时后端不可达 | `connect()` 3 次重试后 `backendConnection='disconnected'`、`connectionError` 显示可读原因；未认证时登录卡片内显示错误+重试按钮（`retryExecutionConnection`）；已认证后顶部 connection alert 显示错误；启动按钮在非 connected 时禁用 |
| DUT lookup 失败/计划搜索失败 | lookup 失败：StartRunDialog 内 `lookupError` alert（标题 + 原因 + 可重试提示），字段可改后重查（版本计数丢弃迟到响应）；lookup 成功但计划搜索失败：`error` watch `notify('error', message)`（若远程认证已失效则不弹）；无匹配计划显示 warning alert |
| StartRun 启动中/失败 | 点击后立即关对话框回到 Execution，进度区 `loading`；可恢复失败保留 pending（含同幂等键与 `selectionReady`），进度区变红显示 `startupError` + `Retry` 按钮，不弹全局 toast；不可恢复失败清 pending、Run `Failed`、摘要 `Abort`、抛出错误并由外层处理；成功后进入 `running`，接入实时流并 `syncSnapshot`/`refreshStatus` |
| Run 中错误/断线 | `lastError` watch 通知（若 RemoteAuthenticated 且未认证则抑制），`ErrorRaised` 写入；SignalR 重连状态显示在 Header 的 Backend（connected/disconnected/reconnecting），重连后 `syncSnapshot` 并重新加入 run；终态 status 轮询兜底 `finishRun()`；API 重启导致 session/run 404 时 `refreshStatus` 触发 `handleUnauthorized`/会话不可恢复清理（RemoteAuthenticated 回登录卡片；LocalTrusted 重建 session），不让页面卡在 Running |
| Authoring 错误 | `handleError`：401 清 token/重置 debug/回登录页；其他错误设置 `error` 提示（顶栏/对话框内）；保存失败保持 dirty；Debug 错误保留可重试；Annotation 写入错误在字段旁显示并由 `annotationWrites` 跟踪，`Apply Step` 在存在错误或 pending 时等待/阻止；计划 warnings 用对话框展示，issues 用横幅/Step 图标展示；组件/Profile 保存错误显示并保留编辑状态（组件/Profile 后端失败回滚） |
| 通知入队/关闭 | `notify(level,message)` 直接按调用追加通知（无自动去重/合并）；`NotificationHost` 展示 info/warning/error 并支持手动关闭；通知时长由 `VITE_NOTIFICATION_*_DURATION_MS` 决定；`clearErrorNotifications()` 在认证切换时清除 error 通知；资源问题横幅为独立 DOM 元素，不接管普通通知关闭 |

## 11. 测试与演进约束

| 测试类别 | 位置/命令 | 覆盖 |
|---|---|---|
| 单元测试（node:test） | `CDPT.Frontend/tests/unit/*.test.ts`；`npm run test:unit` | `executionResultPresentation`（v2 表头/单元格/语义/verdict/legacy 兼容）、`executionResultLedger`（resultId 幂等、Repeat 退役/不复活）、`executionRunProjection`（终态/摘要/水印）、`executionPersistence`（schema 校验/损坏丢弃）、`executionStartup`、`executionErrors`、`executionAuth`、`dutInfo`（lookup 响应解析/启动载荷）、`duration`、`annotationTree/annotationWrites`、`componentSettings`、`settingsPreferences`（迁移）、`benchProfileSwitch`、`stepApply`、`planSave`、`planIssueBanner`、`debugEventPoller`、`debugStepPointer`、`notifications` 等；当前源码清点 21 个文件、123 个 `test()/it()` |
| 浏览器回归（Playwright） | `tests/browser/operator-workflow.spec.ts`；`npm run test:browser`（`playwright.config.ts`：baseURL `http://localhost:5175`、Chromium、`PLAYWRIGHT_CHANNEL` 或默认 `msedge`、locale `en-US`、viewport 1366×768、失败截图、`webServer` 启动 `npm run dev -- --port 5175 --strictPort`） | Execution 登录/启动/结果表/Repeat/恢复等；用例通过 `page.route`/`routeWebSocket` mock REST 与 SignalR（不依赖真实 OpenTAP）；运行前需已安装测试依赖与浏览器（Edge/Chromium，或设置 `PLAYWRIGHT_CHANNEL`） |
| 类型检查/构建 | `npm run type-check`、`npm run build` 或仓库 `build.ps1 -Target frontend` | `vue-tsc` 校验 `.vue`/TS 类型；Vite 生产构建（`define` 注入版本/提交）；输出在仓库外 staging→`output/frontend` |

**演进规则（强制架构约束）**：
1. 新可选后端组件（包括任何测试库组件）只能通过后端通用 `ComponentSettingSummaryDto/ComponentSettingDto/SettingParameterDto` 自动出现在菜单与 `ComponentSettingsDialog`；禁止在 `src` 增加具体组件类型名、专用 API、字段归一化、默认值或 `if (typeName === '...')` 分支。
2. 新结果表/插件的显示只能消费通用 `ResultTableSnapshot`（`display.columns/rows`、`sourceColumns/sourceRows`、`semanticMeasurements`、`schemaVersion`）；禁止在前端写死 OpenTAP 原生列名/表名判断或用显示列推导业务 verdict/Step 状态/Repeat 判定；`Display` 仅展示。
3. 运行状态/结果/日志的唯一权威是后端（及持久 TestLog/Artifacts/NLog）；浏览器仅保存标识、启动意图与本地显示偏好；不能把 Repeat、主题、语言等本地偏好写入后端或其他共享配置。
4. 双 API 基址、Mode、通知时长在构建期固定；新增运行时可变配置需同时考虑 `cdptServer.mjs`/`run.ps1`/Docker 等部署方式与前端 `appConfig` 边界。
5. 任何新 UI 文案须同时更新 `locales/en.ts` 与 `locales/zh-CN.ts`（`zh-CN.ts` 展开 `en` 后覆盖；技术名词 TapPlan/Bench/Step/Instrument/DUT/Component Settings 保持英文）；组件/视图保持无外链、无外部字体/CDN、离线可用。
6. 修改结果 v2 契约/账本/Repeat 语义须同步 `types/execution.ts`、`executionResultPresentation.ts`、`executionResultLedger.ts`、`ExecutionView.vue`、`DevelopmentView.vue` 调试结果区与其单元/浏览器测试；修改启动/租约/认证流程须同步 `executionPersistence`/`executionAuth`/`executionLease`/`executionOwnership` 及对应测试。

## 12. 已知限制与演进方向

| 领域 | 限制/风险 | 建议/说明 |
|---|---|---|
| 状态恢复 | sessionStorage 仅本标签页；浏览器关闭/隐私模式/存储配额失败会失去恢复能力；LocalTrusted ownerToken 随 sessionStorage 保存于标签页（刷新恢复用）；Repeat 偏好仅本浏览器；API 重启后后端拒绝旧 session，前端自动清理重建（正在运行的 Run 丢失不可恢复） | 保持宽限期稳定网络；关键运行证据查 `output/runtime/testlogs`；不要依赖前端恢复替代后端持久化 |
| SignalR/实时性 | `withAutomaticReconnect` 自动重连但不保证零丢事件；断线期间事件经 REST snapshot/results/logs 补偿（结果/日志在发布前已按批持久化于内存，重启则无）；控制/结果/日志跨流无全序，UI 不按 sequence 乱序丢弃；`RunCompleted` 可能早于部分 `StepFinished` 到达，由 `finishRun()` 统一收敛；日志流在服务端满载时可丢弃并计数 | 保持 REST 轮询兜底；必要时延长 `ExecutionLease:GracePeriodSeconds`（后端配置）并检查网络；大量日志避免依赖 Execution 实时日志做审计 |
| 前端组件通用性 | 复杂插件自定义 Annotation 控件在通用渲染器下退化为标量/集合/菜单编辑；部分服务器文件路径/资源候选受后端目录/类型限制；Bench/Profile 由 OpenTAP XML 驱动，XML/DLL 不匹配仅以诊断警告提示 | 按通用能力扩展 `annotationRegistry` 而非插件特判；XML/DLL 不匹配按提示清理 obsolete 值或升级插件 |
| 结果显示 | 主表列完全由 Runner 配置/首张 Measurement 表决定；本地旧六列仅在后端/表未提供时的兜底；自定义表在可展开区显示；隐藏 Verdict 不会改变业务判定/颜色/水印；`Runner:ResultDisplay` 改动需重启 API（初始表头控制 Runner 长驻）；v2 与 legacy `rows` 双格式兼容期，旧事件缺 v2 字段时走 legacy 归一 | 自定义表配置后重启并验证；消费者逐步迁移到 v2；不要把显示列当作业务 verdict 来源 |
| 认证/授权 | Execution 远程模式仅 Admin/ExecutionOperator；Authoring 任意 CDPT 账号；LocalTrusted 无用户身份、仅回环+来源头约束；无服务端 token 吊销，仅靠过期/本地清理；API 重启后旧 token（LocalTrusted ownerToken/内存 session）失效 | 远程部署必须 HTTPS + ACL + 限制网络；按需缩短 TokenHours；LocalTrusted 仅本机可信环境且不要经远程代理暴露 |
| 浏览器/环境 | 依赖现代浏览器 API（Web Locks、Clipboard API、SignalR WebSocket、AbortSignal.timeout、structuredClone/可选链等）；旧浏览器或禁用剪贴板时 Step 粘贴/复制会提示不可用；Playwright 使用 Edge/Chromium；文件/目录选择器等仅在 Development 提供且受后端根限制 | 使用受支持的 Edge/Chrome 新版本；浏览器权限/剪贴板异常按提示手工处理；非 Chromium 浏览器未在自动化中验证 |
| 构建/版本 | 页脚版本取 `package.json.version`、Build 取 `CDPT_GIT_COMMIT` 或 git 短哈希，无 git 提交时为 `unknown`；Mode/API 基址/通知时长在构建期内联，运行期改环境变量无效（Node 代理目标/端口除外）；仓库不提交 `dist`，必须经 `build.ps1` 生成 `output/frontend` | 发布时设置 `CDPT_GIT_COMMIT` 或基于带提交的源码构建；改部署后端地址需重新构建前端或依赖同源代理；以 `build.ps1`/`run.ps1` 为正式入口 |
| 测试 | 浏览器用例使用 mock 路由/SignalR，不覆盖真实 OpenTAP 插件/后端集成；测试数量随代码演进，以实际 `npm run test:unit`/`dotnet test` 输出为准（本次交付后端 246、前端 123 单元测试通过） | 修改结果表/Repeat、启动/租约/认证、组件设置时必须运行对应单元与浏览器回归；新增插件/表类型时补充通用 DTO 驱动用例而非类型特判 |
| 无服务端前端日志上传 | `logging/index.ts` 的 `LogUploader` 接口预留且 `enabled=false`；浏览器日志仅在内存缓冲，刷新丢失；pino 仅写本地缓冲，不发送服务端 | 排障依赖浏览器控制台与后端 NLog/TestLog；需要集中审计时另行实现受控上传（注意不得发送 token/敏感数据） |

## 13. 相关文档与前端源码索引

| 主题 | 位置 |
|---|---|
| 前端操作步骤/FAQ | [前端使用手册](user-manual_CN.md) |
| 后端架构/配置/API | [后端架构](../backend/architecture_CN.md)、[后端使用手册](../backend/user-manual_CN.md) |
| 入口/路由/配置 | `CDPT.Frontend/src/{main.ts,App.vue,config.ts,i18n.ts,router/index.ts,plugins/vuetify.ts}` |
| Execution store/服务/工具 | `CDPT.Frontend/src/stores/execution.ts`、`services/{cdptApi,executionAuth,executionLease,executionOwnership,executionRealtime,executionErrors}.ts`、`utils/{executionResultPresentation,executionResultLedger,executionRunProjection,executionPersistence,executionStartup,dutInfo,duration}.ts` |
| Development/调试/组件 | `CDPT.Frontend/src/views/{ExecutionView,DevelopmentView}.vue`、`components/*`、`services/{authoringApi,componentSettingsGateway}.ts`、`utils/{debugEventPoller,debugStepPointer,annotationWrites,annotationTree,benchProfileSwitch,stepApply,componentSettings,settingsPreferences}.ts` |
| 静态服务器/构建 | `CDPT.Frontend/server/cdptServer.mjs`、`vite.config.ts`、`package.json`、`.env.example`、`script/internal/build-frontend.ps1` |
| 测试 | `CDPT.Frontend/tests/unit/*.test.ts`、`tests/browser/operator-workflow.spec.ts`、`playwright.config.ts` |
| 架构表达 | 采用 C4 的上下文、容器、组件和代码视图组织当前前端实现；内容以本仓库源码与运行配置为准 |

## 14. 配置回退与后端消息契约（前端视角）

### 14.1 构建模式、代理与运行配置

`VITE_APP_MODE` 是构建期枚举：`multi` 同时启用 Execution/Development，`production` 仅启用 Execution，`development` 仅启用 Development；trim、忽略大小写，任何其他值降级为 `multi`。`production` 下调试日志关闭，`multi/development` 开启。模式决定路由守卫与默认路由，但**不改变服务端访问认证**；被禁页面路由重定向到已启用入口。`VITE_EXECUTION_API_BASE_URL`/`VITE_AUTHORING_API_BASE_URL` trim 后为空回退相对前缀 `/execution-api`、`/authoring-api`，仅在构建期内联；修改它们必须重新构建 SPA。

生产 Node 代理不读取 SPA 内联配置，而是独立读取 `CDPT_FRONTEND_HOST`（默认 `127.0.0.1`）、`CDPT_FRONTEND_PORT`（默认 `5173`）、`CDPT_EXECUTION_API`（默认 `http://127.0.0.1:5215`）、`CDPT_AUTHORING_API`（默认 `http://127.0.0.1:5225`）。前三项由 `run.ps1` 按参数注入。缺省/非法时的行为见前端使用手册第 10 节：Vite 的空 API 基址有固定前缀回退，Node 端口非法会启动失败，代理上游不可达返回 502，不会切换另一上游。前端代理前缀必须与构建期基址匹配。

通知时长 `VITE_NOTIFICATION_{INFO,WARNING,ERROR}_DURATION_MS`：默认 2000/10000/10000 ms；只有正有限数字生效，缺失/空/0/负/NaN/Infinity 回退默认。所有变量构建期内联；浏览器本地偏好（语言/主题/日志显示/Repeat）可在运行时改变且不写服务器配置。重复 Step 的 `showLastCycleOnly` 仅影响展示与旧响应丢弃；服务端仍执行、持久化全部周期，原始语义测量与最终 verdict 不变。

### 14.2 DUT 查询 → 启动命令：前端实际发送与消费的 JSON

1. 操作员在 Start Testing 输入 SN/产品编码，点搜索触发 `POST /api/v1/dut-info/lookups`（由 `executionApi.ts` 封装；浏览器不直接调用 Runner）。
2. 请求 `{ "serialNumber": "SN-001", "productCode": "DEMO-1000" }`；两个值 trim，前端限制显示/提交与后端一致：各非空且最多 256 字符。成功 200 的 `lookupId`、`expiresAt`、`snapshot` 存入启动意向（不写本地持久数据）；`snapshot.attributes` 为只读预览内容，不在运行时写回配置/资源。
3. 前端对响应做更严格形状检查：schemaVersion 必须 `"1.0"`；snapshotId/source 非空；serialNumber/productCode 与服务端返回/输入一致；retrievedAt/expiresAt 可解析；attributes 为非 null 对象；过期时间已过或身份不一致则展示错误，不发启动请求。后端本身只校验 attributes 非 null 与身份回显，其他 Schema 不完整最终可能在 Runner 失败；因此两端防线都保留。
4. 用户确认后启动请求发送 `dutLookupId`、`serialNumber`、`productCode`、`showLogs`、`logLevel`、`idempotencyKey`；可选其他运行参数由其他界面控制。SN/产品编码必须与票券相同。响应 200 `{runId,state,startedAt}`，状态可为 `starting`、`Running` 或立即 `Failed`；前端不能把丢失响应等同启动失败，而应保留同一 pending 请求并重放相同 key/payload。`session_busy`/`session_not_ready`/`session_selection_changed`/`idempotency_conflict` 为409；网络或5xx显示行内错误可重试同 key；410票券过期不是可重试暂态，必须重新查询并换新 key。
5. 关键错误码和展示类别：lookup 400 `dut_query_invalid`、503 `dut_provider_unavailable`、502 `dut_provider_invalid_response`；启动400 `dut_lookup_required`/`dut_context_mismatch`、404 `dut_lookup_not_found`、409 `dut_lookup_consumed`、410 `dut_lookup_expired`。后端错误 envelope `{error,code}` 由客户端解析为可读消息；401/403 由访问状态机清理旧 owner/session/意图并回紧凑登录（LocalTrusted 的401则丢弃旧状态，不显示登录），不与普通业务错误混为全局大红条。票券是 bearer 能力，不写入日志/URL，不跨浏览器共享。

### 14.3 结果投影配置的端到端边界

Runner 启动读取自身 `Runner:ResultDisplay`；初始表头由控制 Runner 的 `settings.resultDisplay` 返回，Execution 只展示后端投影后的 `display.columns`。每个结果表携带自己的 `display.renderer`/`display.columns` 与 typed rows；至少一个有效 `Measurement` schema 才进入主表，首个有效 Measurement 决定主表显示签名，签名相同的表共享主表，不同配置表进入单独可展开区域，不把不同列定义硬拼。表头与单元格类型/对齐来自同一元数据；隐藏 Verdict 列只改展示，语义测量完整保存在原始行/`semanticMeasurements`，最终 verdict 独立计算、可继续用于摘要与徽标。Repeat 偏好仅改变 ledger 中哪些已显示周期被替换/隐藏，不改变这张投影协议或服务器结果。
