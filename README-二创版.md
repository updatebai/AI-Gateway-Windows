# AI Gateway 1.10.0（aigw-desktop 二创版）

基于 `Squemadylan/AI-Gateway`（PC 版，commit `b55d5a0`）的 Kotlin `core` + `server` + C# WebView2 壳源码修改构建的 Windows 桌面版。
产出的 exe 是**一个可直接安装/运行的桌面程序**：`AI Gateway.exe`（WebView2 界面）+ 内嵌 JRE 17 运行时 + 本地网关（`127.0.0.1:8790/v1`）与本地管理 API（`127.0.0.1:8792/ui/*`）。

## 相对原版 PC 源码的改动

| 版本 | 改动 | 位置 |
| --- | --- | --- |
| 1.1.0 | 移除网关入站请求体的 8MB 上限：不再返回 `413 payload_too_large`（「请求体超过网关 8MB 上限」）。`Content-Length` 与 `Transfer-Encoding: chunked` 都完整读入，不再截断丢弃 | `core/src/main/kotlin/dev/aigw/core/gateway/GatewayHttpServer.kt`（chat / images / audio 三个入口与 `readExactly` / `readChunked`） |
| 1.1.0 | 回归测试：9MB 请求体不再被 413，进入路由后返回 503 `no_healthy_account` | `core/src/test/kotlin/dev/aigw/core/gateway/GatewayHttpServerTest.kt` |
| 1.1.0 | 移除在线更新检查与「强制更新」闸门：不再请求原作者更新源，不再读写 `.update-gate.json` / `.update-cache.json`；接口形状不变，`/ui/update/check` 返回 `ok:false` + 已移除说明 | `server/src/main/kotlin/dev/aigw/server/UpdateChecker.kt` |
| 1.1.0 | 管理 API（`/ui/*`）增加 Host / Origin 同源守卫：Host 必须是 `127.0.0.1:<uiPort>` / `localhost:<uiPort>`，带 Origin 的请求必须来自管理台自身源，否则 403 | `server/src/main/kotlin/dev/aigw/server/UiApiServer.kt`（`isSameOriginLocalRequest`） |
| 1.1.0 | 新增免依赖打包链：Gradle → jlink → WebView2 壳（csc）→ 单文件安装器 / 便携包 / SHA256；保留 `runtime/legal` 与第三方声明 | `packaging/build.ps1`、`packaging/Setup.cs`、`packaging/setup.manifest`、`packaging/THIRD_PARTY_NOTICES.txt` |
| 1.2.0 | **下线内置 ChatGPT / Antigravity**：不再登记进 `ProviderRegistry`（界面、模型目录、路由都不再出现）；启动时把旧数据目录里这两家的残留账号从账号池清掉（`RetiredProviders.sweep`） | `core/.../gateway/ProviderBootstrap.kt`、`core/.../gateway/PresetProviders.kt`（`RetiredProviders`）、`server/.../Main.kt` |
| 1.2.0 | **新增 62 家「可反代」API 供应商预设**：从 `dsh-our-free-model` 聚合渠道注册表（MIT）抽取「官方端点 + 你自己的 API Key + OpenAI 兼容」的条目（62 家、436 个模型），首次启动写进「自定义供应商」（`apiKeys` 为空），在界面里填 Key 即用；已有同名自定义供应商不被覆盖，删掉的预设记入 dismissed 不再复活 | `core/.../gateway/PresetProviders.kt`、`core/src/main/resources/dev/aigw/core/gateway/preset-providers.json`、`server/.../Main.kt`、`server/.../UiRoutes.kt`（`deleteCustomConfig`） |
| 1.2.0 | 未填 Key 的预设不占模型目录：`CustomProvider.listModels(null)` 返回空；自定义供应商有账号但都在冷却时仍展示模型；自定义供应商增删改后立即失效模型目录快照（不用等 60 秒） | `core/.../provider/custom/CustomProvider.kt`、`core/.../gateway/GatewayEngine.kt`（`fetchWholeProviderModels`、`reloadCustomProviders`、`invalidateModelsSnapshot`） |
| 1.2.0 | 概览引导文案改为「4 家内置渠道登录，或在「自定义供应商」里给预设反代供应商填 API Key」 | `web/dist/app.js` |
| 1.3.0 | **彻底移除更新检查入口**：概览版本卡只显示「自用版 v1.4.0 · 纯自用构建 · 不检查更新」，不再有「检查更新 / 下载新版」按钮与自动检查；`/ui/update/check` 返回「纯自用构建，已关闭更新检查」 | `web/dist/app.js`、`server/.../UpdateChecker.kt` |
| 1.3.0 | **移植 Android 端隐私脱敏加固**：占位符改为原文哈希派生（防提示注入把脱敏记号套回密钥）；新增 `redactPlainText` 并用于详细日志（请求原文 / 转发内容 / 异常请求体）；新增身份证（含校验位）、银行卡（Luhn）、手机号脱敏规则 | `core/.../security/PrivacyRedactor.kt`、`core/.../gateway/GatewayHttpServer.kt`（`redactForLog`） |
| 1.3.0 | **本机网关防网页白嫖**：带非回环 `Origin` 的浏览器跨站请求不再享受「免 Key」（`Origin: null` 同样按外站处理）；无 Origin 的本机脚本/SDK 与回环源网页不受影响；带正确 Key 的请求照常 | `core/.../gateway/GatewayHttpServer.kt`（`isForeignBrowserOrigin`、`checkAuth`） |
| 1.3.0 | **安装器可诊断、可自救**：访问被拒绝时给出可操作说明（默认目录 / 复制到桌面或 D:\ 根目录 / 管理员运行），非默认目录失败时可一键改用默认目录重试；静默模式错误日志顶部带同样说明 | `packaging/Setup.cs`（`DescribeError`、`LogError`） |
| 1.4.0 | **Material Design 3 主题**：新增 `web/dist/md3-theme.css`（在 `kd-design-system.css` / `app.css` 之后加载）：M3 基线紫色调色板（暗/亮双主题，重映射 `--kd-*` 令牌）、药丸导航项与选中指示器、20px 卡片、28px 对话框、全圆角按钮、M3 Switch、tonal 芯片/标签/Chip、状态层（hover 8% / pressed 14%）、新排版与滚动条；纯 CSS、离线可用 | `web/dist/md3-theme.css`、`web/dist/index.html` |
| 1.4.0 | **安装器默认装到 D 盘应用同名文件夹**：D 盘可用时默认目录 `D:\AI Gateway`（无 D 盘退回 `%LOCALAPPDATA%\Programs\AI Gateway`）；本机已装过（注册表 `InstallLocation` 有效）时默认沿用原目录覆盖升级；覆盖前清理旧版本 `app/web/runtime/shell` 等已知应用文件，数据目录 `%APPDATA%\AIGateway` 不动 | `packaging/Setup.cs`（`DefaultInstallDir`、`RecommendedDir`、`CleanPreviousInstall`） |
| 1.5.0 | **新增内置 Qoder（`qoder`）与 Qoder 中国版（`qodercn`）**：浏览器设备码登录（PKCE S256 + 轮询 `openapi…/api/v1/deviceToken/poll`，token 续期 `deviceToken/refresh`）；对话走**加密端点** `algo/api/v2/service/pro/sse/agent_chat_generation`——请求体加密与 `Bearer COSY.<载荷>.<签名>` 头由客户端内嵌 WASM（`core/src/main/resources/.../qoder-auth-wasm.wasm`，298 KB）通过 **Chicory**（纯 Java WASM 运行时，解释执行）生成；响应信封 SSE 剥成标准 OpenAI SSE；模型用实测快照表（国际版 17 个 / 中国版 14 个目录 key，如 `qfmodel`、`dmodel`、`qmodel_38max`） | `core/.../provider/qoder/{QoderWasm,QoderProduct,QoderProvider,QoderCredential,QoderEnvelope}.kt`、`core/src/main/resources/dev/aigw/core/provider/qoder/qoder-auth-wasm.wasm`、`core/build.gradle.kts`（`com.dylibso.chicory:runtime:1.7.5`）、`core/.../gateway/ProviderBootstrap.kt` |
| 1.5.0 | Qoder 未做（v1）：实时目录 RPC、额度/积分（`/sash/api/v2/me/usage`）、签到、排队（10605）内部等待重试（归类为 `SOFT_RATE` 由网关退避/换号） | — |
| 1.5.1 | **Qoder 额度查询**：实现 `creditInfo`（`GET {openApiBase}/sash/api/v2/me/usage`，只需 `Bearer` + `Cosy-ClientType`），汇总 `userQuota`/`addOnQuota`/`dedicatedResourcePackages` 的 `remaining`，声明 `CREDIT_REFRESH` 能力，账号页/供应商页可刷新额度 | `core/.../provider/qoder/QoderProvider.kt`（`creditInfo`、`parseUsageBalance`） |
| 1.5.1 | **修复「登录后拉取不到模型」**：`adopt()` / `removeAccount()` / `setAccountEnabled()` 后立即失效模型目录快照；`/ui/models`（「拉取模型目录」按钮）先丢快照再同步重拉，不再 60 秒内只回旧快照 | `core/.../gateway/GatewayEngine.kt`、`server/.../UiRoutes.kt` |
| 1.6.0 | **Qoder 每日积分领取（签到）**：`GET {openApiBase}/sash/api/v1/me/campaigns` 列活动，对 `actionType=CLAIM_BENEFIT` 且 `claimStatus=CLAIMABLE` 的活动 `POST …/me/campaigns/{campaignId}/claim`（**空请求体**）；响应 `replayed:true` 视为已领取；请求头带 `Cosy-ClientType: 10` + 设备身份对 `Cosy-MachineToken` / `Cosy-MachineType`（取自本机 Qoder 桌面端 `%APPDATA%\Qoder\umid-cache.json` 或旧版 `SharedClientCache\cache\machine_token.json`，读不到则不带头、保守降级）；活动每日 10:00（UTC+8）刷新，刷新前看到 `CLAIMED` 如实报「尚未刷新」不误报今天已领；未开通每日领取（无 `CLAIM_BENEFIT` 且用量缺 `addOnQuota`）给开通提示。声明 `CHECKIN` 能力 → 自动接入现有「一键签到」与每日 10:00 自动签到任务 | `core/.../provider/qoder/QoderMachine.kt`（新）、`core/.../provider/qoder/QoderProvider.kt`（`performAction`/`claimDailyCheckin`/`claimCampaign`/`parseCampaigns`/`campaignRefreshedToday`、`sashHeaders`） |
| 1.6.0 | **新增内置豆包（`doubao`，www.doubao.com）**：网页 Cookie 粘贴导入（`authKind=NONE` → 「导入凭证」，支持纯 `sessionid` / 整段 Cookie / JSON；随机生成并持久化 `device_id`/`web_id`/`fp`）；对话 `POST /samantha/chat/completion`（`sent_event` 请求体，SSE `event_type` 2001/2003/2005 与 `message.content_type` 2001/2003/10000 正文、2008/10040 思考链 → OpenAI chunk，流式/非流式均支持）；模型 `doubao`（快速）、`doubao-think`（深度思考）、`doubao-expert`（思考+auto_cot）、`doubao-pro`（快速别名）；风控码 710022002/710022004 → `SOFT_RATE`，401/403/非 0 业务码 → `SESSION_DEAD`；**额度刷新**声明 `CREDIT_REFRESH`，实现为 `POST /passport/account/info/v2` 的 Cookie 有效性检查（`known=false`，不编造额度数字） | `core/.../provider/doubao/DoubaoProvider.kt`（新）、`core/.../gateway/ProviderBootstrap.kt` |
| 1.6.0 | 签到/任务系统没有另起一套：Qoder 签到挂在现有 `ProviderCapability.CHECKIN` + `performAction(ACTION_CHECKIN)` 上（`/ui/checkin/all` 与每日 10:00 调度器自动纳入）；豆包没有任务/积分接口，未登记 `TASKS`/`CHECKIN` | `core/.../provider/qoder/QoderProvider.kt`、`core/.../provider/doubao/DoubaoProvider.kt` |
| 1.7.0 | **豆包改为应用内浏览器登录窗口**：`authKind = BROWSER`，供应商页点「登录」后外壳（WebView2）打开豆包官方登录页（`https://www.doubao.com/chat/`，支持**手机号验证码 / 豆包 App 扫码**）；登录后外壳用 `CookieManager.GetCookiesAsync` 读出该站 Cookie（`sessionid` 等）回传页面 → `/ui/account/import` → `DoubaoProvider.importCredentials` 解析建号；不再默认走「导入凭证」 | `shell/LoginWindow.cs`（新）、`shell/ShellWindow.cs`（`openLogin` 消息 / `loginResult` 回传）、`core/.../provider/Provider.kt`（`AuthKind.BROWSER`、`BrowserLoginSupport`）、`core/.../provider/doubao/DoubaoProvider.kt`、`server/.../EngineHost.kt`（`loginUrl`/`cookieUrl`）、`web/dist/app.js`（`doLogin` BROWSER 分支 + 外壳消息监听） |
| 1.7.0 | **新增内置 Kiro（`kiro`，AWS Kiro IDE）**：浏览器 PKCE 授权登录（`https://app.kiro.dev/signin`，回环 `http://localhost:3128/oauth/callback`，GitHub / Google），`POST {authBase}/oauth/token` 换 `{accessToken, refreshToken, profileArn, expiresIn}`，续期 `POST {authBase}/refreshToken`；对话 `POST https://q.us-east-1.amazonaws.com/generateAssistantResponse`（`conversationState` + `profileArn`，头 `x-amzn-kiro-agent-mode: vibe`、`x-amzn-kiro-profile-arn`；响应为 AWS Event Stream 二进制帧 → OpenAI SSE：`assistantResponseEvent` 正文、`reasoningContentEvent` 思维链、`toolUseEvent` 工具调用、`metadataEvent` 结束原因 / 用量、异常帧归类）；模型 `GET https://management.us-east-1.kiro.dev/List-Available-Models`（失败回退实测兜底 5 个模型：deepseek-3.2 / minimax-m2.5 / minimax-m2.1 / glm-5 / qwen3-coder-next）；额度 `GET https://codewhisperer.us-east-1.amazonaws.com/getUsageLimits`（CREDIT 额度含 ACTIVE 试用）；也支持粘贴 `~/.aws/sso/cache/kiro-auth-token.json` 导入 | `core/.../provider/kiro/KiroProvider.kt`（新）、`core/.../provider/kiro/KiroEventStream.kt`（新）、`core/.../gateway/ProviderBootstrap.kt` |
| 1.7.0 | **账号页点昵称展开完整资料**：账号表昵称改为可点击（`.acc-toggle`），展开一行全宽资料卡（昵称、UID、供应商、状态、余额、启用、优先级、说明全文、失败原因全文），展开状态存 `S.expandedAcc`，心跳重渲染不丢；「说明」列不再只能看到被省略号截断的半句 | `web/dist/app.js`（`renderAccounts`、`buildAccountDetailRow`）、`web/dist/app.css`（`.acc-toggle` / `.acc-detail-*`） |
| 1.8.0 | **跟随 Windows 系统代理**：网关未配置显式代理时，`GatewayProxySelector` 回落到 `SystemProxy.detect()`（读 `HKCU\...\Internet Settings` 的 `ProxyEnable`/`ProxyServer`，缓存 30s）；显式代理配置存在时仍按路由白名单走。**解决 Kiro 模型清单只有 5 个的问题**：Kiro 在线目录按出口 IP 过滤——大陆直连只有 deepseek/minimax/glm/qwen 5 个，海外出口返回完整 8 个（`auto`、`claude-sonnet-4.5`、`claude-haiku-4.5` + 5 个开源模型），Claude 也才能调用成功；兜底目录同步补全为 8 个 | `core/.../gateway/ProxySettings.kt`（`SystemProxy`、`GatewayProxySelector` 回落）、`core/.../gateway/GatewayEngine.kt`（`installProxy`）、`core/.../provider/kiro/KiroProvider.kt` |
| 1.8.0 | **供应商页「能力」列不再只是标签**：额度刷新 / 签到 / 任务 / 积分账单 渲染为可点击按钮 → 额度刷新弹窗列该供应商各账号结果；签到调 `/ui/checkin/all {providerId}`；任务走新增 `GET /ui/tasks` + `POST /ui/tasks/run`（各账号成长任务列表 + 一键领取/推进）；积分账单走新增 `GET /ui/points` | `server/.../UiRoutes.kt`、`web/dist/app.js`（`capChip`、`handleCapabilityClick`、`showProviderCredits`、`openProviderTasks`、`openProviderPoints`）、`web/dist/app.css` |
| 1.8.0 | 豆包「额度刷新」为 Cookie 有效性检查：`Cookie 有效` 且 `known=false` 的账号计为「有效」信息态（`/ui/credits/refresh` summary 与前端都不再计失败） | `server/.../UiRoutes.kt`（`refreshCredits`）、`web/dist/app.js`（`isCreditInfoOnly`） |
| 1.9.0 | **模型目录标出各家模型的思考档位**：`/ui/models`（及 `/ui/state?models`）每条模型新增 `contextWindow` 与 `extra`（`reasoning`/`efforts`/`default_effort`/`supports_disable`/`image`/`rate`）；「模型目录」页新增「思考档位」列（如 `档位 xhigh / low / medium（默认 medium；可 none 关闭）`）与上下文窗口。Qoder/Qoder 中国版按官方 `thinking_config.enabled.efforts` 表补齐每个模型的 `efforts`（如 qfmodel=`xhigh,low,medium` 默认 medium、可 none 关闭；qmodel_latest 只有关闭思考；q37fmodel 无档位）；Kiro 解析模型 `additionalModelRequestFieldsSchema` 的 effort 枚举（`reasoning.effort` / `output_config.effort`）；WorkBuddy/Loomy/豆包标「支持思考」 | `core/.../provider/qoder/QoderProduct.kt`、`core/.../provider/qoder/QoderProvider.kt`、`core/.../provider/kiro/KiroProvider.kt`、`server/.../UiRoutes.kt`、`server/.../EngineHost.kt`、`web/dist/app.js`（`renderModels`、`modelThinkHtml`、`fmtCtxWindow`） |
| 1.9.0 | **reasoning_effort 适配**：Qoder 按官方白名单（none/low/medium/high/xhigh/max；别名 disabled/off→none）过滤，表外值忽略不发；Kiro 仅在模型目录 schema 声明了 effort 枚举时把 `reasoning_effort` 映射进 `additionalModelRequestFields.<path>.effort`（实测当前免费目录模型对任何 additionalModelRequestFields 都回 400「not supported for this model」，无 schema 时静默忽略、不发） | `core/.../provider/qoder/QoderProvider.kt`（`buildInferPayload`）、`core/.../provider/kiro/KiroProvider.kt`（`parseEffortSchema`、`buildRuntimeRequest`） |
| 1.10.0 | **清空运行日志**：运行日志页右上角新增「清空日志」按钮（确认后 `POST /ui/logs/clear`，清空内存环形缓冲与落盘的 `logs/requests.json`）；返回清空后的水位 `nextSince`，界面增量游标无缝接续，清空后日志框立即归零 | `core/.../usage/RequestLog.kt`（`watermark()`）、`server/.../UiRoutes.kt`（`clearLogsJson`）、`web/dist/app.js`（`renderLogs`） |
| 1.10.0 | **新增「额度中心」页**（侧栏工作台 → 额度中心）：顶部指标（剩余额度合计 / 今日消耗 / 近 7 天消耗 / 今日余额变动笔数）；「账户余额」卡片逐账号展示余额与额度说明（点击切换）；「额度明细」按选中账号展示**额度包**（每个包 limit/used/remain、分组、过期时间、仅限模型，带进度条）、**上游积分流水**（小浣熊 pointsBills）、**本地消耗记录**（调用记录里上游回报的 pointsConsumed / tokens）与**该账号余额变动**；下方「余额变动」（全部账号）与「积分消耗排行（按模型）」「最近积分消耗」。接口：`GET /ui/quota`（纯本地聚合）、`GET /ui/quota/detail?providerId=&uid=`（按需打上游拉额度包与流水） | `server/.../UiRoutes.kt`（`quotaJson`、`quotaDetailJson`）、`web/dist/app.js`（`renderQuota`、`paintQuotaDetail`、`loadQuota`、`loadQuotaDetail`）、`web/dist/index.html`、`web/dist/app.css` |
| 1.10.0 | **余额变动账本**（回答「额度是怎么没的 / 怎么来的」）：新增持久化 `QuotaChangeLog`（`quota/changes.json`，环形 200 条）；每次额度刷新（手动刷新 / 对话后补刷 / 签到·任务后刷新 / 对话计费回报）对比上一次已知余额，只有旧值已知、新值已知且确实变化才记一条 `before → after`、差值、单位、原因；首次获取余额、余额没动、刷新失败都不记 | `core/.../usage/QuotaChangeLog.kt`（新）、`core/.../gateway/GatewayEngine.kt`（`quotaChangeLog`、`recordQuotaChange`、`quotaChanges`、`refreshCredits(cause=…)`） |
| 1.10.0 | **Qoder / Kiro 额度包明细**：Qoder 从 `qoderUsage` 拆出套餐额度（含 `expiresAt`，9999 年永不过期哨兵记 0）、资源包、专用资源包；Kiro 从 `usageBreakdownList[CREDIT]` 拆出套餐额度（名取 `subscriptionTitle`）与 `freeTrialStatus=ACTIVE` 的免费试用额度（过期试用不列）；两者实现 `creditPacks`，额度中心可看到「用的什么包、每个包还剩多少」 | `core/.../provider/qoder/QoderProvider.kt`（`creditPacks`、`parseUsagePacks`）、`core/.../provider/kiro/KiroProvider.kt`（`creditPacks`、`parseUsagePacks`） |
| 1.10.0 | 测试：`RequestLog` 清空与水位单调、`QuotaChangeLog` 顺序/容量/持久化/清空、余额变动挂钩（已知余额变化才记）、Qoder/Kiro 额度包解析 | `core/src/test/.../usage/RequestLogResizeTest.kt`、`QuotaChangeLogTest.kt`、`gateway/QuotaChangeTrackingTest.kt`、`qoder/QoderProviderTest.kt`、`kiro/KiroProviderTest.kt` |
| — | 版本号 `1.10.0` | `server/src/main/kotlin/dev/aigw/server/EngineHost.kt`（`APP_VERSION`） |

