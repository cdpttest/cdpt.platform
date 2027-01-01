# CDPT 前端使用手册

> 产品版本：**v0.0.1-alpha.1** · 更新：2026-12-31 · 适用页面：浏览器 SPA（Execution 工作区与 Development 工作区）。
> 界面支持英文（`en`）与中文（`zh-CN`）；下文中英文按钮名以“中文 / English”并列表述，实际以当前语言为准。后端/部署问题见 [后端使用手册](../backend/user-manual_CN.md) 与 [后端架构](../backend/architecture_CN.md)；前端内部设计见 [前端架构](architecture_CN.md)。

## 1. 访问入口与运行模式

浏览器访问前端地址：本机默认 `http://127.0.0.1:5173`（`script\run.ps1` 启动的 Node 静态/代理服务）；生产由运维经 Nginx HTTPS 暴露同一前端与 `/execution-api`、`/authoring-api` 前缀。页面不加载外部 CDN/字体，所需资源均来自同源已构建产物。

| 前端构建/运行 Mode | 可见工作区 | 默认入口与路由行为 | 说明 |
|---|---|---|---|
| `multi`（默认） | Execution + Development | `/` → `/execution`；顶栏显示 **模式 / Mode** 菜单可切换 | 本机开发/演示；`run.ps1 -Mode multi` 同时启动两 API 与前端 |
| `production` | 仅 Execution | `/` → `/execution`；无 Mode 菜单；访问 `/development` 自动重定向 `/execution` | 现场产线；`run.ps1 -Mode production` 不启动 Authoring API；Development 不可用 |
| `development` | 仅 Development | `/` → `/development`；无 Mode 菜单；访问 `/execution` 自动重定向 `/development` | 仅编辑/调试；`run.ps1 -Mode development` 不启动 Execution API |

- 旧链接 `/tapplan-editor` 始终重定向 `/development`。Mode 由前端**构建期** `VITE_APP_MODE` 决定：改变 Mode/API 基址需重新运行 `script\build.ps1 -Target frontend -Mode <mode>`，仅修改 `run.ps1 -Mode` 而不重新构建前端会造成页面指向未启动的 API。
- 页脚固定显示平台名 `CDPT Platform`、`v<package.json 版本>` 与 `Build: <git 短提交或 CDPT_GIT_COMMIT>`；源码树无 git 提交且未设置 `CDPT_GIT_COMMIT` 时 Build 显示 `unknown`，属正常现象。产品版本标签为 v0.0.1-alpha.1（以实际构建的 package.json 为准）。
- 两个工作区共用顶栏组件 `PageHeader`（左侧平台标题，中间 `状态 / State` 与 `后端 / Backend`，右侧 Mode/Preferences/Settings/Logout），但各自有独立登录入口与 API 前缀。Execution 用 `/execution-api`，Development 用 `/authoring-api`。

## 2. 登录、账号与角色

### 2.1 Execution 工作区

| 访问模式（后端 `Execution:AccessMode`） | 页面行为 |
|---|---|
| `RemoteAuthenticated`（默认） | 首次访问/本标签无有效登录时只显示紧凑的 **Execution 模式登录 / Execution Sign In** 卡片（用户名、密码、登录按钮）；登录后进入 Execution。可用账号角色必须为 `Admin` 或 `ExecutionOperator`，其他角色登录返回 401（界面显示 `Invalid username or password.`）。顶栏出现 **退出登录 / Logout**。登录只在当前浏览器标签页的本次会话保持（`sessionStorage`）；不同标签页需分别登录；JWT 过期/被拒后自动清本地访问能力、断开实时连接并回到登录卡片，卡片内以 `authError` 显示原因（例如会话过期），**不会**把认证失效显示为全局红色错误条 |
| `LocalTrusted` | 管理员在仅回环环境显式启用。页面不显示登录卡片、不显示 Logout、无用户账号输入；直接进入 Execution。页面持有后端创建的每会话能力（ownerToken）；API 重启导致旧能力失效时页面自动清理旧会话并重建新会话（可能短暂显示 `Backend connected, but the operator session could not be initialized...` 后自动恢复）。此模式无本地用户角色概念，不可远程访问 |

- 登录卡片顶部在尚未确定访问模式/连接后端时显示 `正在检查 Execution 访问模式…`；若 `/health` 3 次重试均失败，卡片内显示 `Unable to connect ...` 与 **重试** 按钮（重新 `connect()`）。已登录后若后端断开，Execution 主区域顶部显示 `connection-alert`（连接中 n/3、无法连接、尚未检查等）；操作按钮在后端非 `connected` 时禁用。
- 登录成功后默认选中 Profile 的优先级：本地 Preferences 的 `defaultProfileId`（如有）→ 后端当前 Profile → Profile 列表第一个。
- 退出 Execution（Logout）：清理本标签登录、释放页面会话所有权并调用 `DELETE /api/v1/sessions/{sessionId}`，该会话内的活动 Run 会被后端中止；不要用“退出登录”代替“保持运行”。
- 业务错误（DUT 查询失败、启动失败、Runner 503、资源缺失等）与认证失效分开呈现：登录卡片只承载认证；业务错误用对话框内 alert、进度区内联错误或浮动 toast。

### 2.2 Development 工作区

- 未持有 Authoring 登录令牌时显示 **开发模式登录 / Development Mode Login** 卡片：用户名（默认预填 `admin`，可改）、密码、**登录 / Sign in**；提示“用于 TapPlan 编辑和调试。Execution 模式无需登录仍可使用。”。登录 `POST /api/v1/auth/login` 成功后将 JWT 写入本标签 `sessionStorage`（键 `cdpt.authoring.token`），随后创建 Authoring Runner 会话并加载计划/设置/Bench。
- 任意存在的 CDPT 账号均可登录 Authoring（`Admin`、`ExecutionOperator` 以及其他角色）；Authoring 接口仅要求已认证，不注册额外角色策略。账号库与 Execution 共享（`output/runtime/data/users.bin`，由运维维护；本前端/后端无用户管理界面）。
- 登录过期/401：清除令牌、重置调试状态、回到登录卡片并显示 `Login expired. Please sign in again.`；重新登录即可。无“退出登录”顶栏按钮，但工具栏/刷新等会重建会话；页面隐藏/关闭时前端以 `keepalive` 发送 `DELETE /api/v1/authoring/sessions/{id}` 释放 Authoring Runner。
- Development 的登录与 Execution 的登录互不通用：两个 API 的 JWT audience 不同；同一浏览器标签可同时分别登录（各存各的 `sessionStorage` 键）。

## 3. 顶栏、Preferences 与全局通知

| 控件 | 行为 |
|---|---|
| 状态 / State | 当前工作区状态文本。Execution 取 `stateLabel`：启动阶段显示 `loading`/`error`；无运行摘要时显示 `idle`；运行中或 `Aborting` 显示 `running`；否则显示生命周期状态的小写形式（`ready`、`paused`、`completed`、`failed`、`terminated`）。Development 顶部状态由页面传入（通常为 `session ready` 等）。`Backend` 显示实时连接状态（`connected`/`disconnected`/`reconnecting`）。 |
| 模式 / Mode | 仅 `multi` 构建显示；菜单项 **执行 / Execution**、**开发 / Development**；点击切换路由，不删除各工作区本地状态（Execution 会话由 store 保留/恢复；切到 Development 返回后重新 `connect()` 恢复）。 |
| 偏好设置 / Preferences | 打开 Preferences 对话框（见下表）。 |
| 设置 / Settings | 打开动态 ComponentSettings 菜单（见第 6 节）。Execution 在需要登录或运行锁定时禁用；Development 在计划已打开/Debug 活跃/忙碌时禁用（页面按各自条件传入 disabled）。 |
| 退出登录 / Logout | 仅 Execution 且 `RemoteAuthenticated` 已认证时显示；点击清登录并释放 Execution 会话（见 2.1）。Development 无此按钮。 |

**Preferences 对话框**（无“保存”按钮，修改即时生效并自动写入本浏览器 `localStorage`；普通偏好仅影响本浏览器）：

| 区域 | 控件 | 默认 | 说明 |
|---|---|---|---|
| 语言 / Language | 下拉：English / 中文 | 已存 `cdpt.frontend.locale`，否则按浏览器语言（zh→中文，其他→英文） | 切换即时更新界面并持久化 |
| 主题 / Theme | 4 个主题卡片：经典蓝（Classic blue）、工业浅灰（Industrial grey）、浅蓝（Sky blue）、浅珊瑚橙（Light coral orange） | `经典蓝 / cdpt-blue` | 点击即时切换 Vuetify 主题并写 `cdpt.frontend.theme` |
| 结果显示偏好 / Results display | **仅显示最后一个循环的 Step 结果 / Show last cycle step result only** 开关 | 关 | Repeat 显示偏好：开启后同一 Step 重复执行的新周期会替换该 Step 上一周期及其子树的显示结果/时长/状态；关闭则保留全部历史周期。仅浏览器本地显示偏好，不写后端/不修改共享配置/不影响其他标签页、Authoring Debug、OpenTAP 报告或服务端结果；浏览器中已有的 `lastCycleResult` 显示偏好会自动迁移 |
| 运行日志偏好 / Run logging | **显示运行日志 / Show run log** 开关；**日志等级 / Log level** 下拉（Trace/Debug/Information/Warning/Error/Critical） | `显示`；`Information` | 关闭“显示运行日志”时 Execution 日志面板不显示且 Log level 下拉禁用；启动新 Run 时会随请求发送当前 `showLogs`/`logLevel` 给后端（决定 Runner 是否推送日志及最低级别）；已打开的日志面板显示受本地级别过滤（只显示 ≥ 所选级别） |
| 其他 | 关闭按钮 | — | 偏好已即时保存 |

**浮动通知（toast）**：info/warning/error 由 `NotificationHost` 展示并可手动关闭；默认自动消失时长 info 2 秒、warning 10 秒、error 10 秒（部署可用 `VITE_NOTIFICATION_*_DURATION_MS` 构建期覆盖，`<=0`/非法回退默认）。认证失效/过期时前端清除旧 error 通知并回到登录卡片，不叠加全局错误。

## 4. Execution 工作区操作指南

### 4.1 页面布局总览