当前内置（账号渠道）8 家：`trae`（Trae）、`loomy`（Loomy）、`codebuddy`（WorkBuddy）、`raccoon`（小浣熊）、`qoder`（Qoder，国际版）、`qodercn`（Qoder 中国版）、`doubao`（豆包，浏览器登录窗口）、`kiro`（Kiro，浏览器授权）。
其余 62 家「可反代」API 供应商以 `custom:<key>` 形式出现在「自定义供应商」：在供应商页编辑该条目、填入 API Key 保存即可（也可在供应商表里点「导入凭证」粘贴裸 Key）。
模型名格式 `custom:<key>/<model>`，例如 `custom:deepseek/deepseek-chat`、`custom:open_router/openrouter/free`。
未改动：自动签到 / `RequestSanitizer` / C# WebView2 壳业务逻辑。

## 构建

```powershell
# 需要：JDK 17+（JAVA_HOME 或 PATH）、.NET Framework 4.x 自带的 csc.exe；不需要 Node / Rust / Inno Setup
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\build.ps1
# 网络不便时可直接指定本地 Gradle：
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\build.ps1 -GradleBin "D:\tools\gradle-8.11.1\bin\gradle.bat"
# 跳过单测（更快）：
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\build.ps1 -SkipTests
```

产物在 `dist\`：

| 文件 | 说明 |
| --- | --- |
| `AI-Gateway-Setup-1.10.0.exe` | 单文件按用户安装器（无需管理员），内嵌压缩负载与 `uninstall.exe` |
| `AI-Gateway-1.10.0-win-x64-portable.zip` | 绿色包：解压后直接运行 `AI Gateway.exe` |
| `SHA256SUMS.txt` | 上述文件 SHA-256 |

脚本注意点：
- 工程路径或 `GRADLE_USER_HOME` 含非 ASCII 字符时，Gradle 测试 worker 会加载不到类：脚本会自动把源码镜像到 `<盘符>:\aigw-build\aigw-desktop` 并把 `GRADLE_USER_HOME` 切到 `<盘符>:\aigw-build\gradle-home` 再构建，最终产物仍写回 `dist\`。
- `AntigravityProviderTest` 的 7 个用例需要环境变量 `AIGW_ANTIGRAVITY_CLIENT_ID` / `_SECRET` 才能跑（上游已把凭据从仓库移除）；脚本用假值注入测试进程（仅用于进程内假上游），不会进入产物。1.2.0 起 Antigravity 已不再登记为内置供应商，测试仅覆盖遗留源码。

## 安装 / 卸载 / 便携

```text
安装：  AI-Gateway-Setup-1.10.0.exe                          （交互，可选目录 / 桌面快捷方式 / 装完运行）
        AI-Gateway-Setup-1.10.0.exe /S /D=D:\Apps\AI Gateway /NORUN   （静默）