登录/本地受信恢复后，Execution 页面自上而下为：

1. **连接告警**（仅当 `Backend` 非 connected）：`正在连接执行后端… (n / 3)`、`无法连接...`（含连接错误详情）或 `尚未检查后端连接。`；未连接时 Start 禁用。
2. **操作区（operator panel）**：左侧“已执行测试时间 / Elapsed testing time” `mm:ss` 与“测试用例进度 / Test-case progress”进度条/状态；右侧绿色 **开始测试 / Start Testing**、红色 **停止测试 / Stop Testing**。
   - 进度状态：启动中显示不定圆环+`loading`；启动出错显示红色图标+`error`+错误文本（若有待确认启动则显示 **重试 / Retry** 按钮）；空闲/运行中显示 `已执行 {completed} / {total} 个测试用例`（总数未知时 `已执行 {completed} 个测试用例（总数未知）`，未运行显示 `尚未开始运行。`）。进度百分比 = 已完成叶子 Step 数 / 计划叶子 Step 总数（重复执行 Step 不增加测试用例分母）。
   - **开始测试** 在 `locked`（运行中/busy/恢复中/待确认启动）或后端未连接时禁用；**停止测试** 仅在运行中且非 busy 时可用，点击即向后端请求中止当前 Run（不发取消 HTTP 的 abort 信号；按钮 loading 表示请求处理中）。
3. **运行摘要（summary panel）**（开始一次运行后显示）：序列号（SN）、产品编码、配置（Profile）、开始、结束、时长（Duration）、状态（Status；启动 loading/error 时显示 `loading`/`error`，否则最终 verdict 本地化）。主运行结束后，主表区域叠加半透明大判定水印（Pass/Fail/Abort/Inconclusive）。
4. **合并主表**：标题 `测试计划 / Test Plan: <名称> | 测试项 / Test Items: <数量> | 测量结果 / Measurements: <数量>`；右侧 **自动滚动 / Autoscroll** 开关（默认开）与运行状态 chip；表格固定列为 `#`、步骤（Step）、动态结果列、时长（Duration）、时间戳（Timestamp）。表格高度自适应视口，运行行高亮/旋转进度图标，自动滚动保持当前运行 Step 可见（关闭则不动）。
5. **额外结果表**（若有非标准测量结果表）：位于主表下方、以独立可展开面板（accordion）列出，每个面板标题显示表名（或 Step 名/结果 ID）与元数据 `Step 名 · 渲染器 · 行数`，展开后通用表格按该表自己的显示列/顺序/标题/类型渲染任意插件表。
6. **运行日志面板**（当 Preferences 开启“显示运行日志”）：可折叠/展开（默认展开）、标题 `运行日志 / Run log (<过滤后条数>)`、显示 `日志等级: <level>`；展开时上方有分隔条可拖拽调整高度（最小 80px，最大视口高度-260）以及 **收起日志/展开日志** 按钮；内容用虚拟列表渲染，空时提示“当前日志等级下没有日志。”。

### 4.2 启动一次测试（完整流程）

1. 点击 **开始测试 / Start Testing** 打开 **开始测试 / Start Testing** 对话框（运行/启动锁定时按钮禁用，无法打开；对话框在 busy 时 persistent，避免误关）。打开时会清空上一轮 SN/产品编码/查询结果并刷新 Profile 列表，焦点自动落在 SN。
2. 输入 **序列号 (SN)** 与 **产品编码 / Product Code**（均必填，字段下方错误提示 `此项必填。`；后端另有 trim/非空/长度≤256 校验）。输入任何变化都会作废已有 DUT 查询结果、预览与计划列表，需要重新查询。
3. 点击 **搜索 TapPlan / Search TapPlans for Product**（首次查询动作同时完成两件事：先查询 DUT 信息，再用返回快照的产品编码搜索 TapPlan）。查询失败时按钮文案变为 **重试 DUT 信息查询 / Retry DUT Lookup**，对话框不关闭，显示 `DUT 信息查询失败` + 后端错误 + “可以修改序列号或产品编码后重试，或直接重试查询。”；可修改字段或直接重试。若 lookup 成功但计划搜索失败，则弹出错误通知并保留只读预览；无匹配计划显示 warning（无包含该产品编码的 TapPlan；若演示计划可用提示使用 `DEMO-1000`）。
4. 核对 **DUT 信息（只读）/ DUT Information (read-only)** 预览（成功查询后显示）：序列号、产品编码、数据来源（`source`，例如 `OperatorInput` 或上游 `MES`）、获取时间（`retrievedAt` 本地化）、上游版本（`upstreamRevision`，非空才显示）、查询有效期至（`expiresAt` 本地化）、**DUT 属性 / Attributes**（逐项键值；无属性显示 `未返回属性数据。`）。页面只依赖 `POST /api/v1/dut-info/lookups` 的标准响应，不感知后端选择 `OperatorInput` 还是内置 `Http`（MES/WebAPI）适配器；后者由 Execution API 配置，见[后端使用手册](../backend/user-manual_CN.md)。底部说明“以上信息来自不可变的查询快照，开始测试时仅引用本次查询。”——此区域只读，不能编辑/写回 DUT 配置或上游系统。
5. 在 **TapPlan** 下拉选择匹配计划（查询成功后默认自动选中第一个；下拉项显示计划名，详情 chip 显示文件名与步骤数）；在 **当前配置 / Selected profile** 下拉选择 Profile（若打开时无 Profile 会提示 `尚未选择配置。请先打开设置。`；更改 Profile 会立即调用会话选择接口，失败在对话框内显示错误）。
6. 当 SN/产品编码非空、DUT 查询成功、计划列表已获取、已选中计划、Profile 存在、非 loading/busy/恢复中且未被锁定（或锁定仅因本待确认启动的相同身份/计划/Profile 指纹）时，绿色 **运行选中的 TapPlan / Run Selected TapPlan** 可用。点击后对话框立即关闭，回到主页面进度区显示 `loading`（不会在对话框中等待）。
7. 启动成功：进度区恢复用例计数与进度条，摘要栏出现，进入运行状态；主表显示 PlanLoaded 导入的测试项，结果/日志通过 SignalR 实时到达（并以 REST 轮询/快照兜底）。启动失败：
   - 可恢复错误（网络/5xx/暂时失败等）：进度区变红显示 `error` 与错误文本，并出现 **重试 / Retry**；待确认启动（含相同 `idempotencyKey` 与已完成的 profile/plan 选择标记）保存在 `sessionStorage`，点击重试或刷新后继续用同一请求/幂等键，不会重复创建 Run；若用不同身份/计划/Profile 重新打开对话框，会提示需先在 Execution 页面重试旧的待确认启动。
   - 不可恢复错误（如 400/409/404）：清除待确认启动与本地恢复数据（404 还会释放旧会话），状态置 Failed，摘要标记 Abort；错误按场景显示（认证失效回登录卡片；其余可能显示在页面提示/通知）。
8. 运行期间：**开始测试** 被锁定；**停止测试** 可点击请求中止；主表当前 Step 有运行指示，进度/时长每秒更新；页面可在宽限期内刷新/重新进入恢复（见 4.6）。运行结束（含中止/失败）后 `开始测试` 重新可用，可再次开始新测试（可复用同一会话，直到登出/关闭/后端重启）。

**TapPlan 搜索规则（当前后端默认）**：`ExecutionPaths:RequireProductCodeInFileName=true`（默认）时，仅当计划**文件名**（不区分大小写）包含查询的产品编码（由 lookup 快照的 `productCode` 传入）才匹配；设为 `false` 时后端按计划名、文件名或计划 XML/文件名的 `ProductCodes`/`产品编码` 元数据不区分大小写匹配。界面提示中的“文件名、计划名称或 ProductCodes 元数据”描述的是关闭文件名限制后的完整规则；默认配置下若搜不到计划，请确认产品编码出现在 `.TapPlan` 文件名中（或请管理员调整配置）。

### 4.3 运行中的结果表与显示

- **表头来源（Runner 元数据）**：尚未收到任何结果表前，主表动态列取自后端 `GET /api/v1/settings` 返回的 `resultDisplay.columns`——即 Runner Host 的 `Runner:ResultDisplay` 配置经控制 Runner 计算出的有效默认列（默认六列：Result Name / Result / Low / High / Unit / Verdict，可重命名/重排/隐藏列）。后端未提供时前端回退到本地旧六列。
- **首张标准测量表到达后**：主表列切换为该结果表 `Display.Columns`（同样的配置投影）；后续标准测量表沿用该显示 schema；任意列标题/顺序/是否显示以 Runner 配置为准，前端不写死列名。
- **自定义/非标准结果表**：不以通用测量 schema 展示的结果表进入可展开额外结果区，按 `Display.Columns` 与 `Display.Rows` 通用渲染：列标题、顺序、类型（数字右对齐，布尔/文本/日期等按 `ResultCell.Kind` 格式化）、任意插件列都不需要前端识别插件。隐藏/重命名/重排列不会丢原始数据。
- **判定与颜色独立于显示**：Pass（成功色）/Fail（错误色）/Abort（警告色）/Inconclusive（次色）/NotSet（无 chip，常显示空白）来自独立语义测量与 Step 终态；即使 Runner 配置隐藏 `Verdict` 列或重排列，Step/行判定、颜色、最终 verdict、水印与 Repeat 退役判定仍然正确。若 Verdict 列存在且测量行自带 Verdict 为 NotSet，主表可回退显示该 Step 终态判定。
- **行组织**：主表为每个 leaf Step 的每次 StepRun 展示一行/多行结果；同一 Step 重复执行且 Repeat 关闭时多次 StepRun 都会列出（按到达顺序/时长），Repeat 开启时只保留最近周期（见 4.4）。无结果行的步骤仍占位显示状态/时长；未出现在 PlanLoaded 中的孤立结果也会显示，避免静默丢失；同一计划若出现重复 Step GUID，按出现次序与 StepRun 配对。
- **Duration/Timestamp**：Duration 对单 Step 使用原始测量毫秒：`<1000 ms` 显示四舍五入的整数毫秒（如 `850 ms`），`≥1000 ms` 显示向下取整的整秒（如 `12 s`）；运行中超过 1 秒后每秒刷新整秒显示（不足 1 秒的运行中步骤不提前显示时长）；顶层计划摘要时长始终为向下取整整秒（`0 s` 等）。Timestamp 显示本地时间或本地化时间串。

### 4.4 Repeat 显示偏好（仅显示最后周期）

- 路径：顶栏 **偏好设置 / Preferences → 结果显示偏好 / Results display → 仅显示最后一个循环的 Step 结果 / Show last cycle step result only**（`settings.showLastCycleOnly`）。默认关闭；修改即时生效并持久化到本浏览器 `localStorage`（`cdpt.frontend.settings.v2`，旧的 `lastCycleResult` 值自动迁移）。
- 开启效果：同一 TestStep 的新 `StepRun` 开始（`stepStarted`/新一组结果/重试快照）时，前端将旧 StepRun 以及该 Step 的子 Step（父 Step 重复时为整个子树）的结果行、结果表与状态退役并从显示中移除；该 Step 显示最近周期的结果/时长/状态。迟到的旧 `stepStarted/stepFinished/result/snapshot` 因 `retiredStepRuns` 防护不会复活旧周期或改写新周期状态。
- 关闭效果：不退役历史，所有周期的 StepRun 与结果按到达顺序累积显示（Step 用例进度仍按计划叶子 Step 计一次）。
- 作用范围：**仅当前浏览器标签页的 Execution 结果显示**，不写入后端、不改变 Runner/OpenTAP 输出、TestLog、其他标签页/浏览器、服务端内存结果或 OpenTAP HTML 报告；对 Authoring Debug 结果表无影响；与任何可选测试库或 ComponentSettings 组件是否安装无关。刷新/重进页面后从本地偏好恢复开关值；后端仍保留完整事件流用于恢复/其他消费者。

### 4.5 运行日志

- 是否显示日志面板由 Preferences 的 `显示运行日志` 决定；日志级别由 `日志等级` 决定。运行启动时当前 `showLogs` 与 `logLevel` 随 StartRunRequest 发送（Runner 据此决定是否推送 OpenTAP 日志及最低级别；TestLog 文件仍按 Runner 配置写入）。页面已接收/已轮询到的日志在本地按所选级别过滤（Trace<Debug<Information<Warning<Error<Critical）；降低等级可看到更多已接收行，提高等级则隐藏低级别行。
- 面板展开时可用拖拽分隔条调整高度；虚拟列表只渲染可见行，适合大量日志；自动滚动主表只影响主表，不自动滚动日志。日志行含时间戳、级别与消息文本。
- 断线后恢复：重连时同步快照并从 `/logs` REST 重放补全日志，按“级别+时间+消息”去重避免重复；服务端日志流是诊断流，后端队列写满时可丢弃并计数（`DroppedLogs`），核心结果/控制事件不丢。`输出/runtime/testlogs` 中的每 Run TestLog 与 NLog 才是持久日志证据；API 重启后内存历史不可恢复。

### 4.6 停止、刷新/切换与断线恢复

- **停止测试 / Stop Testing**：仅在当前标签持有运行且非 busy 时可点；发送 `POST /sessions/{id}/runs/{runId}/abort`，后端 CAS 标记 Aborting 并向 Runner 发送 abort，超时强制终止；结束后终态为 Terminated/Abort（界面显示 Abort 判定与摘要）。重复点击/停止失败的错误显示在页面（认证失效抑制）。Execution 没有暂停按钮；后端 `pause-toggle` 对 OpenTAP 也是 no-op。
- **刷新页面 / 暂时断线**：浏览器刷新或 SignalR 断线后，页面在宽限期内（后端默认 `Execution:Lease:GracePeriodSeconds=8`）重连/重新认领会话，通过 `sessionStorage` 的 session/owner/run 标识恢复：Restoring → 状态/结果/日志轮询与快照补充，页面标题/摘要显示原测试信息；进度区可能短暂显示恢复中/锁定。超过宽限期仍无连接，后端会中止该会话活动 Run；重新打开页面会看到终态/错误并按新状态恢复，不能继续原运行。
- **切换到 Development 再返回**：路由切换不主动删除 Execution 的 session/run；返回 Execution 时 `connect()` 恢复同一会话（若连接保持则继续，若已断开按宽限期规则处理）。页面卸载仅停止本地计时，不删 session。
- **显式关闭/退出**：浏览器关闭标签页/隐藏页面会断开租约连接，后端按宽限期处理（可能中止 Run）；Execution **退出登录 / Logout** 会立即删除会话并中止运行；Development 页面隐藏/关闭会立即删除 Authoring 会话释放 Runner（不保存未保存的 TapPlan 修改）。
- **API 重启/会话丢失**：当轮询 status/snapshot 收到 404/不可恢复会话错误时，前端结束本地运行展示并按访问模式处理（LocalTrusted 自动重建新会话；RemoteAuthenticated 回到登录卡片/必要时重新登录）；此前的内存结果/日志不可恢复，摘要可能显示失败/终止，请重新开始测试。

### 4.7 启动失败/错误提示速查

| 界面现象 | 含义/处理 |
|---|---|
| 进度区 `loading` 不消 | 正在提交启动/等待后端接受（会超时或失败后变 error）；确认后端与 Runner 日志；网络极慢时等待/重试 |
| 进度区 `error` + 错误文本 + **重试** | 启动失败且保留了待确认启动（瞬时错误）：直接点重试，沿用相同幂等键/选择；若错误为 409/401/403 等不可恢复错误会清 pending，不会出现重试；根据错误文本处理（如 409 `session_busy` 等） |
| Start 按钮灰色 | 未连接后端、运行/启动中（locked）、恢复中、存在未确认启动或未登录（Remote）；等待/重试/停止/登录 |
| 对话框 `Search TapPlans for Product` 变 `Retry DUT Lookup` + 红 alert | DUT 信息查询失败（provider 不可用/后端错误/SN 或产品编码不合法）；修改输入或重试；`503` 为未注册 provider、provider 异常或内置 Http 连接失败/超时/非2xx；`502` 常因上游响应不符合快照契约（由后端配置排查）；`410`/`409` 过期/已消费需重新查询 |
| 无匹配 TapPlan warning | 默认配置按产品编码出现在 `.TapPlan` 文件名中搜索；无文件则需管理员放置/重命名或调整 `RequireProductCodeInFileName=false`；演示计划可用时用 `DEMO-1000` |
| Start 成功后按钮变灰并显示运行状态 | 正常运行中（运行锁定开启）；用 **停止测试** 结束或等待终态 |
| 停止后状态未立刻终止 | 后端发送 abort，Runner 优雅退出最多等待 `AbortTimeoutSeconds`（默认 15s），超时强制终止；之后应看到 Terminated/Abort。若界面仍无变化，检查后端日志 |
| 结果表列与预期不同/缺少 Verdict | 列由 Runner `Runner:ResultDisplay` 经后端元数据/结果表 display 决定；隐藏列不影响业务判定/颜色/水印；请管理员检查配置后重启 API（见后端手册 8.1） |

## 5. Development 工作区操作指南

### 5.1 登录与初始加载

1. 在 `multi` 模式点击顶栏 **模式 / Mode → 开发 / Development**，或在 `development` 构建下直接访问 `/development`。未登录显示开发登录卡片（用户名默认 `admin`，密码空）；输入 CDPT 账号密码点击 **登录 / Sign in**。
2. 登录成功后显示加载卡片（`正在加载 TapPlan、Bench 配置和组件…` / 打开计划时 `正在打开 TapPlan...`），后台创建 Authoring Runner 会话、读取计划列表与设置概览、把会话绑定到当前 Bench Profile 并加载 Bench 详情；默认计划下拉选中列表第一个文件（不会自动打开）。
3. 主界面顶部为开发工具栏：标题 **开发模式 / Development Mode**、**会话就绪 / session ready**（或错误/无会话提示）状态、标签页 **TapPlan 编辑器 / TapPlan Editor** 与 **调试 / Debug**（实际标签英文 `TapPlan Editor`/`Debug`），其下是计划/Profile/组件操作行与 dirty/saved chip；再下方为计划编辑主区（左侧计划浏览器 + Step 序列，中间/右侧 Step 属性面板）或调试主区（左侧步骤树、右侧调试计划与调试输出）。

### 5.2 计划文件与 Bench/组件选择（工具栏）