卸载：  <安装目录>\uninstall.exe /uninstall [/S]             （或 Windows「已安装的应用」）
便携：  解压 AI-Gateway-1.6.0-win-x64-portable.zip，运行 AI Gateway.exe
```

- 默认安装目录 `D:\AI Gateway`（D 盘可用时；否则 `%LOCALAPPDATA%\Programs\AI Gateway`；按用户安装，不弹 UAC）；已装过则沿用注册表原目录覆盖升级；注册表项 `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\AIGW-Desktop`。
- 用户数据在 `%APPDATA%\AIGateway\data`，安装/卸载都不删除；与旧版（1.0.x / 1.1.x）共用同一数据目录，**旧版进程未退出时新版无法启动**（实例文件锁），先退出旧版托盘程序再启动新版。
- 安装器只结束位于「本次安装目录」下的 `AI Gateway.exe` / `javaw.exe`，卸载也只删除指向本安装目录的快捷方式。
- 静默安装失败时错误写入安装包同目录或 `%TEMP%` 的 `aigw-setup-error.log`。
- **安装包不要放在 IDE / 工作区等受限目录里运行**：这类目录可能限制子进程写入外部路径，表现为「对路径 … 的访问被拒绝」。请把安装包复制到桌面或 `D:\` 根目录再双击；遇到拒绝时安装器也会给出提示并可一键改用默认目录重试。

## 许可证

见 `packaging/THIRD_PARTY_NOTICES.txt`：原仓库无 LICENSE（默认保留所有权利）；`core` 上游为 MIT + 使用声明（禁止商业用途/牟利分发等）；预设供应商清单数据来自 `dsh-our-free-model`（MIT）。随包保留 `runtime/legal`（OpenJDK GPLv2+CE）与第三方组件声明。