| 控件 | 启用条件/行为 |
|---|---|
| TapPlan 下拉（`planFiles`，显示 fileName） | 列出配置 TapPlan 根目录顶层 `.TapPlan`；已有活动计划/调试活跃/忙时禁用 |
| **打开 / Open** | 选中文件存在、无活动计划、非忙、非调试活跃时可用；打开当前下拉选中的计划（替换/载入到 Runner），显示计划警告对话框（如有 XML/DLL 不匹配/DLL 缺失等 warnings），资源问题显示横幅/Step 图标；`dirty=false` |
| **关闭 / Close** | 有活动计划、非忙、非调试活跃时可用；若 `dirty` 弹出确认“当前 TapPlan 有未保存修改。确定：保存并关闭 / 取消：不保存直接关闭”：确定则先保存（失败则不关闭），取消则丢弃修改并关闭；关闭后清空 Step/草稿/Debug/警告，解锁 Profile 与组件操作 |
| **新建 / New** | 仅 TapPlan 编辑器标签且当前无活动计划、非忙时可用；弹出“新建 TapPlan”对话框：输入以 `.TapPlan` 结尾、不带目录的文件名（提示：TapPlan 只保存到配置的 TapPlan 目录）；创建成功即保存到磁盘并成为活动计划、`dirty=false`；重名/非法名/越界返回错误 |
| **保存 / Save** | 有活动计划且非忙可用；若当前计划有资源问题集合（`plan.issues`）先弹出确认“该 TapPlan 有 N 个缺失或无效的资源引用。保存会保留当前已解析的值，并清除无法解析的引用。是否继续？”；确认后保存当前活动文件并刷新计划列表（辅助刷新失败不影响保存成功）；成功后 `dirty=false` |
| **另存为 / Save As** | 有活动计划且非忙可用；弹出“TapPlan 另存为”：输入与当前文件名不同的新文件名（不带目录）；省略扩展名自动补 `.TapPlan`，其他扩展名报错；不能与当前计划同名（提示 `新文件名不能与当前 TapPlan 文件名相同。`）；目标已存在/非法/越界由后端拒绝；原文件保持不变，成功后活动计划切换到新文件、`dirty=false` 并刷新列表。有资源问题时同样先确认保存 |
| **刷新 / Refresh** | 非忙、非调试活跃时可用；若 `dirty` 先确认是否在刷新前保存（确定则先静默保存，失败则中止；取消则中止）；随后删除旧 Authoring 会话/释放 Runner、新建会话、重新加载计划列表/设置/Bench、清空类型缓存与 Debug 状态；若刷新前有当前计划文件则尝试重新打开（否则无计划时打开列表第一个）；成功提示“已刷新插件、配置和 TapPlan。” |
| **Bench 配置 / Bench Profile 下拉** | 仅无活动计划、非忙、非调试活跃时可用（列表来自 `settingsOverview.profiles`，当前值 `profileName`）；切换会先更新会话 Profile、再更新全局 Profile 并重载 Bench/刷新类型缓存，任一步失败由切换状态机回滚并显示错误（`benchProfileSwitch`）；保存 Profile 后若计划已关闭不自动重开旧计划 |
| **Bench 详情 / Bench Details** | 无活动计划、Bench 已加载、非忙时可用；打开 Bench 编辑器对话框（见 5.3） |
| **组件设置 / Component Settings 下拉 + 编辑组件 / Edit Component** | 仅 TapPlan 编辑器标签且无活动计划、非忙；下拉列出 `settingsOverview.components`，默认优先 `OpenTap.EngineSettings`；选择后点击编辑打开通用组件设置对话框（同 Settings 菜单） |
| **添加组件 / Add Component** | 仅 TapPlan 编辑器标签且无活动计划、非忙时可用；打开“添加 Component Settings”对话框：只列出已加载 DLL 中发现但 Settings 下尚无对应 XML 的组件类型；选中后点击 **添加 / Add** 创建（写入默认 XML 值）并刷新概览、自动选中新组件；无可用项显示“没有发现缺失的 ComponentSettings；DLL 与 Settings 已同步。” |
| dirty/saved chip | 计划有未保存修改显示 `TapPlan 未保存`（warning），否则 `已保存`（success）；保存/另存/关闭/刷新/新建成功后更新 |

**Profile/组件在计划打开后锁定**：已有活动计划时 Bench Profile 下拉、Bench Details、组件编辑/添加均禁用，避免编辑中的计划与 Bench/组件状态不一致；关闭计划（必要时先保存）或刷新释放后再操作。调试活跃时 Close/Refresh/Profile 切换等也被禁用（需先中止调试）。

### 5.3 Bench 配置编辑器（Bench Details）

- 打开后为三栏布局：左侧 **配置 / Profiles** 列表（显示 Profile 名；顶部 **添加 / Add** 新建 Profile 对话框输入配置名称创建；**删除 / Delete** 需 `window.confirm("Delete Bench profile '<name>'?")` 确认）；中间按 **仪表 / Instruments**、**DUT**、**连接 / Connections** 三组展示资源（可 **添加资源 / Add Resource** 从插件类型列表搜索选择并添加；选中资源可改名 **名称 / Name**、**删除资源 / Delete Resource**；资源名称为空/非法时后端校验）；右侧为所选资源的参数编辑区（通用 `ParameterEditor` 渲染标量/只读/资源选择等，资源缺失显示候选列表；参数变更即时反映在草稿，提示“资源已更新。保存配置后持久化。”）。
- 添加资源对话框按当前组 `kind`（instrument/dut/connection）懒加载 `getSettingResourceTypes`，可按显示名搜索并按组展示；选择类型点击 **添加 / Add** 后资源加入草稿；类型列表保持打开可继续添加（状态栏提示）。
- 保存配置：点击 **保存配置 / Save Profile** 调用 `saveBenchProfile` 提交 `{instruments, duts, connections}`（名称/参数/启用状态）。若后端诊断含 obsolete 值（XML 中存在 DLL 已不再支持的字段），先 `window.confirm` 提示将移除这些值，确认才保存；保存成功重新获取 Bench 草稿与 `settingsOverview`，若保存的是当前 Profile 且当前无未保存计划则 `refreshAfterProfileSave()`（重新绑定会话 Profile、重载类型/概览/Bench，若仍有打开的计划则重新打开它），否则仅提示“Bench 配置已保存到 XML。”并保持当前计划/编辑状态；保存失败显示错误并保留草稿（后端会回滚缓存/XML）。
- **Result Listener 不在 Bench 编辑器内**：它由 OpenTAP `OpenTap.ResultSettings` 组件设置管理（由通用 ComponentSettings 编辑器/或外部 OpenTAP 安装配置）；Execution 的 Profile 详情只读展示结果监听器名称。
- 关闭编辑器不影响已保存内容；未保存的草稿仅存在对话框生命周期内，关闭后丢弃（需要时重新打开）。

### 5.4 TapPlan 编辑器：步骤树与属性

- **计划浏览器/步骤树**（左侧）：树形显示当前计划的 Step（Racine）；顶部工具：**添加 Step / Add Step**、**复制 / Copy**、**粘贴 / Paste**、**删除 / Delete**、**参数 / Parameters**（打开 TapPlan 参数管理器）、**输入 / 输出 / Input/Output**（打开绑定面板）。提示 `Ctrl+C / Ctrl+V / Delete · 拖拽 Step 可排序`。
- **添加 Step**：点击 **添加 Step / Add Step** 打开对话框（首次打开懒加载 `getStepTypes` 插件清单）：搜索 Step（显示名/类型名过滤）、按插件组分组选择类型；可选 **添加为 {name} 的子 Step / Add as child**（仅当选中 Step 可接受子节点时，否则子 Step 以选中 Step 后的兄弟添加）；输入 Step 名称（可空，默认类型显示名）；点击 **添加 / Add** 后调用后端添加并回到树中选中新 Step；对话框保持打开、类型选择重置，可连续添加。
- **选择 Step 与属性面板**：单击树节点选中（`selectedStepId`），右侧显示 **Step 属性 / Step Properties** 与路径、**多步编辑 / Multi Edit** 按钮（选择两个及以上 Step 时可用：打开 `多 Step Annotation 编辑` 对话框，用 OpenTAP 多对象 Annotation 合并预览同名字段，修改后一次性写回每个选中 Step 并标 dirty）、**Step 名称 / Step Name** 文本框、**启用 / Enabled** 开关、**补充参数 / Additional Parameters** 区（显示 `AuthoringPluginParameter`：按参数类型/只读/枚举/资源候选渲染；资源参数带选择器；布尔/数值/字符串等控件；每个参数下显示当前值/默认值/分组/描述等提示）；**应用 Step / Apply Step** 按钮 + 状态文字（`Step 有未应用修改。` / `Step 与 Runner 同步。`）。
- **修改与 Apply**：修改名称/启用/补充参数后 `stepDirty=true`（草稿）；点击 **应用 Step** 时会把当前输入 blur、等待该 Step 的 Annotation 写入队列清空（有 Annotation 错误时中止 Apply），调用后端 `applyStep` 提交变化/用户新选择的参数；响应仅合并回该 Step，成功 `dirty=true, stepDirty=false`，提示“Step 已应用到 Runner（保存 TapPlan 后持久化）”。**未点击 Apply 的草稿不会发给后端；未保存 TapPlan 时修改只在 Runner 内存，关闭/刷新会丢失**。
- **复制/剪切/粘贴/删除/上下文菜单**：树节点右键菜单（或工具栏）：**复制**（取 Step XML 到系统剪贴板，提示已复制）、**剪切**（复制后删除，标 dirty）、**粘贴**（读取剪贴板 XML 插入为选中 Step 之后；剪贴板空/不可用报错）、**删除**（删除选中 Step 并标 dirty）；快捷键 Ctrl+C/Ctrl+V/Delete 在焦点不在输入框/弹层时生效；删除后提示“Step 已删除（保存 TapPlan 后持久化）”。剪切/粘贴/删除仅即时作用于 Runner 内存计划，仍需 **保存 TapPlan** 持久化。
- **拖拽排序**：拖动 Step 到目标 Step 的上 1/4（之前）、下 1/4（之后）或中间（作为子 Step，仅 `canAcceptChildren` 的 Step）；非法目标（自身/后代/非容器中间）不高亮；放下后调 `moveStepTo` 并标 dirty；拖动中有自定义行幽灵预览与禁止拖动指示。
- **计划警告/错误**：打开计划若有 warnings（例如部分 Step/参数无法用已安装 DLL 加载）弹出 **TapPlan 警告 / TapPlan Warnings** 对话框及说明“部分 Step 或参数无法用当前已安装的 DLL 加载。编辑器只显示当前插件支持的 Step。”；可关闭对话框，问题本身保留在计划/资源问题集合中（见 5.7）。
- **懒加载 Annotation**：打开计划后每个 Step 的 `annotations` 可能为 `null`（后端延迟加载）；选中 Step 时 `ensureStepAnnotations` 调 `getMultiAnnotations` 拉取并回填到该节点（不影响其他 Step 草稿），随后属性面板渲染该 Step 的 Annotation 树与补充参数。

### 5.5 Annotation 渲染与写入（属性面板内）

- 属性面板中的注解区按后端节点 `Kind`（`annotationRegistry` 映射的渲染能力）渲染：标量文本/数字/布尔/枚举/多选/flags、只读字段、可见/启用条件、错误列表、单位/描述/示例/帮助链接、资源候选（`choices`，选择有效资源）、文件/目录路径（可浏览服务器路径选择/输入，受后端 `FilePathRoots` 限制）、列表/表格（`CollectionRows`/`Columns`/`CanAdd`/`CanRemove`：集合编辑器可增删行/列、固定大小、行内编辑）、嵌套成员（`Members`/`Forwarded`）、菜单项/动作（`MenuItems`）、自定义类型扩展（`CustomType`）等。未知或未实现的能力退化为通用字段/集合，不按插件类型分支。
- **字段级写入**：编辑 Annotation 字段（失焦/选择/回车/集合应用/菜单动作）会入队串行写入后端（`setAnnotation`/`setMultiAnnotation`），界面显示 pending/错误状态；写入响应只合并发起 Step 的 annotations/issues/warnings（`applyAnnotationPatch`），不会覆盖用户已切换到其他 Step 的草稿。失败时字段旁显示错误图标与后端原因，保留用户草稿直到该字段写入成功；其他字段成功不会清除该错误。顶部/属性区有 busy/operation 提示；保存 TapPlan 前会等待/由 Apply 等待所有 pending 写入。
- **资源参数/缺失资源**：Step 的补充参数中资源类型字段显示为资源选择器（候选来自当前 Bench Profile 实现对应接口的资源/列表；`resource-list` 可为 `[]`）；若后端 `PlanLoader` 标记了缺失/无效资源（`issues`），该字段在选中有效候选前显示为空/空列表（草稿不自动采用无效旧值），红色问题由 5.7 管理；选择有效候选仅标记待应用，必须点击 **应用 Step** 才会写回并让后端清除该 Step/该参数的问题（`buildApplyStepParameters` 只提交用户新选择的资源/变化字段）。关联其他字段的 Apply 不会误清除未解决资源的问题。
- **多步编辑**：选中 2+ 个 TestStep 后点击 **多步编辑 / Multi Edit**，加载 `getMultiAnnotations(stepIds)` 的多对象合并描述；同名字段显示共同值/差异/可选状态，只读或不适用字段隐藏（`HideOnMultiSelect`），列表/flags/多选使用结构化 `Values` 往返；应用调用 `setMultiAnnotation(stepIds, member, value, values)` 写入每个 Step，返回最新计划并标 dirty；写失败/未知值/异常由后端回滚并显示错误，草稿保留。选中少于 2 个提示“请至少选择两个 TestStep。”
- **文件/目录选择器**：文件/目录参数显示 **选择文件 / Select File** 或 **选择目录 / Select Directory** 打开对话框；默认浏览根为 `TAP_PATH`（`fileBrowserRoot`）；可切换服务器路径视图输入绝对路径并用 `files/validate` 校验存在/目录/文件/父目录提示；选择后回填字段。路径值是否允许在根外由后端参数校验决定（浏览仅限可信根）。

### 5.6 参数化与 TapPlan 参数管理器

- 在 Step 属性的参数菜单（每个参数行）选择 **参数化... / Parameterize...**（可到当前 Step 或 TapPlan/TestPlan 作用域）→ 打开 `ParameterCreateDialog`：显示来源 `{step} / {member}`、作用域（TapPlan 或 Step）、参数名称（留空使用默认名；提示“同名且类型兼容的已有参数会被合并”）；确认后调用 `createParameter`，后端把该成员绑定到新/已有参数并返回最新 plan；状态提示“参数已更新，保存 TapPlan 后持久化。”并标 dirty。取消参数化/编辑所属参数通过参数菜单中的 **取消参数化 / Unparameterize**、**编辑所属参数... / Edit owning parameter...** 等动作。
- 工具栏/属性区 **参数 / Parameters** 打开 **TapPlan 参数 / TapPlan Parameters** 管理器：左侧搜索框过滤参数、参数列表（名称/作用域等），右侧参数值编辑、绑定成员表（成员、Step 路径、**定位 Step / Locate Step**、**取消绑定 / Unbind**）、**删除参数**（确认“删除参数“{name}”并解除其全部成员绑定？”）；无参数显示“暂无参数。请在 Step 属性的参数菜单中选择参数化。”；无绑定显示“该参数没有绑定成员。”；选择参数后显示值与绑定，未选择提示“选择一个参数以查看值和绑定。”。
- 修改参数值：在参数管理器中编辑值（标量/资源/列表等按类型）→ `updateParameter` 返回最新计划并标 dirty（提示“参数已更新，保存 TapPlan 后持久化。”）；**取消绑定** 调用 `unbindParameter(scopeStepId, name, stepId, member)` 从该成员解绑但不删除参数；**删除参数** 调用 `deleteParameter` 解除全部绑定；定位 Step 关闭/切换选中并确保该 Step 加载 Annotation。所有参数化变更都在 Runner 内存计划中，需保存 TapPlan 才写入磁盘。
- 参数的作用域与命名规则由后端 OpenTAP 动态成员决定（CDPT 不建独立参数表）；参数支持的类型/默认值/只读性以属性面板返回的 Annotation 为准；类型不兼容/同名合并失败等错误显示顶层/对话框错误。

### 5.7 Input/Output 绑定与 Input<T> 引用

1. 点击工具栏 **输入 / 输出 / Input/Output** 打开面板（`getInputOutput` 拉取当前计划的 Links 与 References）。面板含搜索框（搜索输入/输出绑定）与两个列表区：**Output 绑定 / Output Bindings**（普通成员绑定到 Output：显示输入、输出、来源、可用时机 `availability` 等；无绑定显示“当前没有普通成员绑定到 Output。”）与 **Input<T> 引用 / Input<T> References**（显示输入引用及已连接来源；无引用显示“当前 TapPlan 中没有 Input<T> 引用。”）；点击 **定位 Step / Locate** 关闭面板并选中关联 Step。
2. 绑定 Output：在 Step 属性/Annotation 的输入节点上点击 **绑定 Output... / Bind Output...**（或面板中相应输入行的绑定按钮）→ 加载 `getAvailableOutputs(sessionId, stepId, member)` → 打开 **选择 Output / Select Output** 对话框：可按 Step、成员或类型搜索（搜索框 `Search Steps, members or types`）；候选按作用域/类型过滤，兼容项列出（Step 路径/成员/显示名/类型/可用时机 `availability` 描述如输出何时可用）；不兼容或因作用域隐藏的候选不显示，底部提示“另有 N 个输出因作用域或类型不兼容而隐藏。”；无兼容项显示“没有找到可用于该输入的输出。”。选择后 `assignInputOutput` 绑定并更新 plan、标 dirty，面板/提示“输入/输出绑定已更新，保存 TapPlan 后持久化。”。
3. 解绑/更改：已绑定的输入可点击 **取消 Output 绑定 / Unassign Output**（`unassignInputOutput`）；Input<T> 对象可打开 **Input Reference / 输入引用** 编辑器（`InputReferenceEditor`）选择/清除 Source Step 与成员（`setInputReference`，传 null 清除）；面板中的解绑/操作同样更新计划标 dirty。
4. 绑定只改变 Runner 内存中的 TapPlan，必须 **保存 / Save** 才持久化；失败的绑定/权限/兼容性错误显示在对话框或页面错误区；绑定关系与候选可用时机由后端 OpenTAP 插件反射决定，前端不识别插件类型。

### 5.8 调试（Debug 标签）

- 点击顶部 **调试 / Debug** 标签进入调试布局：左侧仍是计划步骤树（支持右键菜单，见下），右侧上方为 **调试 TapPlan / Debug TapPlan**（显示计划文件名、Profile、提示“右键点击 Step 可设置断点、运行或跳转。”），下方为 **调试输出 / Debug Output**（状态 chip、状态文本、测量结果表、日志）。
- 调试前：若 TapPlan 有未保存修改，点击 Run/Run Selected Step 会自动先静默保存（保存失败则不启动）；无 fileName/无 Bench Profile 时报错并中止；开始新调试运行会清空上次 results/debugResultTables/logs/各 Step 时长，并把 debug 状态置 `starting`；breakpoints 列表来自当前树右键/工具；调试轮询由 `DebugEventPoller` 串行发起 `events?after=`。
- 控制按钮：
  - **运行 / Run**：未处于调试时启动完整计划调试（`mode: 'run'`）；当调试已暂停时该按钮文案变为 **继续 / Resume**，点击仅恢复运行到下一个断点/结束（不重置结果、日志、断点）。
  - **运行选中 Step / Run Selected Step**：选中一个 Step 后以 `mode: 'single'` 运行该 Step（`stepId` 指定），需非活跃调试/可启动状态；可来自右键“运行此 Step”。
  - **暂停 / Pause**：仅 `running` 时可用，向后端发 `pause`（后端在当前 Step 边界/下一个可中断点暂停）；**单步 / Step** 仅 `paused` 时可用（执行一个 Step 后再次暂停）；**跳转 / Jump** 仅 `paused` 且有选中 Step 时可用（`jumpDebug(stepId)`，跳到选中 Step 并在目标处再次暂停，见后端 AuthoringDebugger）；**中止 / Abort** 在 `starting/running/paused` 活跃时可用，取消调试并收集终态。按钮在 busy/无会话等条件下整体禁用；Pause 请求后在状态变 `paused` 前按钮仍按当前状态控制。
- 断点：在步骤树/调试步骤列表右键目标 Step 选择 **设置断点 / Set Breakpoint** 或 **清除断点 / Clear Breakpoint**；或 **清除所有断点 / Clear All Breakpoints**；调试活跃时断点变更立即调用 `setDebugBreakpoints` 同步（`toggleBreakpoint` 等待同步），非活跃时只更新本地列表并在下次 `debugStart` 传入；新会话/重载重置断点。
- 单箭头指针与状态：树上只显示一个当前/下一执行位置箭头（`debugStepPointer`：暂停优先 `pausedAtStepId`，否则 `currentStepId`，终态清空；步骤间隙保持当前 Step，不闪烁）；状态 chip 颜色（paused warning、running/starting primary、completed success、terminated/failed/error 等 error、idle 默认）；状态文本显示“已暂停在 {name}”“正在运行 {name}”“最后执行的 Step：{name}” “运行结束”或“当前没有调试运行”。后端事件 `debugState` 更新状态/当前/暂停 Step，`breakpointHit` 置暂停，`stepStarted/stepFinished` 更新指针与 Step 时长，`runCompleted` 更新终态，`error` 显示错误。
- 调试输出：测量结果表使用与 Execution 相同的 schema 选择逻辑（首张 v2 `Measurement` 表 display 列 → 后端 `defaultResultDisplay.columns` → 本地旧六列）；v2 表按 `semanticMeasurements` 行 + display 行显示（`stepId/stepName/stepRunId`、各语义字段、display 值），非 Measurement/旧 `rows` 按 legacy 行显示；结果表与日志都随事件轮询增量更新；日志区按 `payload.level/message/timestamp` 显示，批量（约 100ms）合并，最多保留最近 500 行，可折叠、可拖拽高度（100..视口-260）。调试结果/日志仅存在于当前页面会话，**不会** 写入 Execution 的 API 运行历史，也不受 Preferences 的 Repeat 偏好/日志显示偏好控制（调试面板始终显示自己的结果/日志）。
- 调试 DUT 上下文：默认不注入任何 DUT 信息（`Runner:RunContext:AuthoringDebug:UseConfiguredContext=false`）；若现场管理员在 Runner `appsettings.json` 启用并提供合法快照，则 Debug 启动时该只读 DUT 快照会作为运行参数传给测试计划，供插件经 `CDPT.DutContext.Sdk` 读取（`RunDutContext.For(PlanRun)`）；启用但配置非法只会让本次 Debug 启动报错（`Authoring debug DUT context is invalid: ...`），不影响普通编辑/Execution。Debug 不修改 DUT 资源/Bench/组件设置；Execution 的 DUT 查询只在 Execution 启动流程中使用（见 4.2）。
- 结束/离开：调试终态（completed/terminated/failed/idle 等）后轮询自动停止，状态文本保持“运行结束”/最后 Step；点击其他计划操作/刷新/登出会重置调试状态；`Abort` 后等待后端事件收敛到终态并停止轮询；页面隐藏/关闭会删除 Authoring 会话，后端中止调试/释放 Runner。

### 5.9 资源问题、计划警告与保存确认

- **资源问题横幅**：打开计划存在 `plan.issues`（缺失/无效资源引用）且未针对当前问题签名手动关闭时，顶部显示红色告警条（`{count} 个 TapPlan Step 存在缺失或无效的资源引用。请选择有效资源，或在保存时确认。`），右上角大叉按钮 **关闭资源告警 / Dismiss**；**关闭仅隐藏当前问题集合的横幅**，不修改计划/不清除问题；同一问题集合、重新选择资源但尚未 Apply、切换 Step 等不会让横幅重新出现；重新打开受影响计划或问题集合变化（重新加载后签名不同）会重新显示。Step 上的红色问题图标由后端 issues 驱动，只有在该 Step 通过有效资源选择并 **应用 Step** 成功后才会清除；其他字段 Apply、无效值、拒绝写入、新建/加载/保存都不会错误保留或掩盖提醒（后端/前端按 `(stepId, parameter)` 追踪）。
- **保存时仍有问题**：点击 **保存 / Save** 或 **另存为 / Save As** 若计划仍有 issues，先弹确认“该 TapPlan 有 {count} 个缺失或无效的资源引用。保存会保留当前已解析的值，并清除无法解析的引用。是否继续？”；取消不保存；确认后保存成功会按后端行为清除无法解析引用，若仍有有效引用保留；保存失败保持 dirty 与 issues。**关闭** 带未保存修改的计划时按保存/不保存确认；**刷新** 带未保存修改时先确认是否保存。`planWarnings`（非致命加载警告，如不能加载的 Step/参数）在打开计划时以独立对话框显示，关闭对话框不改变计划状态；后端移除某类已不存在的 XML/DLL 字段/资源时会用诊断或保存确认提示。
- **Bench 诊断**：Bench 编辑器中 `diagnostics` 含 obsolete 提示时，**保存配置** 会先弹出确认“The Bench XML contains values no longer present in the DLL: ... Save and remove them?”；取消不保存。ComponentSettings 的 diagnostics 在组件对话框顶部以 warning 展示（“XML / DLL 不匹配”），保存列表/标量失败由后端回滚并显示错误。

## 6. Settings（动态 ComponentSettings）与安装/卸载插件

### 6.1 入口与两种模式差异

- 顶栏 **设置 / Settings** 下拉由 `ComponentSettingsManager` 提供：点击时按当前工作区来源（Execution→`/api/v1/settings/components*`；Development→`/api/v1/authoring/settings/components*`）刷新列表；每项显示 `displayName` 与 `groupName`。空时提示“没有可用的组件设置。”；加载中显示“正在加载组件设置…”。点击项打开 **ComponentSettingsDialog**。
- 禁用条件：Execution——远程未认证/需要登录 或 `locked`（运行中/启动中/恢复中/待确认启动）时 Settings 按钮禁用；Development——计划打开/Debug 活跃/处理中（页面传入 disabled）时禁用（PageHeader 的 Settings 在 Development 由 `settingsDisabled` 决定，组件下拉/编辑/添加也在工具栏按 !plan 条件禁用）。
- **Execution 模式**：只列出当前 OpenTAP Runner 实际发现并已存在 XML 存档的组件；打开后可查看并保存已实例化组件（`GET/PUT components/{typeName}`）；列表项可编辑，组件保存后后端校验/失败回滚；运行中 Settings 禁用，保存后元数据以实际后端持久化为准。
- **Development 模式**：同一通用编辑器；此外可 **添加组件 / Add Component**（仅列出已加载 DLL 发现但尚无 XML 的 ComponentSettings 类型，保存默认 XML 值并刷新）；工具栏的组件下拉/编辑/添加仅在无活动计划时可用；`Bench Details` 管理 Bench XML 资源，不使用 General 组件编辑器。组件保存后刷新 overview；计划打开时禁用避免编辑中状态丢失。
- **可选测试库组件**：核心 CDPT 不预置任何可选测试库组件；若现场安装了提供 ComponentSettings 的独立测试库，它只是普通菜单项（显示名/分组/字段由后端插件元数据决定），可像其他组件一样编辑/保存；卸载后菜单项消失，其余页面、运行、报告与 Debug 功能不受影响。

### 6.2 组件设置对话框（通用编辑器）

- 对话框标题为组件 `displayName`，右上角显示 `设置文件 / Settings file: <filePath>`（路径由后端返回，仅展示，前端不可编辑）；如 `diagnostics` 非空，顶部 warning **XML / DLL 不匹配** 及逐条诊断。
- **非列表组件（标量/属性型 ComponentSettings）**：`ParameterEditor` 渲染后端返回的 `parameters`（每项 `name/displayName/typeName/value/group/description/readOnly/options/resourceTypeName/resourceName/resourceCandidates`）；标量字段可编辑，标量只读禁用，枚举显示下拉/选项，资源字段显示资源选择器/候选项（`ResourceCandidates` 来自当前 Profile/资源列表；`Value`/`ResourceName` 同步规则由后端保障）；修改仅更新对话框草稿。
- **列表型组件**（`isList=true`）：左侧 **列表 / Items**（**添加 / Add** 打开 `itemTypes` 类型选择，显示类型显示名/全名；选中项显示 `name`/`typeName`；项可改名、启用/禁用开关、删除 **删除组件项 / Remove Component Item**）；右侧编辑选中项参数（同一 `ParameterEditor`）；无项提示“还没有组件项，请从左侧工具栏添加。”；添加项类型列表由后端反射 `ContainedType` 插件类型得到；未选提示“在左侧选择一个组件项以编辑参数。”。
- **保存前确认**：点击 **保存 / Save** 时检查 `unconfiguredComponentResources`：对启用项（列表）或标量组件自身中 `typeName==='resource'` 且 `value` 为空的参数收集字段，弹出确认“有 {count} 个必要的资源参数尚未配置：\n\n{fields}\n\n是否仍然保存？未配置的 Result Listener 在执行时会被跳过。”；确认后调用 `save`；取消不保存。
- **保存/错误**：`gateway.save(typeName,{parameters,items})`；成功后按钮 loading 结束、触发页面 `component-saved`/刷新 overview、组件列表刷新；失败通知错误并保留草稿（后端对列表/标量变更做缓存与 XML 快照回滚，未知资源/不兼容值/保存异常会回滚并报告错误；回滚不完整时错误中会列出）。对话框在 loading/saving 时 persistent，取消按钮禁用。
- **添加组件（仅 Development）**：**添加组件 / Add Component** 对话框只列出“已加载 DLL 中发现、但 Settings 下还没有 XML”的 ComponentSettings 类型（显示 displayName/groupName/是否列表），选择后 **添加 / Add** 调用 `createComponent(typeName)`，后端保存默认 XML 值并返回组件，前端刷新 overview、选中该组件并提示“组件设置 “{name}” 已创建，并写入默认值。”；无项提示无缺失组件。已有 XML 的组件请从 Settings 菜单/下拉编辑。

## 7. 常见问题与排障

| 现象 | 原因/处理 |
|---|---|
| Execution 一直显示登录卡片/提示 `Invalid username or password.` | 远程认证模式下账号/密码错误或角色不是 `Admin`/`ExecutionOperator`（后端 login 对非操作员也返回 401）。确认账号库（`output/runtime/data/users.bin`）中用户与角色，或让管理员调整；LocalTrusted 不应显示登录卡片，若显示请检查后端 `Execution:AccessMode` 是否为 `LocalTrusted` 且通过回环访问 |
| Execution 顶部提示无法连接/`Backend: disconnected` | 后端 Execution API 未启动/端口不匹配/代理目标错误；本机确认 `run.ps1 -Mode multi` 健康运行、`output/frontend` 与运行 Mode 匹配；生产检查 Nginx/代理到 `:5215` 的转发与 WebSocket 配置；检查浏览器 `sessionStorage` 是否被禁用（恢复能力降低） |
| 登录后一直停在 loading/恢复 | `restoring` 期间 `locked`，等待后端 `connect()`；若持续则查看页面连接错误/Network 中 `/health`、`/api/v1/settings`、`/api/v1/catalog/profiles`、`/api/v1/sessions` 是否失败；API 重启后旧 session 404 会被清理并重新登录/重建 |
| **开始测试** 灰色不可点 | 后端未连接；正在运行/启动中/恢复中/待确认启动（locked）；或 RemoteAuthenticated 尚未登录。停止并等待当前测试、点击重试/等待恢复或重新登录；确认页面没有隐藏的启动错误 |
| StartRunDialog 中 Profile 显示“尚未选择配置”或为空 | 后端 Catalog/设置未返回 Profile（Runner 控制进程/OpenTAP Bench 不可用或目录为空）；请管理员检查 `Runner:Runtime`、Runner 输出、`%TAP_PATH%\Settings\Bench` 与 API 日志；对话框打开时已尝试 `loadProfiles()`，可关闭重开 |
| 搜索 TapPlan 没有结果 | 默认 `ExecutionPaths:RequireProductCodeInFileName=true` 只按**文件名包含**产品编码匹配（不区分大小写）；确认计划文件位于 `ExecutionPaths:TapplanDirectory` 顶层且文件名含产品编码（如演示计划需 `DEMO-1000`）；若后端设为 false，则还会搜索计划名/XML `ProductCodes` 元数据；确认 API 的 TapPlan 根与 Authoring 一致 |
| DUT 查询失败 `DUT information lookup failed` 或重试无效 | 查看后端错误（`dut_provider_unavailable` 503：provider 未注册/抛错，或内置 Http 连接失败、超时、上游非2xx；`dut_provider_invalid_response` 502：无 attributes、坏 JSON、schema/时间/身份/attributes 非法；`dut_query_invalid` 400：SN/产品编码为空或 >256 字符）。按[后端使用手册](../backend/user-manual_CN.md)的 DUT Provider 章节检查内置 Http/MES 配置。修改 SN/产品编码会使旧 lookup 作废，重新查询；lookup 默认 300 秒过期、只能绑定一次，勿复用旧结果 |
| 启动后进度区红 `error`，有 **重试** | 启动瞬时失败（网络/5xx 等）且待确认启动仍在；点击重试或刷新会以同一幂等键重试，不会重复 Run；若持续失败查看后端 `output/runtime/logs/execution/*`、`runner/*`、`testlogs` 与 Run 状态（Runner 启动超时/配置非法等）。重试后仍失败请修复后端 |
| 启动报 409 `session_busy`/`session_not_ready`/`idempotency_conflict` 等 | 会话已有活动 Run/未选择 Profile 或 Plan/同幂等键不同载荷；停止当前运行、等待终态，重新打开 StartDialog 选择 Profile/Plan 再开始；必要时点 Logout 或刷新进入新会话（后端内存会话重置）；同一 pending 启动与相同输入重试即可复用 |
| 中途刷新/切到 Development 后回来，运行丢失或变成 Abort | 刷新/切换可恢复的前提是页面租约在后端宽限期（默认 8 秒）内重连成功；超过宽限期后端会中止活动 Run（Terminated/Abort）。检查网络是否中断过久、标签页是否被挂起；宽限期由后端配置，运营可按需调大；API 重启会丢失内存运行，需重新开始 |
| **停止测试** 无反应/运行不结束 | 确认按钮处于可点击状态（running 且非 busy），网络正常；后端会发送 abort 并最多等 `AbortTimeoutSeconds`（默认 15s）后强杀。仍不结束请检查 Execution API/Runner 日志与进程；必要时让管理员处理遗留 Runner（此操作可能丢该 Run 的证据） |
| 测量结果/日志缺失、重复或不更新 | 确认 `Backend` 状态（断线会走 REST snapshot/results/logs 补偿）；日志受 Preferences 的 `Show run log` 与 `Log level` 影响；运行锁定时无法修改设置；服务端日志流满载可能丢弃并计数但结果/控制不丢；API 重启后内存历史丢失，只能查 `output/runtime/testlogs` 与 NLog；SignalR 被代理阻断时前端以轮询兜底但实时性降低，检查 Nginx/Node 的 WebSocket upgrade 与 `access_token` 透传 |
| Repeat 开关开了但仍有历史结果/影响其他页面 | Repeat 仅作用于当前浏览器标签页的 Execution 显示：同一 Step 收到新的 StepRun 才会退役旧周期（父 Step 重复退役其子树），迟到的旧事件被忽略；关闭则累积全部周期。偏好存 `localStorage`，其他浏览器/标签页、Authoring Debug、后端/TestLog/OpenTAP 报告不受影响；若刷新页面后仍感觉异常，检查 Preferences 开关实际值（`cdpt.frontend.settings.v2`）与是否处于同一 StepRun（未开始新周期不会替换） |
| 结果表列与后端配置不一致/缺 Verdict | 列来自 Runner 元数据（初始默认表头）与该表 `Display`；确认实际运行 Runtime（`net8`/`net48`）的 `appsettings.json` 中 `Runner:ResultDisplay` 表名/Source/Title 正确；修改后需重启 API（初始表头控制 Runner 常驻）并重新开始运行；缺列会告警回退全部列；不要用显示列判断业务判定 |
| 非标准表没有显示在主表 | 非 Measurement schema 的表按设计进入主表下方 **可展开结果区**（每个表一个面板），点击展开查看；主表只显示首张 Measurement schema 与语义测量；隐藏列/额外表不影响判定 |
| **设置 / Settings** 菜单少组件或没有组件 | 对应插件/测试库未安装、安装到另一 Runner runtime（net8/net48 不一致）、或没有 XML 存档/实例化失败；确认 OpenTAP 插件目录（`TAP_PATH\Packages`、`Dependencies`、`PluginDirectories`）与 `Runner:Runtime`/`AuthoringRunner:Runtime`；组件列表来自控制 Runner，插件更新后重启 API 再查看。Add Component 只列尚无 XML 的已发现类型；没有缺失时提示已同步。核心不预置任何可选测试库组件，未安装时其不存在属正常 |
| Settings 按钮灰色/计划打开后无法切换 Profile | Execution 运行中/启动中/恢复中/待确认启动/未登录；Development 有活动计划或调试活跃或 busy。等待结束；Development 关闭计划（保存/丢弃确认）或中止调试；这是防止状态丢失的锁定 |
| 组件设置保存提示缺少资源并要求确认 | 字段 `typeName='resource'` 且未选择资源；Result Listener 等启用项未配置资源时执行会被跳过；点击取消补选资源，或确认保存（后端允许但运行时跳过该监听器）；可检查 Bench/Profile 是否提供候选资源 |
| Development 打开计划日志提示 XML/DLL 不匹配/部分 Step 不显示 | 计划引用了当前 DLL 未安装/版本不匹配的插件；安装对应 OpenTAP 测试库或升级插件/计划；警告对话框只说明不阻止打开；资源问题横幅/Step 红图标按 5.9 处理；保存时确认会移除无法解析/obsolete 的内容 |
| **另存为 / 保存 / 新建 / 打开** 报文件名/路径错误 | 只能使用配置 `TapplanDirectory` 根目录下的顶层 `.TapPlan` 文件：不含目录分隔符、`..`、绝对路径、非法字符/Windows 保留设备名、首尾空格或尾点；New/Open 必须显式 `.TapPlan`；Save As 可省略扩展名（自动补 `.TapPlan`）且显式扩展名只能是 `.TapPlan`（大小写不敏感）；Save As 必须与当前文件名不同且不能覆盖已有文件；Save 只能保存当前活动文件。检查 `%TAP_PATH%\Tapplans` 与两端配置一致；不要用链接/junction |
| Development 计划有未保存修改但关闭/刷新/切换被阻止或丢修改 | Close 的确认框“确定=保存并关闭/取消=不保存直接关闭”；Refresh 预先确认是否保存，保存失败会中止刷新；New/Open/Profile/组件切换在已有活动计划时被禁用（先 Close 或 Refresh）；关闭计划后未保存的草稿丢失；Debug 启动前会自动保存 dirty 计划，保存失败则不启动 |
| 调试按钮灰/断点无效/指针不更新 | 调试需已登录 Authoring、有活动计划、非 busy；Run/Run Selected Step 需要非调试活跃，Paused 时 Run 变 Resume；Pause 仅 running、Step/Jump 仅 paused、Abort 活跃可用；断点右键设置，活跃时同步到后端；无活动计划先 Open/New；检查 Authoring API/Authoring Runner 日志；终态/刷新后轮询自动停止 |
| 调试结果/日志为空 | 新调试启动清空上次结果/日志；需要计划实际执行并产生结果/日志（`getEvents` 轮询）；日志按事件 `log` 类型显示，最多最近 500 行；若插件未发布结果或 Debug 卡在 starting 查看状态与后端日志；Debug 不受 Preferences 日志偏好过滤 |
| 资源问题横幅消失后又出现/Step 红图标不消 | 横幅关闭只针对当前 `fileName+issues` 签名；问题集合变化/重开计划会重显（设计）；Step 图标必须在该 Step 对资源问题对应字段选择有效候选并 **应用 Step** 成功后才会清除；关闭横幅、修改其他字段不代替 Apply；保存确认可能清除无法解析引用从而改变问题集合 |
| 计划保存成功后列表仍显示旧名称/页脚 Build unknown | 保存成功后列表异步刷新（辅助刷新失败不影响保存），可点 **刷新 / Refresh**；页脚 Build 取 `CDPT_GIT_COMMIT` 或 git 短哈希，源码树未提交/未设置时为 `unknown`；版本取 `package.json`（v0.0.1-alpha.1 产品文档版本） |
| 页面看起来仍是旧构建/行为不一致 | 确认浏览器加载的是最新 `output/frontend`（`index.html` no-cache，但旧资产可能被代理/CDN 缓存）；硬刷新或重新部署；前端构建 Mode/API 基址是构建期内联的，修改后必须用 `script\build.ps1 -Target frontend -Mode ...` 重建，`run.ps1 -Mode` 只决定启动哪些后端进程 |
| 复制/粘贴 Step 报剪贴板不可用或为空 | 浏览器未授予剪贴板权限/非安全上下文（需 `http://127.0.0.1`/HTTPS/受信来源）或系统剪贴板没有 TestStep XML；允许剪贴板权限、手动复制 Step 后再粘贴，或使用右键/工具栏与可用的复制；空剪贴板提示“系统剪贴板中没有 TestStep XML。” |
| 日志/结果在刷新后消失（API 未重启） | 运行中刷新会从后端 sessionStorage 恢复并重放事件/日志；若仍在运行但结果暂空，等待快照/轮询/实时事件补齐；若后端 API 已重启，内存历史不保留（设计），查看 `output/runtime/testlogs`/NLog/Artifacts，并重新开始测试 |

## 8. 构建、启动与验证（前端相关）

| 任务 | 命令（在仓库根目录执行） |
|---|---|
| 构建后端+前端+NuGet（默认 `-Target all`） | `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\script\build.ps1 -Configuration Release -Mode multi` |
| 只构建前端（类型检查 + 生产构建 + 复制 `server\cdptServer.mjs`） | `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\script\build.ps1 -Target frontend -Mode production` |
| 启动/停止运行栈（只启动已构建产物，不编译） | `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\script\run.ps1 -Mode multi`；`... -Mode production`；`... -Mode development`；`... -Stop` |
| 前端类型检查 | `cd CDPT.Frontend; npm run type-check`（`vue-tsc --noEmit -p tsconfig.app.json`） |
| 前端单元测试 | `npm run test:unit`（`node --test tests/unit/*.test.ts`；当前源码清点 21 个文件、123 个 `test()/it()` 调用） |
| 浏览器回归（Playwright） | `npm run test:browser`（`playwright.config.ts`：baseURL `http://localhost:5175`、Chromium、channel `PLAYWRIGHT_CHANNEL` 或 `msedge`、locale en-US、viewport 1366×768、失败截图；`webServer` 执行 `npm run dev -- --port 5175 --strictPort`；用例通过 `page.route`/`routeWebSocket` mock REST 与 SignalR；需已安装 npm 依赖与本机 Edge/Chromium） |
| 直接 Vite 开发（仅开发） | `cd CDPT.Frontend; npm run dev`（默认 :5173，开发代理目标读 `CDPT_EXECUTION_API`/`CDPT_AUTHORING_API`，可用 `--port` 改端口） |

- `build.ps1 -Target frontend` 参数：`-Mode multi|production|development`、`-FrontendOutputDirectory`、`-ExecutionApiBaseUrl`、`-AuthoringApiBaseUrl`、`-NoInstall`（跳过 `npm ci`）；成功输出 `output/frontend/index.html`、`assets` 与 `server/cdptServer.mjs`，仓库不含 `dist`。`run.ps1` 必须能找到 `output/frontend/index.html` 与 `server/cdptServer.mjs`，否则报构建缺失；`run.ps1` 会等待前端 `/health` 返回 200（前端进程退出/健康检查失败会报 `CDPT startup timed out` 并需查看 `output/runtime/logs/frontend-process.log(.err)`）。
- 前端构建期环境变量（Vite，写入产物）：`VITE_APP_MODE`（multi/production/development，权威）；`VITE_EXECUTION_API_BASE_URL`、`VITE_AUTHORING_API_BASE_URL`（默认空→同源 `/execution-api`、`/authoring-api`，可通过 `build.ps1 -ExecutionApiBaseUrl`/`-AuthoringApiBaseUrl` 或 `.env` 设置）；`VITE_NOTIFICATION_INFO_DURATION_MS`（默认 2000）、`VITE_NOTIFICATION_WARNING_DURATION_MS`（10000）、`VITE_NOTIFICATION_ERROR_DURATION_MS`（10000）；`CDPT_GIT_COMMIT`（Vite config 构建期优先的页脚 Build 值）。运行时 Node 代理环境变量：`CDPT_FRONTEND_HOST`（默认 127.0.0.1）、`CDPT_FRONTEND_PORT`（5173）、`CDPT_EXECUTION_API`（默认 `http://127.0.0.1:5215`）、`CDPT_AUTHORING_API`（默认 `http://127.0.0.1:5225`）。
- 文档中的测试/构建数字来自仓库 README 与当前源码清点（本次文档任务未重新运行测试）；以实际 `npm run test:unit`、`npm run test:browser`、`npm run type-check`、`dotnet test` 输出为准。

## 9. 相关文档

| 主题 | 文档 |
|---|---|
| 前端内部架构、状态键、结果 v2/Repeat 实现、构建与环境变量 | [前端架构](architecture_CN.md) |
| 后端架构（容器/组件/ADR/安全/部署） | [后端架构](../backend/architecture_CN.md) |
| 后端操作手册（完整配置、认证、DUT SDK、结果显示配置、日志、排障） | [后端使用手册](../backend/user-manual_CN.md) |

## 10. 前端相关配置选项、回退行为与组合示例

前端的配置分为三层：**构建期 Vite 变量**决定 SPA 模式/API 基址/通知时长；**生产静态代理环境变量**决定 Node 服务监听和上游地址；**浏览器本地偏好**决定主题、语言、日志显示和 Repeat 显示。运行配置只改服务端文件不会改变已打包静态资源里的 `VITE_*` 值，必须重建前端。

### 10.1 构建期变量

| 变量 | 合法值/示例 | 缺省、转换与兼容行为 |
|---|---|---|
| `VITE_APP_MODE` | `multi`、`production`、`development`（去首尾空白、忽略大小写） | 空或任何其他值都按 `multi`，不会禁用全部入口。`production` 仅启用 Execution；`development` 仅启用 Development；`multi` 两者均启用。默认路由：启用 Execution 时为 `/execution`，否则 `/development` |
| `VITE_EXECUTION_API_BASE_URL` | URL 前缀或绝对 http(s) 基址，如 `/execution-api` | 空/只含空白时回退 `/execution-api`；生产 Node 服务按该前缀代理 REST 与 WebSocket。设为其他绝对地址时由对应目标服务提供 API，需支持相应 CORS/TLS/SignalR；不要填带查询的地址 |
| `VITE_AUTHORING_API_BASE_URL` | 同上，如 `/authoring-api` | 空/只含空白时回退 `/authoring-api`；仅对应 Authoring API，Development 不可用时页面会连接失败并显示错误，不会改用 Execution API |
| `VITE_NOTIFICATION_INFO_DURATION_MS` | 正有限毫秒数，如 `2000` | 缺省 2000；空值/0/负数/NaN/Infinity 均回退默认 |
| `VITE_NOTIFICATION_WARNING_DURATION_MS` | 正有限毫秒数，如 `10000` | 缺省 10000；非法值回退默认 |
| `VITE_NOTIFICATION_ERROR_DURATION_MS` | 正有限毫秒数，如 `10000` | 缺省 10000；非法值回退默认。登录/鉴权转换时全局 error 通知会被清理，紧凑登录卡上的提示仍保留 |

`script/build.ps1` 的 `-Mode multi|production|development`、`-ExecutionApiBaseUrl`、`-AuthoringApiBaseUrl` 会转成这些 `VITE_*`；`build-frontend.ps1` 还会按 `-Configuration` 决定构建类型。示例（仓库根目录）：

```powershell
# 生产入口只连接 execution 上游；Authoring 不启用
.\script\build.ps1 -Target frontend -Mode production `
  -ExecutionApiBaseUrl 'https://cdpt.example.com/execution-api' `
  -AuthoringApiBaseUrl 'https://cdpt.example.com/authoring-api'

# 开发入口只启用 Development
.\script\build.ps1 -Target frontend -Mode development

# 同时启用两个入口，使用同源代理默认路径
.\script\build.ps1 -Target frontend -Mode multi
```

### 10.2 生产 Node 服务环境变量

`CDPT.Frontend/server/cdptServer.mjs` 不读取 JSON 配置文件，只读下面四个环境变量；`script/run.ps1` 自动设置前三者的默认/参数值。

| 变量 | 默认 | 合法值/示例 | 缺失或上游异常 |
|---|---|---|---|
| `CDPT_FRONTEND_HOST` | `127.0.0.1` | 本机监听 IP/可解析主机名；对外部署通常由受控反向代理终止 TLS，再监听回环 | 空值回退默认；非法地址 Node 监听启动失败 |
| `CDPT_FRONTEND_PORT` | `5173` | 1–65535 的有效数字端口（与 `run.ps1 -FrontendPort` 配合） | 非数字/被占用/权限不足监听失败；非正数不能作为有效端口 |
| `CDPT_EXECUTION_API` | `http://127.0.0.1:5215` | Execution API 的 http(s) 基址；同源代理 `/execution-api/*` 与 WebSocket 到此上游 | 地址不可达或上游不可用时请求返回 502 `{"error":"CDPT backend is unavailable."}`；不会回退其他端口 |
| `CDPT_AUTHORING_API` | `http://127.0.0.1:5225` | Authoring API 的 http(s) 基址；代理 `/authoring-api/*` 与 WebSocket | 同上；配置错误会在 Development 登录/加载时表现为后端不可用 |

示例（部署脚本中先设值，再启动已打包静态服务器；`<repo>` 指仓库目录，`<...>` 为部署占位符）：

```powershell
$env:CDPT_FRONTEND_HOST = '127.0.0.1'
$env:CDPT_FRONTEND_PORT = '5173'
$env:CDPT_EXECUTION_API = 'https://cdpt.example.com/execution-api'
$env:CDPT_AUTHORING_API = 'https://cdpt.example.com/authoring-api'
node '<repo>\CDPT.Frontend\server\cdptServer.mjs'
```

该服务还提供 `GET/HEAD /health` → `{"status":"ok","service":"cdpt-frontend"}`；非 GET/HEAD 且非代理路径返回 405；未知 WebSocket 升级返回 404；SPA 路由由 index fallback 提供。代理路径与 `VITE_*` 基址必须成对一致：改了代理上游但静态包仍请求旧前缀，浏览器会得到静态页而非 API 数据；改了静态基址却未对应代理/反向代理路由，API 请求会404。生产 HTTPS、证书和 Nginx 转发按部署手册；本页 Node 服务默认只提供 HTTP 回环监听，不内置 TLS 终止。

### 10.3 浏览器本地偏好与运行服务端配置的区别

| 偏好 | 存储范围 | 允许值/回退 | 生效方式 |
|---|---|---|---|
| 语言 | 当前浏览器本地存储 | 界面支持的语言代码；非法/缺失按默认语言 | 只影响当前浏览器，不改服务器 |
| 主题 | 同上 | 预设主题列表；无效值回默认 | 只影响当前浏览器 |
| 显示运行日志、日志级别 | 同上，并随本次 Run 的 `showLogs`/`logLevel` 请求 | 布尔及后端认可的日志级别；未知回退默认 | 立即影响后续/当前可见日志流，不修改 NLog 文件配置 |
| `Show last cycle step result only` | 浏览器本地 | true/false，缺省 false；旧键自动迁移 | 只改变 Execution 的重复 Step 结果展示/滞后事件处理，不影响 Runner 仍执行全部步骤、原始结果落盘、判定或其他标签页 |

偏好不是后端全局配置；不同浏览器标签可能有不同外观/显示设置，不应把浏览器本地 Repeat 开关当作服务器开关。要修改 API 基址/监听端口或后端运行行为，分别使用上述构建期/Node 服务变量及后端手册配置，不能在浏览器偏好中修改。
