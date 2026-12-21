# AI Gateway Windows 桌面 exe 二创技术分析报告

> **调研基线（均为本地浅克隆快照）**
> - 仓库 1 `Squemadylan/AI-Gateway`：commit `b55d5a0197e5e77e9671c4a2ade757a5d2089a4e`（2026-11-23），391 个文件，GitHub API 许可证字段为 `None`。
> - 仓库 2 `alarmedvine/Android-AI-gateway`：commit `8cd987a0f2d95ad851ceb592c784c7024e8ee969`（2026-12-13），为 `xibai6668/Android-AI-gateway` 的 fork，336 个文件，GitHub 许可证 `Other/NOASSERTION`。
> - 仓库 3 `Ebony-Vinyl/dsh-our-free-model`：commit `fe55f5e1f949a82db5534d7611b39d830d216982`（2026-12-15），超大仓库（`client.js` 单文件约 1 MB，`docs/` 245 个文件，`scripts/` 345 个文件），GitHub 许可证 `Other/NOASSERTION`。
> - 本地路径：`D:\工作\网关\_research\repos\{AI-Gateway, Android-AI-gateway, dsh-our-free-model}`。
> - 本报告结论只基于**源码静态阅读**；**未执行 Gradle 构建、C#/Rust 编译、Inno/Tauri 打包或任何测试**（验证命令与缺口见 §7）。文中行号均对应上述 commit。

---

## 0. 结论摘要

| 维度 | 结论 |
| --- | --- |
| 仓库 1 的真实形态 | **它已经是一个可安装的 Windows exe 产品**，而且有**两套并存的桌面壳**：旧的 Swing 版（`desktop/`，jpackage 打包）与当前的 WebView2 版（C# `shell/` + `server/` 的 `/ui` API + `web/dist` 预构建前端，Inno Setup 安装包）。二创不是“从零写启动器”，而是**选一套壳、砍掉另一套**，在已跑通的骨架上做减法与改造。 |
| 仓库 1 的核心资产 | `core/`（Provider 抽象、网关引擎、HTTP 服务器、路由/故障转移、密钥/配额、加密存储）、`server/`（引擎宿主、`/ui` 管理 API、实例锁、备份、更新检查）。边界清晰：`Provider` 约定“OpenAI 请求进、OpenAI 语义 `ChatCall` 出”，网关不感知供应商差异（`core/src/main/kotlin/dev/aigw/core/provider/Provider.kt:80-86`）。 |
| 仓库 1 与仓库 2 的关系 | 仓库 1 的 `core/` 来自仓库 2 上游：`sync-core.ps1` 直接下载 `xibai6668/Android-AI-gateway` 的归档并替换 `core/src`（`sync-core.ps1:32-60`，`upstream.ref` 当前为 `main`）。仓库 2 的 `core` 更新（多出 `newapi` 签到站点、`PromptRiskRewriter`、`SplitKeyValueStore`、`AccountImportGate` 等），两边有 23 个同名文件存在差异。二创必须**锁死 core 快照**，不能盲从上游滚动。 |
| 仓库 1 的首要合规问题 | **整个仓库没有任何 LICENSE 文件**（根目录仅 README、构建脚本与源码目录）。无许可证默认保留所有权利，未经作者授权不得复制、修改、分发。而其 `core/` 又继承仓库 2 的“MIT + 使用声明（禁止商业用途/牟利分发）”。**直接商用的前提是取得两方授权，或改为净室重写**（详见 §6）。 |
| 仓库 1 必须剔除的高风险设计 | ① 非官方方式复用第三方登录态与私有协议的内置 Provider；② `RequestSanitizer` 的零宽字符“反审核”system 提示（`core/src/main/kotlin/dev/aigw/core/security/`）；③ 自动签到/积分任务；④ 构建脚本主动删除 JDK 与第三方许可证（`build-installer.ps1`）；⑤ 写死的更新源与强制更新闸门（`UpdateChecker.kt`）；⑥ **本地管理 API `/ui/*` 无任何会话或 Origin 校验**（`UiApiServer.kt` 只绑 `127.0.0.1`，`UiRoutes.kt` 仅检查 POST）；⑦ 默认 `allowNoKey=true` 且 CORS 白名单为空时回 `*`（`GatewaySettings.kt:11-50`、`GatewayHttpServer.kt:108-143,2019-2022`），本机浏览器里的任意网页都可能借用本机额度。 |
| 推荐技术栈 | **方案 A′（推荐）**：保留并裁剪 **Kotlin 17 `core` + `server`**（授权到位前提下），桌面壳改用 **Tauri 2（Rust）** 或作为最小改动保留 **C# WinForms + WebView2**，管理台重建为 **React 19 + Vite + TypeScript 源码工程**，运行期用 `jlink` 裁剪 JRE 随包分发。若团队没有 Rust 能力，选 C# 壳即可，后端与前端方案不变。三方案对比见 §4.3。 |
| MVP 边界 | **只做“自带 API Key 的 OpenAI 兼容供应商”**（`custom:*` + 可选官方兼容端点）：聊天补全（流式/非流式）、模型列表、多 Key 账号池与轮换、显式/自动路由与故障转移、客户端密钥（配额+模型白名单）、调用/请求日志、加密配置、WebView2 管理台、托盘/开机自启/单实例、安装版 + 绿色版。**不做**非官方 OAuth/短信/WebView 登录 Provider、签到、反审核改写、强制更新。 |
| 开发节奏 | 7 个阶段、约 **30–49 人日**（按 1 名全栈资深工程师估算，假设见 §5）：P0 授权与基线 → P1 核心裁剪与安全加固 → P2 管理台重建 → P3 桌面壳 → P4 打包与更新 → P5 加固与发布 → P6 可选增强。 |

---

## 1. 源码调研：三个仓库的结构与关键文件

### 1.1 仓库 1：`Squemadylan/AI-Gateway`（二创基础）

#### 1.1.1 项目定位与对外能力

`README.md:1-58` 对产品的描述是：在本地启动一个兼容 OpenAI 协议的网关 `http://127.0.0.1:8790/v1`，外部工具（Claude Code、Cline、自研脚本）使用标准 Base URL + API Key 接入；网关负责把请求路由到不同上游 Provider，并附带 Web 管理台、调用日志、客户端密钥、加密存储等能力。README 中的关键事实：

- 默认接入地址 `http://127.0.0.1:8790/v1`（`README.md:4,41`）。
- 数据默认在 `%APPDATA%\AIGateway\data`，单进程 + 托盘，无云端依赖（`README.md:28`）。
- 发布包约 51 MB，自带精简 JRE，需要 WebView2 Runtime（`README.md:46`）。
- 数据流示意：外部工具 → `AI Gateway (127.0.0.1:8790)`，旁路管理台 `:8792`（`README.md:52-54`）。
- 仓库 `core/src/test` 下有 **110 个测试源码文件**（`find core/src/test -name '*.kt'` 计数），`server/src/test` 1 个；README 声称“916 个核心测试”——**测试用例数与文件数不是一回事，本轮未运行测试，不作为已验证事实**。
- README 称 Web UI 有 13 页，但 `web/dist/index.html` 的侧栏导航只列出 12 个 `data-page`（overview、logs、providers、accounts、models、smartRoute、groups、gateway、keys、calls、strategy、backup）；可能另有动态页（如媒体/更新），**未逐页核对**。

#### 1.1.2 目录结构与模块职责

| 路径 | 语言/形态 | 作用与关键文件 |
| --- | --- | --- |
| `core/` | Kotlin/JVM 17 库 | 全部网关核心逻辑：Provider 抽象与内置实现、账号池、路由、故障转移、HTTP 服务、客户端密钥、调用日志、加密/存储接口、安全改写。108 个生产 `.kt` 文件。依赖极简：Gson 2.11.0 + NanoHTTPD 2.3.1，注释说明只使用 Android 也可用的 API（`core/build.gradle.kts:18-24`）。 |
| `server/` | Kotlin/JVM 应用 | WebView2 版的后端宿主：`Main.kt`、`EngineHost.kt`、`UiApiServer.kt`、`UiRoutes.kt`、`InstanceScope.kt`、`UpdateChecker.kt`、`BackupManager.kt`/`BackupCodec.kt`。依赖 `:core` + `:desktop` + Gson + NanoHTTPD（`server/build.gradle.kts:19-39`），主类 `dev.aigw.server.MainKt`，复用 `:desktop` 的加密存储与 `AutoRouteManager` 以保持数据格式兼容。 |
| `desktop/` | Kotlin/JVM Swing 应用 | 旧版桌面壳 + 桌面平台适配层：`Main.kt`（2765 行，Swing 页面 + `installTray`）、`Startup.kt`（HKCU Run 开机自启）、`AutoRouteManager.kt`、`SelfCheck.kt`、`EncryptedKeyValueStore.kt`、`SettingsPanel.kt`、`KTheme.kt`。主类 `dev.aigw.desktop.MainKt`（`desktop/build.gradle.kts:17-28`）。它被 `:server` 反向依赖，**不能直接删除整个模块**，需先把 `EncryptedKeyValueStore`/`AutoRouteManager` 迁到 `:server` 或新的 `platform-windows` 模块。 |
| `cli/` | Kotlin/JVM | 命令行 `aigw`，主类 `dev.aigw.cli.MainKt`；`serve.bat` 调用 `cli\build\install\aigw\bin\aigw.bat serve --port 8790 --data .data`（`serve.bat`）。 |
| `shell/` | C# WinForms（.NET Framework 4.8，`csc.exe` 直编） | 当前 WebView2 桌面壳：`Program.cs`、`ShellArgs.cs`、`ServerLauncher.cs`、`ShellWindow.cs`、`TitleBar.cs`、`WindowNative.cs`、`app.manifest`、`lib/Microsoft.Web.WebView2.*.dll`、`app.ico`。`shell/build-shell.bat` 用 `csc.exe /target:winexe` 编译并输出 `out\release\AiGatewayWeb.exe`。 |
| `web/dist/` | 预构建静态资源 | `index.html`（111 行）、`app.js`（5476 行）、`app.css`（995 行）、`kd-design-system.css`。**仓库内没有前端源码工程**（无 `package.json`/构建配置），`web/dist` 是唯一前端资产，修改 UI 只能直接改混淆前的单文件 `app.js` 或重建工程。 |
| `design/` | 设计稿与探针脚本 | KDesign 预览 HTML、截图、Python 测量脚本、`make_ui.js` 等，不是运行时代码。 |
| `tools/`、`gradle/` | 构建辅助 | Gradle wrapper（8.11.1，腾讯镜像，`gradle/wrapper/gradle-wrapper.properties`）等。 |
| 根构建/打包脚本 | PowerShell/Batch | `build-release.bat`、`build-web.ps1`、`build-web.bat`、`build-installer.ps1`、`sync-core.bat/.ps1`、`shell/setup-aigw.iss`、`run-desktop.bat`、`serve.bat`、`trae-login.bat`、`workbuddy-login.bat`。 |

`settings.gradle.kts:16-22`：根项目 `aigw-windows`，包含 `:core`、`:cli`、`:desktop`、`:server`；仓库配置为腾讯镜像 + Maven Central。`build.gradle.kts` 声明 Kotlin JVM 插件 2.1.0（apply false），Gradle 8.11.1，`gradle.properties` 设 `-Xmx2048m` 和 UTF-8。

#### 1.1.3 运行与构建入口（四条链路，两条是历史/并行产物）

| 入口 | 做什么 | 产物/输出 | 依据 |
| --- | --- | --- | --- |
| `run-desktop.bat` / `gradlew :desktop:run` | 启动旧 Swing 桌面 UI | 开发态窗口 | `run-desktop.bat`、`desktop/build.gradle.kts` |
| `serve.bat` | 启动 CLI 的 `serve` 子命令 | 无 UI 网关，端口 8790，数据 `.data` | `serve.bat`、`cli/build.gradle.kts` |
| `build-release.bat` | `:desktop:installDist` → `jlink` 裁剪 JRE → `jpackage --type app-image` 生成 `build\release\dist\AI Gateway\`，可选 MSI（WiX 3.14）与 EXE（Inno Setup） | Swing 版 app-image + 便携 zip（脚本内 `VER=0.7.0`） | `build-release.bat` |
| `build-web.ps1`（`build-web.bat`） | `:server:installDist` 拷贝 jars 到 `build\release-web\app`（`server.jar` 改名 `aigw-server.jar`）；复制 `web/dist` → `web`；调用 `shell/build-shell.bat release`；复制 WebView2 DLL；从 `build\release\dist\AI Gateway\runtime` 复制已裁剪 JRE；`AiGatewayWeb.exe` 改名 `AI Gateway.exe` | `build\release-web\`：`AI Gateway.exe`、WebView2 DLL、`runtime\`、`app\`、`web\` | `build-web.ps1` 文件头注释与步骤 [1/6]–[6/6]；注意它**依赖 `build-release.bat` 先生成 runtime** |
| `build-installer.ps1` | 渲染 `shell/setup-aigw.iss` 占位符并调用 Inno Setup 6 `ISCC.exe` | `build\installer\AI-Gateway-Setup-1.0.2.exe`（脚本内 `$VER='1.0.2'`） | `build-installer.ps1` |

补充事实：
- 当前对外发布形态是 **WebView2 版**（`build-web.ps1` + `build-installer.ps1`），Swing 版保留为可运行的历史实现，两者共用 `:core`。
- `shell/setup-aigw.iss`：`AppId={{8E4C1A72-9F3B-4D6A-B0E7-2C9A5D1F6B83}`，`AppName=AI Gateway`，`DefaultDirName={autopf}\AI Gateway`，`PrivilegesRequired=admin`、`ArchitecturesAllowed=x64compatible`、`DisableDirPage=no`、`UsePreviousAppDir=yes`。**不写 `LicenseFile`**（文件头注释：用户要求安装包不带授权文件），语言用项目内 `iss-lang/ChineseSimplified.isl`；桌面快捷方式用 `CreateOleObject('WScript.Shell')` 按 `IsAdminInstallMode()` 决定 `{commondesktop}` 或 `{userdesktop}`（`shell/setup-aigw.iss:59-114`）。
- `build-installer.ps1` 明确**删除** `README.txt`、`licenses` 目录、`runtime\legal`、`runtime\conf\security\policy\README.txt`（去除 JDK GPL/第三方声明）——这是必须纠正的合规缺陷，不是可照搬的做法。
- `shell/build-shell.bat` 仅依赖 .NET Framework 4.8 自带的 `csc.exe`，引 `System.Windows.Forms.dll`、`System.Drawing.dll`、`System.Net.Http.dll` 与 `shell/lib` 下预编译的 WebView2 托管/原生 DLL。构建门槛低，但工具链陈旧、无 NuGet 还原、无单元测试工程。

#### 1.1.4 与 Android 上游的同步机制

- `sync-core.ps1:32-60`：`$url = "https://github.com/xibai6668/Android-AI-gateway/archive/$refPath.zip"`，解压后校验 `core/src`，把当前 `core` 复制到 `core-backup-<时间戳>`，删除旧 `core/src` 并复制上游 `core/src` 与 `build.gradle.kts`，最后把 `$Ref` 写回 `upstream.ref`。
- `upstream.ref` 当前内容是 `main`。这意味着仓库 1 的 `core` 始终可能被上游推送改变，**二创必须把某个已验证的 core 提交固化为自己的 fork，移除或禁用这种全量覆盖式同步**。

---

### 1.2 仓库 2：`alarmedvine/Android-AI-gateway`（Android 端参考）

#### 1.2.1 项目结构与模块

`settings.gradle.kts` 包含 `:core`、`:cli`、`:app`（若存在 `:crashlab` 目录则一并包含）。README 与 `ARCHITECTURE.md` 说明三块职责：

| 模块 | 说明 | 关键点 |
| --- | --- | --- |
| `:core` | 纯 JVM 库，与仓库 1 的 `core` 同源且更新 | Kotlin JVM 17，Gson 2.15.0，NanoHTTPD 2.3.1，启用 detekt 2.x（`fail on Error`，`core/build.gradle.kts`）。Provider 目录 `trae/ codebuddy/ antigravity/ chatgpt/ loomy/ raccoon/ custom/ newapi/`。 |
| `:cli` | 命令行 `aigw` | 账号/服务命令行（细节未全读）。 |
| `:app` | Android 应用（Jetpack Compose） | `applicationId dev.aigw.app`，minSdk 26，targetSdk 36，`versionName 2.38.9` / `versionCode 239`；**只保留 release 构建类型，debug 被禁用**；R8 minify+shrink；签名从根 `keystore.properties` 读取（CI 注入），依赖里 `androidx.security:security-crypto:1.1.0`（EncryptedSharedPreferences）、Compose BOM 2026.09.00、Custom Tabs、miuix-ui、haze、reorderable 等（`app/build.gradle.kts`）。 |
| `.github/workflows/` | 发布流水线 | `android-release.yml` 在 `ubuntu-latest` 上还原 Base64 keystore、生成 `keystore.properties`、先跑 `gradle :core:test`，读 `versionName` 后打包并用 `softprops/action-gh-release@v2` 发布；另有 `build-release.yml`、`sync-release.yml`。 |

#### 1.2.2 Android 应用层关键文件

| 文件 | 职责与可读要点 |
| --- | --- |
| `app/src/main/kotlin/dev/aigw/app/AiGatewayApp.kt:24-127` | `Application` 入口：最先安装 `CrashReporter`；构造进程内唯一 `GatewayEngine`（`preloadCallLogs=false`、`spillDir=cacheDir/call-fulltext`、`storageDirs` 纳入更新 APK 与崩溃日志目录）；注册签到站点 `registerCheckinSites`；建两个通知渠道 `aigw` 和静音无震的 `aigw_live`（Android 16 Live Updates）；`openStore()` 组装 `EncryptedKeyValueStore(主)` + `EncryptedKeyValueStore(LOG_FILE_NAME)` → `SplitKeyValueStore(LOG_STORE_PREFIXES → logs, fallback=main)` → `migrateLegacy()` → `BatchedKeyValueStore`。`Context.gatewayEngine` 取不到即抛错（早失败）。 |
| `app/.../data/EncryptedKeyValueStore.kt` | 基于 `androidx.security.crypto.EncryptedSharedPreferences`（AES256_SIV 键名 / AES256_GCM 值），写用 `commit()` 保证换 token 后立即回读；**只有白名单异常（AEADBadTag、InvalidKey、KeyPermanentlyInvalidated、BadPadding、InvalidProtocolBuffer 等）才清空重建**，其余异常保留数据并抛错，避免误清空全部凭证。 |
| `app/.../service/GatewayService.kt`（426 行） | 前台服务：`onStartCommand` 先 `startForeground`（防 5 秒超时强杀），`engine.start()` 幂等，写 `KeepAlivePrefs.wantRunning`，取 WakeLock/WifiLock，启动 `LiveStatusNotifier` 与 watchdog，返回 `START_STICKY`；watchdog 用真实 socket 探针（`EngineWatchdog`）而非只看 `isRunning()`，按 Doze 跳变判断避免误重启，多次失败后停服。`onTaskRemoved` 调度 2 秒自愈。 |
| `app/.../data/KeepAlive.kt` | 保活状态与偏好：`KeepAliveStatus(notificationsGranted, batteryUnrestricted, backgroundRestricted, dataSaverRestricted, overlayGranted)`；`KeepAlivePrefs` 用 KeyValueStore 存 `keepalive/overlay`、`keepalive/live_notification`（默认开）、`keepalive/start_on_boot`（默认关）、`keepalive/want_running`（“希望运行”意图，与“此刻是否在跑”分离）。 |
| `app/.../ui/AppViewModel.kt`（2220 行） | 单一状态容器 `AppUiState`（`ui/AppViewModel.kt:284-388`，约 60 个字段：运行状态、端口、地址、账号、模型、用量、日志、设置、代理、安全、外观、更新、密钥、路由组、中间件等）；`refresh()`（546-624 行）在 `Dispatchers.IO` 上构造 `Snapshot` 后整体写入 `StateFlow`；另有轻量 `refreshRecords()` 供记录页 5 秒轮询；`accountSignature` 在仅额度变化时避免重拉模型目录。 |
| `app/.../ui/MainActivity.kt`（683 行） | Compose 单 Activity；底栏四个 Tab：`Home`、`Providers`（`ProviderListScreen`）、`Logs`、`Me`，子页面包括 `ApiSettingsScreen` 等（`MainActivity.kt:131,142,666-680`）。 |
| `app/.../ui/ApiSettingsScreen.kt:32-210` | 网关接入设置界面：本机/局域网地址一键复制、端口输入（数字≤5 位）、`exposeLan` 开关并提示“局域网请求仍要求带 Key”、`apiKey`、`allowNoKey`、`corsAllowedOrigins` 说明（留空=任意来源，填写后按名单放行）、默认供应商 ChoiceChip、`onlyUsableModels`、刷新窗口（上限 `MAX_REFRESH_SKEW_SECONDS`）、最大换号次数（1~10），保存时做范围校验（如 `GatewaySettings.clampRefreshSkew`）。 |
| `app/.../ui/providers/ProviderUi.kt` | `ProviderUiActions`（约 30 个回调：网页/设备/短信登录、读写 provider option、导入凭证、刷新额度、签到动作、账号优先级/启停/删除、设备指纹、额度包、任务、积分流水、自定义供应商拉模型等）与 `ProviderUi` 接口（`id`、`managesOwnAccounts`、`description()`、`Icon`、`LoginEntry`、`AccountExtra`、`SettingsSection`）。组件不直接依赖 ViewModel。 |
| `app/.../ui/providers/ProviderUiRegistry.kt` | `object ProviderUiRegistry`：内置 6 个 ProviderUi 实例的 Map；`custom:` 前缀和 `checkin:` 前缀按实例缓存（`ConcurrentHashMap.computeIfAbsent`）；`of(providerId)` / `require(providerId)`。注释点明扩展规则：“新增一个供应商 = 新增一个 `ProviderUi` 实现 + 这里加一行；页面只按 providerId 取组件，不认识具体供应商”。 |
| `app/.../data/CrashReporter.kt`、`LanAddresses.kt` | 崩溃现场落盘（最多 10 份，目录纳入存储审计）；本机局域网地址枚举。 |
| `app/.../ui/*` 其余页面 | 30+ 个 Compose 页面文件，如 `HomeScreen.kt`(766)、`ModelsScreen.kt`、`LogsScreen.kt`、`ResilienceScreen.kt`（并发/退避/熔断参数）、`ClientKeysScreen.kt`、`RoutingGroupsScreen.kt`、`RequestRewriteScreen.kt`、`SecurityProtectionScreen.kt`、`ProxyScreen.kt`、`CustomProviderScreen.kt`、`TaskCenterScreen.kt`、`CreditCenterScreen.kt`、`AccountTransferScreen.kt`、`KeepAliveScreen.kt` 等（未逐行通读）。 |
| `ARCHITECTURE.md` | 43 KB 架构文档。125–195 行：app 壳文件职责、模型目录**流式加载**设计（`GatewayEngine.modelsStreaming(forceRefresh, onChunk)` 按供应商逐块回调 `ProviderModelsChunk`，UI 合并进 `AppUiState`，带 `modelsLoading`/`modelLoadStates`）、存储键布局；200–330 行：各 Provider 协议陷阱与 Antigravity 凭证刷新“铁律”（刷新唯一入口、临期 5 分钟才刷、成功必须回写旋转后的 refresh_token、UID 稳定、401/403 归 `SESSION_DEAD` 不降级重试、并发去重、失败冷却 60 秒）。 |

#### 1.2.3 `core/` 相对仓库 1 的差异（`diff -qr` 结果）

- **仓库 2 独有的 core 文件**：`gateway/AccountImportGate.kt`、`gateway/CheckinSiteBootstrap.kt`、`provider/loomy/LoomyIdentity.kt`、`provider/newapi/*`（9 个文件：签到 Cookie/日志/登录策略/OAuth Client/Policy/Runner/额度差/Provider/站点 Profile）、`security/PromptRiskRewriter.kt`、`store/SplitKeyValueStore.kt`。
- **同名但内容不同的 23 个文件**：`GatewayEngine.kt`、`GatewayHttpServer.kt`、`GatewaySettings.kt`、`ProviderBootstrap.kt`、`RoutingGroups.kt`、`AccountPool.kt`、`AccountTransfer.kt`、`ProviderModels.kt`、`AntigravityProvider.kt`、`CodeBuddyProvider.kt`、`CustomProvider.kt`、`LoomyChatClient.kt`、`LoomyConstants.kt`、`LoomyErrors.kt`、`LoomyJson.kt`、`LoomyModelCatalog.kt`、`LoomyPointsClient.kt`、`LoomyTaskClient.kt`、`PrivacyRedactor.kt`、`SecuritySettings.kt`、`UpdateSource.kt`、`CallLogStore.kt`、`StorageAudit.kt`。
- **判断**：仓库 2 是仓库 1 的上游试验场/更新源。二创若想获得 `SplitKeyValueStore`、签到站点、流式模型目录等更新，需要**人工挑选移植**，不能整包 `sync-core`。

---

### 1.3 仓库 3：`Ebony-Vinyl/dsh-our-free-model`（插件/模型接入参考）

#### 1.3.1 三层形态

仓库 3 是 DeepSeek Harness（dsh）的一个“双半身”插件，同时附带独立本地服务与 Windows 桌面壳（`PACKAGING.md`）：

| 形态 | 入口 | 说明 |
| --- | --- | --- |
| dsh 插件 | `index.js`（Host 半身，约 170 KB）+ `client.js`（浏览器半身，约 1 MB，预构建 ModuleLoader bundle） | `package.json`：`"main": "./index.js"`，`exports` 暴露 `.`、`./client`、`./package.json`、`./locale/*.json`；`"dsh": { "bundle": { "patch": "./cordis.patch.yml" }, "client": { "platform": "web", "immediately": true, "inject": [] } }`；`engines.node "^22.19.0 || >=24.0.0"`。 |
| 独立本地服务（standalone） | `packages/standalone/cli.mjs` → `service.mjs` | 不依赖 dsh 的 Node 服务：Node 22.19+/24+，默认端口 18900（冲突自动选端口），默认数据目录 `~/.our-free-model`（`OFM_HOME` 可覆盖），管理页与推理 API 同端口，前端源码在 `packages/standalone/frontend`（React 19 + Vite 7 + Tailwind 4 + Radix），构建产物在 `web/`。 |
| Windows 桌面壳（Tauri 2） | `packages/desktop/` | `src-tauri`（Rust，`tauri = "2"`，features `tray-icon`、`image-png`；`tauri-plugin-single-instance`；`sha2`；`semver`；`dirs`）；`tauri.conf.json` 打包目标 `nsis`/`dmg`，Windows NSIS `installMode: "currentUser"`、简体中文、资源映射 `resources/service/` 与 `resources/runtime/`；`scripts/prepare-desktop.mjs` 把当前 `node.exe`、Node 完整 LICENSE、独立服务、前端、渠道模块、WASM 复制进 `resources/`（`prepare-desktop.mjs:58-91`）。 |

#### 1.3.2 插件机制（Host 半身）

- **Cordis 挂载模型**：`cordis.patch.yml` 只有一行 `insert`，挂载 `id: our-free-model`、`name: 'dsh-our-free-model'`、`config.nativeCandidate: 'auto'`。`index.js:152` 导出 `inject = ['llm']`——**只硬依赖 `llm`**；`webServer`、`connection`、`credentials`、`commands` 等通过嵌套 `ctx.inject([...], scoped => ...)` 延迟挂载，缺了只降级对应功能，不阻塞模型通道（`index.js:135-151` 注释）。
- **入口**：`index.js:87` `export const name = 'our-free-model'`；`:105` `export const version`（读 `package.json`）；`:180` `export async function apply(ctx, config)`；`:107` `loadChannelPack()` 三次重试动态导入 `vendor/channel-pack/pack.js`；`:2086` `export function createApiRoutes(deps)`；`:3208` `export function createPushHub(...)`；`client` 半身由 `package.json.dsh.client` 声明并与包名绑定。
- **一个适配器、两条 Provider 路由**：`ctx.llm.registerAdapter([ROUTE_MAIN, ROUTE_REGION], adapter)`（`index.js:645`）；`src/adapter.js:1-25` 明确该适配器是**结构化（鸭子类型）实现**，不继承/不 import 版本绑定的内核基类，因此可跨多个 dsh 内核版本；唯一 import `@deepseek-ai/*` 的地方是 `adapter/kernel.js`（只用于可降级的 attribution User-Agent），由 `scripts/catalog-test.mjs` 强制门禁（`catalog/dsh-plugin.json` 的 `x-ecosystem-packaging.adapterIsolation`、`catalog/provenance.json`）。
- **模型发现**：`ctx.llm.registerConfigurableProviders?.([...])`（`index.js:646-648`）与 `ctx.llm.registerModelDiscovery?.(..., async () => { await refreshCatalog({ probe:false, force:true }); ... })`（`index.js:655-666`），返回 `{id,name,contextWindow,maxTokens,inputModalities}`；自动可用性探测按作者策略关闭，只有手动“探测”会发请求。
- **设置/管理 API 与推送**：`ctx.inject(['webServer'], scoped => { server.register({kind:'prefix', path:'/api/our-free-model', auth:'required', handler: api}); server.register({kind:'exact', path:'/api/our-free-model/events', auth:'required', handler: eventsRoute}) })`（`index.js:1679-1686`）。API 动作包括 `/providers`、`/providers/remove|test|discover`、`/combos`、`/token-saver`、`/settings`、`/refresh|reprobe`、`/forward/rotate`、`/forward/lan/rotate`、`/chan-gateway/apply|rotate`、`/update/check|apply`、`/reload`、扩展中心 `/extensions/*`、`/engine/*` 等（`index.js:2086-2760`）。浏览器侧用单一 SSE 路由接收公告、更新可用、升级完成等事件（`createPushHub`，`index.js:3208`）。
- **分发与自更新**：`distribution` 模式 `self`（默认，自更新/公告/热重载）或 `managed`（由分发包装管字节，自更新与热重载停用；`index.js:155-178`）。`catalog/dsh-plugin.json` 是 dsh 标准清单（`manifestVersion 0.15`，`facets.host.entry: index.js`，`apiVersion: v1alpha1`）；`catalog/integrity.json` 记录每个发布文件的 size + sha256；`catalog/provenance.json` 记录上游来源与许可；`feed/manifest.json` 是发布清单。
- **热重载与自更新器**：`src/updater.js`（`PluginUpdater`：清单校验、SHA-256 分级校验、备份、原子替换、回滚）、`src/reload.js`（清缓存重导入并重注册、失败回滚）。

#### 1.3.3 模型接入与本地转发

- **本地 OpenAI 兼容监听器** `src/forward.js`：
  - `startForwardServer(...)`（`:440`）创建 `http.createServer`，支持路径（无 `/v1` 前缀亦可）：`/v1/models`、`/v1/embeddings`、`/v1/chat/completions`、`/v1/responses`、`/v1/messages`、`/v1/messages/count_tokens`、`/v1/audio/speech|transcriptions`（`:474-475, 518-574`）。
  - 默认配置 `forward: { enabled:false, host:'127.0.0.1', port:18899, lan:{enabled:false, port:0} }`（`src/store.js:185+` `SETTINGS_INITIAL`）。
  - **LAN 中继** `startLanRelay`（`:704`）：单独监听 `0.0.0.0`（可配端口），用独立 LAN Key 校验；只把白名单路径重放到 `127.0.0.1:<forward port>`（`:761-764`），管理页不暴露；`rankLanAddresses` 排序网卡地址（`:643`）。
  - 监听端口解析：`resolveLoopbackBind`、`bindForwardPort`、`classifyBindError`（`:294-440`）处理 Windows 上 `0.0.0.0` 占用导致 loopback 绑定报 `EACCES` 而非 `EADDRINUSE` 的坑。
  - 鉴权：`generateKey()`、`keyMatches()`（常量时间比较）、`bearerOf(req)`、`lanKeyAccepted()`（`:103-136`）。
  - 流式：SSE 心跳 `SSE_HEARTBEAT_MS = 15000`、`openStreamHeaders`、工具调用参数中断修复 `argumentsCutMidway` 等（`:911-1100+`）。
- **聚合模型层**：`src/providers/registry.json`（77 家提供商的分类、认证、线协议、端点，`docs/architecture.md:5-52`）、`src/aggregate.js`（Key 解析/脱敏、列表探测、按线协议发送）、`src/combos.js`（虚拟 combo 行 + 降级链，链推进在适配器 `runStream()` 内完成）、`src/route/classify.js`（统一失败词汇与冷却策略）、`src/effort.js`（思考档位映射为真实输出预算而非提示词）、`src/token-saver/`（提示词注入 + 工具输出压缩的 token 节省管线，失败开放）。
- **配置与存储**：`src/store.js` 自实现 `JsonStore`（文件级持久化、损坏备份 `.corrupt-<ts>-<pid>`、`restrictPermissions`），不使用 dsh 的 settings seam（因两版内核 settings API 不一致）。`SETTINGS_INITIAL` 字段包括 `enabled`、`developerPlugins`、`autoUpdateExtensions`、`exposeRegionModels`、`hiddenModelIds`、`hideFreeModels`、`hideEacModels`、`visibilityPolicy`、`probeIntervalMinutes`、`freeLane{proxies,proxyUrl,maxTries}`、`forward{...}`、`egress{...}`、`chanGateway{...}`、`defaultMaxTokens`、`streamRecovery` 等（`src/store.js:185-260`）。数据目录：插件为 `DSH_HOME/our-free-model`（默认 `~/.dsh/our-free-model`，`resolveDshHome`，`src/store.js:25-31`）；独立服务为 `~/.our-free-model`（`packages/standalone/service.mjs:42`）。转发 Key 存于 `settings.json` 的 `forwardKey`，文件权限 0600（设计意图；Windows 上无 POSIX 0600 语义，属平台差异）。

#### 1.3.4 独立服务与桌面壳（最值得借鉴的“外壳工程”）

- **CLI** `packages/standalone/cli.mjs`：参数 `--port`（默认 18900，0 表示系统分配）、`--data-dir`、`--no-refresh`、`--lan/--no-lan`、`--lan-port`、`--help`；启动后打印产品版本、**一次性管理链接（10 分钟内有效、只能兑换一次）**、API 地址 `service.url/v1`、API Key 文件位置，不打印 Key。
- **服务** `packages/standalone/service.mjs`：`startStandalone({ dataDir, host='127.0.0.1', port, ... })` 强制只绑回环（`:146`）；`acquireServiceLock` 用 `service.lock`（含 pid/product/token），退出时只在 token 与 pid 仍属于自己时删除（`:71-123`）；返回对象含 `url`、`managementUrl`（带 `#login=<bootstrap>` 片段）、`createManagementBootstrap()`、`port`、`keyFile`（`settings.json`）、`lan` 状态、`close()`（`:606-625`）。
- **管理面鉴权** `packages/standalone/management.mjs`：启动时 `bootstrap = { token: randomBytes(32).base64url, until: now + BOOTSTRAP_MS }`（`:255`）；`POST .../session` 校验一次性 bootstrap 或本机 Key，成功后用掉 bootstrap（单次有效）并种 `HttpOnly; SameSite=Strict` 的会话 Cookie，会话有条目上限（64）和滑动续期（`:255-324, 548-590`）；页面插件静态资产用每次启动随机 token 的 URL 作为能力（`:502-537`）。
- **Tauri 壳的进程监督**（`packages/desktop/src-tauri/src/`）：
  - `service.rs:21-37`：`ready_address` 只接受**来自自己子进程 stdout 管道**的握手 `{protocol:"ofm-desktop-ready/v1", pid, port, managementUrl}`，并校验 pid 等于子进程；另有 `ofm-desktop-bootstrap/v1` 请求/响应，把新的管理登录能力绑定到 requestId 与原始端口，重放或超时响应被忽略（测试 `:270-375`）。
  - `service.rs:83-123`：用随包的 `resources/runtime/node.exe` 启动独立服务，`stdin/stdout` 管道，stderr 单独消费，支持有界 kill/wait。
  - `lib.rs:68,102,164,222,276-335`：`start_service`/`stop_service`、`show_main`、`refresh_management_login`、`TrayIconBuilder` 托盘（左键切换显示）、`tauri_plugin_single_instance`（再次启动唤起已有窗口）、`on_window_event` 拦截 `CloseRequested` 实现关闭到托盘；窗口权限只授予本次服务地址与主窗口。
  - `update.rs:25-221`：更新前校验 `schema_version`、版本必须大于当前且无 pre/build、sha256 长度与安装包哈希、安装包必须位于数据目录内且规范化后父目录正确；安装通过生成 PowerShell 辅助脚本（再次校验 `Get-FileHash`、`Start-Process installer /S /R /UPDATE -Wait`、等待 ack、超时退避）→ `handoff()`。
- **打包**：`PACKAGING.md` 给出完整步骤（`npm ci`、构建前端、`npm --prefix packages/desktop ci --ignore-scripts`、`RUSTUP_TOOLCHAIN=stable-x86_64-pc-windows-msvc`、`npm --prefix packages/desktop run build`），产物 `target/release/ofm-desktop.exe` 与 `bundle/nsis/*-setup.exe`；明确“只复制 `ofm-desktop.exe` 无法跨电脑运行，必须分发完整 NSIS 包”；安装/卸载钩子不按端口强杀、不删用户数据；桌面壳从 stdout 管道接收握手，不靠探测固定端口判断服务身份；回退方式为安装旧版完整包或改用 CLI，不删数据锁。

#### 1.3.5 对仓库 3 的批判性观察

- README 宣称“纯挂载：不改内核、无构建步骤、零依赖”，这只对 **dsh 内的 Host/Client 半身**在宿主已提供 `@deepseek-ai/*` 的前提下部分成立：`package.json` 声明了 4 个 `peerDependencies`（`@deepseek-ai/cordis`、`dsh-commands`、`dsh-credentials`、`dsh-llm`、`schemastery` 等）和 `devDependencies`（esbuild、TypeScript、undici、legacy llm）；仓库还带预编译 `src/engine-parts/*.part`（约 44 MB 压缩的 `magpie-win32-x64.exe`，`vendor/magpie/engine.json`）、`vendor/channel-pack/pack.js`、`qoder-auth-wasm.wasm`，桌面与 standalone 形态还**随包分发 `node.exe`**。因此它**不是**一个可轻量嵌入 exe 的“零依赖库”，而是把 Node 生态整套打包的工程。
- 规模与复杂度极高：`client.js` 1 MB、`index.js` 170 KB、`src/` 338 个文件、`scripts/` 345 个文件、`docs/` 245 个文件、`packages/` 575 个文件。值得借鉴的是**工程模式**（握手、一次性登录、进程监督、清单签名、Tauri 打包、结构化的 Provider/引擎边界），而不是整体搬运代码。
- 分发边界复杂：`LICENSES/README.md` 与 `LICENSES/PROVENANCE.md` 自承历史版本含 AGPL-3.0-only（free-claude-code 参考）、GPL-3.0（opencode2api 历史移植）、Apache-2.0（rtk 参考，engine 为 BUSL-1.1）、Qoder auth WASM 分发依据未决，且指出 `LICENSES/` 目录未纳入 npm `files`，历史制品的完整对应源码仍需逐项核对。**不能把仓库根 `LICENSE`（MIT）当作全文可任意使用的依据。**

---

## 2. 仓库 1 核心实现机制

### 2.1 总体架构与数据流

```
            外部客户端（OpenAI SDK / Claude Code / Cline / 自研脚本）
                     │  Base URL http://127.0.0.1:8790/v1 , Bearer <client key 或全局 apiKey>
                     ▼
┌──────────────────────────── core/GatewayHttpServer.kt (NanoHTTPD, 2586 行) ────────────────────────────┐
│ 路由分发 → CORS → 鉴权 → 读包(限 8MB/413) → Anthropic 入站转换 → 客户端密钥额度/模型白名单          │
│ → GatewayMiddleware 改写 → resolveRoute → resolveCandidateRoutes → 候选循环：                          │
│   Provider 熔断 → 模型熔断 → 模型冷却 → 选账号(会话粘性/区域/并发闸门/策略)                             │
│   → refreshAccount → 请求净化 → 出站脱敏 → provider.openChat → 流式透传 / 聚合 → 记录调用               │
└───────────────┬─────────────────────────────────────────────────────────────────────────────────────────┘
                │ 调用
                ▼
┌──────────────────────────── core/GatewayEngine.kt (2485 行) ───────────────────────────────────────────┐
│ ProviderRegistry ── Provider 实现（trae/codebuddy/antigravity/chatgpt/loomy/raccoon/custom:*）        │
│ AccountPool · RoutingGroups · SessionAffinity · ConcurrencyGate · 熔断/冷却/指标 · ClientKeyStore      │
│ CallLogStore · RequestLog · GatewayMiddleware · PrivacyRedactor · RequestSanitizer · Proxy · 计费      │
└───────────────┬─────────────────────────────────────────────────────────────────────────────────────────┘
                │ KeyValueStore 接口
                ▼
BatchedKeyValueStore（200ms 合并后台刷） → SplitKeyValueStore（logs/usage/clientkey 前缀→日志文件，其余→主文件）
                → EncryptedKeyValueStore（每键一文件，AES-256-GCM，%APPDATA%\AIGateway\data\secure\）
                ▲
                │ 读写/管理（HTTP 127.0.0.1:8792，/ui/*）
┌───────────────┴──────────── server/UiApiServer.kt + UiRoutes.kt + EngineHost.kt ──────────────────────┐
│ /ui/state · /ui/models · /ui/logs · /ui/calls · /ui/settings · /ui/keys · /ui/groups · /ui/custom/* … │
│ 全部写操作为 POST；写操作经 host.mutate 串行化；备份/恢复/退出/更新检查等                               │
└───────────────▲─────────────────────────────────────────────────────────────────────────────────────────┘
                │ WebView2 加载 http://127.0.0.1:8792/（web/dist 静态资源）
┌───────────────┴──────────── C# WinForms 壳 shell/（AI Gateway.exe）────────────────────────────────────┐
│ 单实例判定 · 解析数据目录/端口 · 启动/复用 java 后端 · 等待 /ui/ping 就绪 · 托盘 · 关闭到托盘/退出     │
└─────────────────────────────────────────────────────────────────────────────────────────────────────────┘
```

**分层不变量**：`Provider` 的契约是“OpenAI 语义请求体进、OpenAI 语义 `ChatCall` 出；网关不知道供应商差异”（`core/src/main/kotlin/dev/aigw/core/provider/Provider.kt:80-86`）。这使新增供应商只需实现 `Provider` 并在 `ProviderBootstrap` 注册（或走 `custom:` 动态注册），不改 HTTP 层与路由层。

### 2.2 启动流程

#### 2.2.1 后端 `server`（`server/src/main/kotlin/dev/aigw/server/Main.kt`）

`fun main`（`Main.kt:37-145`）按以下顺序执行：

1. **解析参数/环境**：数据目录优先级 `--data` > 系统属性 `aigw.data` > 环境变量 `AIGW_DATA` > `%APPDATA%\AIGateway\data`（`resolveDataDir`，`Main.kt:389-396`）；安装目录 `--install-dir` / `aigw.installDir`（`:405-416`）；UI 端口 `--port` / `aigw.uiPort`（`:418-423`）；`--no-browser` 跳过开浏览器（`:426-429`）。
2. 设置 Antigravity 数据目录系统属性。
3. **实例隔离** `InstanceScope.acquire(dataDir)`（`Main.kt:40-45` 附近；实现见 `InstanceScope.kt:114-154`）：
   - 文件锁 `.instance.lock`；端口文件 `.instance.json`（原子 tmp+move，写 `uiPort/gatewayPort/pid/dataDir/derived`，`InstanceScope.kt:12-31`）。
   - 默认数据目录固定 UI 端口 `8792`，并额外占用旧版 `ServerSocket(8791)` 以兼容 Swing 锁；派生数据目录的 UI 端口由规范化路径哈希导出 `18100 + hash*2`，在 `SPAN=100` 内用真实 bind 探测找空闲端口（`fitPort/nextFreePort/isFree`）。
   - 已有实例运行时退出码 `EXIT_ALREADY_RUNNING=1`，无 Web 资源退出码 `EXIT_NO_WEB=2`。
4. `BackupManager(dataDir).applyPending()`：处理上一次请求的“两阶段恢复”（重启时生效，`server/src/main/kotlin/dev/aigw/server/BackupManager.kt:464`）。
5. 构造 `EngineHost(dataDir, installDir)`（`EngineHost.kt:31-60`）：`GatewayEngine(createDesktopStore(dataDir), preloadCallLogs=false, spillDir=null, onLog=...)`、`AutoRouteManager`、`BackupManager`；设置派生实例的 `uiPort`；`engine.migrateAccounts()`；注册自动备份（启动即备份一次，账号变化 3 秒防抖后备份，`EngineHost.kt` 的 `autoBackupNow/autoBackupSoon`，导出账号的 SHA-256 指纹去重）。
6. 解析 Web 根目录 `resolveWebRoot`（`Main.kt:357-387`）：系统属性 `aigw.web` → 代码源 jar 同级的发布布局 `<root>\app\*.jar` + `<root>\web\index.html` → 开发态 `web/dist`；缺 `index.html` 直接报错退出。
7. 启动 `UiApiServer(host, webRoot, uiPort)`（绑 `127.0.0.1`）与 `startGateway(host, scope)`（`Main.kt:176-194`）：门禁关闭（`host.gateClosed`）则不启动；默认数据目录用设置里的端口；派生实例用 `scope.gatewayPort`，默认目录端口被占则 `startGatewayFallback` 最多尝试 `GATEWAY_PORT_ATTEMPTS=12` 次。
8. `host.invalidateModelMeta()` 后台刷新模型元数据；`scope.writePortFile(gatewayPort, uiPort)`。
9. 调度**每日签到**（`scheduleDailyCheckin`，`Main.kt:239-269`：本地时间 10:00 单次触发后重排次日，启动时若已过 10 点且未完成则补签）与**更新检查**（`scheduleUpdateCheck`，`:296-339`：启动 6 秒后首查，之后每 6 小时，失败重排；强制更新时 `host.enforceGate()` 停止网关并持久化门禁文件）。
10. 注册关闭钩子：停定时器、UI 服务、host、引擎并释放实例锁；非 `--no-browser` 时打开 `http://127.0.0.1:<uiPort>/`；主线程 `join()` 常驻。

#### 2.2.2 桌面壳 `shell/`（C#，当前发布形态）

- **入口与参数** `shell/Program.cs` + `ShellArgs.cs`：支持 `--data`、`--port`、`--screenshot`、`--page`、`--scroll`、`--eval`、`--eval-out`、`--selftest`、`--dragtest`、`--force-dpr`、`--quit`；任何诊断参数置 `Headless`。`PathUtil.ResolveDataDir` 默认 `%APPDATA%\AIGateway\data`，`PathUtil.Same` 做忽略大小写的规范化路径比较。
- **启动流程**（`Program.cs`）：解析参数 → `ServerLauncher.LogPath = <dataDir>\shell-launcher.log`（`Program.cs:95`）→ 端口解析顺序 `--port` > `.instance.json` > 默认（约 `:106-127`）→ `ServerLauncher.IsAliveFor(dataDir, UiPort)` 检查是否已有同数据目录后端（调 `/ui/ping` 并核对 dataDir）→ 否则 `ServerLauncher.TryStart(dataDir)` 启动 → `WaitReady` 最多 90 秒，若子进程立刻退出则重试一次（约 `:216-248`）→ 在自定义 `TrayAppContext : ApplicationContext` 中创建 `ShellWindow`，即使窗口隐藏也保持消息循环 → 仅当壳自己启动了后端时，退出才停后端；外壳记录后端是否为自己所启。
- **后端定位** `shell/ServerLauncher.cs`：依次尝试随包 `runtime\bin\javaw.exe` + `app\aigw-server.jar`、开发脚本、系统 `java.exe`；参数含 `--data "<dataDir>" --install-dir "<exeDir>" --no-browser`（`ServerLauncher.cs:62`）；`WaitReady` 轮询就绪；`IsAliveFor` 校验 `/ui/ping` 的 dataDir 防止误连别的实例。
- **窗口/托盘** `shell/ShellWindow.cs`：无边框自定义标题栏 Form + WebView2；`NotifyIcon _tray` 菜单“打开 AI Gateway / — / 退出”（`EnsureTray`，约 `:174-191`）；`OnFormClosing` 只在 `_reallyExit`、`QuitAfterShot`、`Headless` 或 `CloseReason.WindowsShutDown` 时真正退出，否则取消并 `HideToTray()`（约 `:237-265`）；`InitWebView` 创建 `CoreWebView2Environment`、监听 `WebMessageReceived`、外链去重并用系统浏览器打开、导航锁定、从 WebView2 `devicePixelRatio` 同步 DPI、诊断截图/eval。
- **注意**：C# 壳**没有开机自启实现**（grep 未见 `Startup` 引用）；开机自启只存在于旧 Swing 版的 `desktop/src/main/kotlin/dev/aigw/desktop/Startup.kt:9-53`（HKCU `Software\Microsoft\Windows\CurrentVersion\Run`，值名 `AIGateway`，通过 `reg query/add/delete`，自测值 `AIGatewaySelfTest`，`launcherCommand()` 从 `java.home` 父目录推导 `AI Gateway.exe`），由 `desktop/Main.kt:2500-2508` 的托盘菜单项“开机自启（仅安装版）”驱动。这是当前 WebView2 版缺失的能力，也是二创需要补齐的。

### 2.3 配置加载与持久化

#### 2.3.1 存储分层

`EncryptedKeyValueStore`（`desktop/src/main/kotlin/dev/aigw/desktop/EncryptedKeyValueStore.kt`）：

- 根目录 `dataDir/secure`，主密钥 `dataDir/master.key`（32 字节随机，tmp+move 原子写；`icacls /inheritance:r /grant:r <USER>:(F)` 做尽力而为的 ACL 收紧）。
- 每个键一个文件：`MAGIC "AGW1"` + 12 字节随机 nonce + AES-256-GCM 密文 + 128-bit tag；写入 tmp+move；读取时无 magic 的旧值按明文兼容。
- 键名映射到文件名时，对 Windows 非法字符 `: * ? " < > | \0` 和 `%` 做逐段百分号编码（因此 `custom:<key>`、`account/<provider>/<uid>` 都能落盘），`keys(prefix)` 读回时解码。
- `migratePlaintext`（约 `:193-209`）：把旧版明文存储中 `account/`、`pool/`、`settings/`、`logs/`、`usage/`、`clientkey/`、`call/`、`login/` 前缀的键搬进加密存储，原文件挪到 `legacy-backup/` 后删除明文。
- `createDesktopStore(dataDir)`（约 `:226-231`）：`EncryptedKeyValueStore` + 迁移 + 外包 `BatchedKeyValueStore`。

#### 2.3.2 三个包装层的动机（注释已写明）

| 层 | 解决什么 | 语义 |
| --- | --- | --- |
| `SplitKeyValueStore` | 加密文件每次提交都整份重写；把体积大的调用记录/用量/密钥台账拆到独立日志文件 | `LOG_STORE_PREFIXES` 命中的前缀路由到 `EncryptedKeyValueStore(LOG_FILE_NAME)`，其余回退主文件；仅对路由到日志文件的前缀用批量合并 |
| `BatchedKeyValueStore` | 日志类写入不再每条同步刷盘，由后台线程合并提交 | `DEFAULT_INTERVAL_MS=200L`，提供 `flush()`、`flushStats`；凭证与设置仍同步写——“数据量小且不能丢” |
| 主文件同步写 | 账号、设置、客户端密钥、登录中间态 | 加密 + 原子替换 + ACL |

#### 2.3.3 主要配置键与数据结构

- **网关设置** `GatewaySettings`（`core/src/main/kotlin/dev/aigw/core/gateway/GatewaySettings.kt:11-50`）：`port=8790`、`apiKey=""`、`allowNoKey=true`、`exposeLan=false`、`corsAllowedOrigins=""`、`onlyUsableModels=false`、`refreshSkewSeconds=300`、`maxRotate=3`、`verboseLogging=false`、`logRetentionDays=30`、`callLoggingEnabled=true`、`requestLogCapacity=300`、`defaultProvider="trae"`。常量（`:68-75`）：`DEFAULT_PORT=8790`、`STORE_KEY="settings/gateway.json"`、保留天数 1..3650、日志容量 50..5000、`MAX_REFRESH_SKEW_SECONDS=3600`。`fromJson` 对越界值做钳制（`:90-108`）。
- **供应商设置** `ProviderSettings(enabled, defaultModel, options)`；存储键 `settings/provider/<id>.json`。
- **自定义供应商** `CustomProviderConfig(key, name, baseUrl, apiKeys, protocol="openai", models, imageModels)`，`providerId = "custom:$key"`，`normalizeKey` 将 `[^a-z0-9_-]+` 替换为 `-`，`deriveKey`；存储键 `settings/custom.json`。仓库 2 版本还带 `supportsImage/supportsAudio` 等字段（`CustomProvider.kt:151-172`）。
- 其他键（`ARCHITECTURE.md:172-195` 与 `SettingsRepository`）：`settings/routing_groups.json`、`settings/client_keys.json`、`settings/model_pricing.json`、`settings/middleware.json`、`settings/proxy.json`、`clientkey/usage|window|cycle/...`、`account/<providerId>/<uid>`、`pool/state/<providerId>/<uid>.json`、`logs/calls/<id>`、`logs/requests.json`。
- **调用记录溢出**：`CallLogStore` 摘要最多 8 KB，超长原文溢出到 `cacheDir/call-fulltext`（Android 侧）或构造参数 `spillDir`；单字段 ≤512 KB 字符，目录总量 ≤64 MB（`CallLogStore.kt`）；`server` 的 `EngineHost` 传 `spillDir=null`，所以桌面服务端只保留加密存储摘要。

### 2.4 OpenAI 请求处理全链路（`/v1/chat/completions`）

入口与路由分发在 `GatewayHttpServer.kt:65-102`，分发目标包括：`/v1/chat/completions`、`/v1/messages`（Anthropic 入站）、`/v1/images/generations`、`/v1/audio/transcriptions`、`/v1/models`、额度别名（credits）、`/api/usage/token`、`/v1/health`、`/v1/route`、`/v1/usage`、`/v1/usage/requests`、`/v1/limit`、`/metrics`（仅本机）、`/healthz`、`/authorize`；未匹配则排空请求体后 404，异常统一 500。

`chatCompletions`（`GatewayHttpServer.kt:368-1012`）主链：

1. **鉴权** `checkAuth`（见 §2.7）。
2. **请求体**：长度超限 413、解析失败 400；`/v1/messages` 请求先做 Anthropic→OpenAI 转换；解析 `stream`、`model`。
3. **客户端密钥策略**：若命中 `clientKey`，检查限额（超限 429 + `Retry-After`）与模型白名单（403 `model_not_allowed`）。
4. **中间件改写**：`middlewareChain` 在路由前改写请求体（别名、system 追加、think 标签等，`GatewayMiddleware.kt`）。
5. **路由**：`engine.resolveRoute(...)`；惰性建立候选列表 `candidateRoutes()`（只在需要时调用 `resolveCandidateRoutes`）。
6. **会话键**：`sessionKey = stableConversationId(rewritten)` 用于会话粘性（`SessionAffinity.kt`）。
7. **候选循环**：外层按候选 Provider 依次尝试，每层先看 Provider 熔断器、模型熔断器、模型冷却状态；`withModel` 设定解析后的上游模型。
8. **请求净化与出站脱敏**：`RequestSanitizer.sanitizeOpenAiBody`（向 system 消息插入零宽字符以规避上游内容审核——**合规风险功能，二创应删除**）；`PrivacyRedactor.redactOpenAiBody`（对出站文本做敏感串占位替换并在响应中还原）。
9. **内层账号尝试**：
   - `pickAccount`（`GatewayEngine.kt:2069-2090`）：会话粘性账号（仍须通过可用性/负载检查）→ 区域过滤 → `ConcurrencyGate.hasCapacity` → `pool.pickByStrategy(providerId, accountStrategy(), exclude)`（优先级/余额等策略）。
   - `concurrencyGate.tryAcquireNow` 立即拿并发槽；拿不到时若配置了排队，则 `tryAcquire(queueTimeoutMs)` 有界等待；再配合指数退避 + 抖动。
   - `provider.refreshAccount(account, settings.refreshSkewSeconds)`：仅在临期窗口真实刷新，轮换后的 token 必须回写（仓库 2 `ARCHITECTURE.md:209-235` 记录的 Antigravity/ChatGPT 刷新纪律）。
   - `AccountRateLimiter.acquire(minIntervalMillis, jitterMillis)` 做账号级限速。
   - `activeRequests` 记录请求阶段，供 `/ui/state` 与实时通知使用。
   - `provider.openChat(account, openAiBody)` 返回 `ChatCall`。
10. **失败分类与切换**（`Provider.classify(status, body)` + `ClassifiedError.decide()`）：
    - `CLIENT`：客户端错误，立即中止，**不惩罚熔断器**；
    - `SESSION_DEAD`：停用该账号并换下一个 Provider；
    - `MODEL_LIMIT`：标记模型冷却并换下一个 Provider；
    - 其他：记录熔断/指标/账号冷却后继续尝试；
    - HTTP 0（网络异常）重试；状态 ≥400 走 `classify`；空补全重试。
11. **成功**：记录熔断成功、清除冷却、记录指标、把会话粘性绑定到最终账号；**流式路径**把并发闸门所有权移交给流的 `onFinished` 回调，再走 `streamResponse`（Anthropic 入站带 SSE 翻译器）；**非流式**走 `aggregatedResponse`。
12. **全部候选失败**：若仅因并发闸门拒绝 → 429 `concurrency_limit`；否则 `GatewayErrorMapping.map`；若已有过上游尝试则写失败调用记录（`recordCall`，约 `GatewayHttpServer.kt:2329`）。

### 2.5 模型路由、账号池与故障切换

- **单入口路由** `GatewayEngine.resolveRoute`（`GatewayEngine.kt:1907-1997`）：
  1) 路由组优先（按规则排序，取第一个可用 Provider）；
  2) 去掉 `models/` 前缀；
  3) 显式 `provider/model` 前缀（别名归一化；子模型不存在则拒绝，`:1932-1947`）；
  4) 目录归属查找（目录就绪后拒绝未知模型）；
  5) `inferProviderByModel` 推断；
  6) 唯一启用 Provider / 推断回退 / `defaultProvider` 或第一个。
  - 热路径避免调用会触发上游请求的 `cachedExposedModels`。
- **候选路由** `resolveCandidateRoutes`（`GatewayEngine.kt:2152+`）：优先级 路由组 > 显式多 Provider 映射 > 启发式“同名模型”跨 Provider 判定；用于把同一模型自动故障切换到不同供应商。
- **路由组** `RoutingGroups.kt`：`GroupMember`、`GroupStrategy`、`GroupRule`、`RoutingGroup`、`RuleContext`、`RoutingGroupSettings(STORE_KEY="settings/routing_groups.json", PREFIX="group/")`；`RoutingGroupResolver` 的 `orderMembers/matches/estimatePromptTokens/bodyHasImage/isCompactRequest/detectFolder` 支持按 token 估算、图片、时间/星期、目录、压缩请求等规则匹配（`ruleContextOf`）。
- **智能路由** `desktop/src/main/kotlin/dev/aigw/desktop/AutoRouteManager.kt`：偏好存 `dataDir/auto-route.txt`，固定组 `groupId="auto"`；`enabled()/setEnabled()/rebuild(forceRefresh)/pruneInvalid()/chainCount/chainSummary`，由 `EngineHost` 在账号变化时触发重建并清理无效成员。
- **错误映射** `GatewayErrorMapping.kt:15-68`：没有任何上游尝试 → 503 `no_healthy_account`；否则按失败数最多者（并列按严重度 `SESSION_DEAD > QUOTA > SOFT_RATE > SERVER > NETWORK > NOT_FOUND > MODEL_LIMIT > CLIENT`）映射：
  - `SESSION_DEAD → 401 all_accounts_unauthorized`
  - `QUOTA → 429 insufficient_quota`
  - `SOFT_RATE → 429 rate_limit_exceeded`
  - `NETWORK → 502 upstream_unreachable`
  - `SERVER → 502 upstream_error`
  - `NOT_FOUND → 404 model_not_available`
  - `MODEL_LIMIT → 429 model_unavailable`
  - `CLIENT → 400 invalid_request`
  - 空 → 503 `all_providers_failed`
- **错误体格式** `OpenAiApi.kt:8-67`：`{ "error": { "message", "type": "api_error", "code" } }`；`/v1/models` 每项输出 `id=路由后的 fullId`、`object`、`created=1753600000`、`owned_by`、`display_name`、可选 `context_length`、`supports_reasoning/tools/vision/audio`（"1"/"true"）、可选 `pricing`（`prompt/completion/cache_read/cache_write`，`unit:"usd_per_million_tokens"`，仅定价模型）。
- **其他容错组件**（`core/src/main/kotlin/dev/aigw/core/failover/`）：`ProviderCircuitBreaker`、`ProviderMetricsTracker`、`ModelCooldownTracker`、`ConcurrencyGate`、以及 `AccountPool`、`SessionAffinity`、`EngineWatchdog`、`BoundedAsyncRunner`（NanoHTTPD 有界异步执行器，避免请求洪峰无限开线程）。

### 2.6 Provider 接入机制

- **接口** `Provider.kt:6-224`：
  - 枚举 `AuthKind { WEBVIEW_CALLBACK, DEVICE_CODE, SMS_CODE, OAUTH_LOOPBACK, NONE }`；`ProviderCapability { CREDIT_REFRESH, CHECKIN, TASKS, POINTS_BILLS }`；常量 `ACTION_CHECKIN="checkin"`、`ACTION_TASKS="tasks"`；`QuotaPack` 数据类。
  - 必须成员：`id`、`displayName`、`authKind`、`capabilities`、`listModels(account)`、`invalidateModelCache()`、`resolveModel(requested)`、`isInternalModel`、`openChat(account, openAiBody): ChatCall`、`refreshAccount(account, skewSeconds)`、`migrateAccount`、`classify(status, body): UpstreamError`、`hosts()`、`importCredentials(raw)`。
  - 可选能力：`supportsImageGeneration`、`generateImage`、`supportsAudioTranscription`、`transcribeAudio`、`creditInfo`、`creditPacks`、`taskList`、`pointsBills`、`performAction`、`supportsAction`、`hosts(region)`；`RegionAwareSupport { regionOf(account); regions() }`。
- **注册表** `ProviderRegistry.kt:9-30`：`LinkedHashMap` 保序，`register/get`（找不到时大小写不敏感回退）/`unregister/all/require`。
- **内置引导** `ProviderBootstrap.kt:18-76`：注册 Trae、Loomy、Antigravity、ChatGPT、CodeBuddy、Raccoon；自定义 Provider 由 `GatewayEngine.reloadCustomProviders()` 从 `settings/custom.json` 动态反注册/重建并注册为 `custom:<key>`（`GatewayEngine.kt:832-846`）。
- **自定义 Provider** `core/src/main/kotlin/dev/aigw/core/provider/custom/CustomProvider.kt:40+`：`authKind=NONE`、`capabilities={CREDIT_REFRESH}`，`openChat` 用 `HttpURLConnection`（连接超时 30 s，读超时 300 s）转发到用户填的 `baseUrl`；`resolveModel` 用配置的模型表；`hosts()` 解析 `baseUrl` 主机；`classify` 映射上游错误；`importCredentials` 把 API Key 包装成账号，`KEY_PREFIX="key-"`；支持图片生成与音频转写。**这是 MVP 唯一需要保留的 Provider 类型。**
- **Provider 的“平台相关”部分**：内置 Provider 依赖 WebView 回调/设备码/短信/OAuth loopback 等登录流程；Windows 上只有 `LoopbackCallbackServer.kt`（本机回调监听）与 `DeviceCodeLogin.kt`/`LoginProbe.kt` 等桌面辅助，而 `server` 版并没有完整暴露这些登录 UI（`UiRoutes.kt` 有 `/ui/login/browser|poll`、`/ui/login/sms/send|complete`，但 Web 前端的登录交互与供应商强耦合）。二创 MVP 全部去掉，只留 API Key 型 Provider。

### 2.7 鉴权与密钥管理

`GatewayHttpServer.kt` 中与安全相关的实现：

- **免鉴权本机路径**：`LOCAL_FREE_PATHS`（内部可观测路径，例如 `/healthz`、`/metrics` 等）先于鉴权放行，但 `/metrics` 仅本机可达。
- **主路径** `checkAuth`（`:2034-2059`）：
  1) `engine.clientKeyStore.authenticate(token)` → `AuthResult`（命中客户端密钥则带上 `clientKey` 供后续限额/白名单）；
  2) 无 Key 规则 `noKeyAllowedFor(remoteIp, exposeLan, allowNoKey) = allowNoKey && (loopback || !exposeLan)`（`:2019-2022`）；
  3) 全局 `apiKey` 常量时间比较 `MessageDigest.isEqual`。
- **Token 提取** `tokenOf`（`:2062-2076`）：`Authorization: Bearer <t>`、裸 `Authorization: <t>`、`x-api-key`、`x-goog-api-key`、查询参数 `?key=`。
- **401 响应**：`invalid_api_key`，按场景给不同 message。
- **客户端密钥** `ClientKeys.kt`（553 行）：`KeyLimit`、`ClientKey.allows(modelFullId)`、`ClientKeyStore`（`STORE_KEY="settings/client_keys.json"`，`SECRET_PREFIX="sk-gw-"`，长度 8..256，`add/update/remove/rotate/authenticate/byId/generateSecret`）与 `ClientKeyUsageLedger`（`charge`、`usageOf`、`windowBounds`、`check`、`reset`、`clear`；键 `clientkey/usage/`、`clientkey/window/`、`clientkey/cycle/`），支持按时间窗口限额与模型白名单。
- **CORS**（`GatewayHttpServer.kt:108-143`）：白名单为空 → `Access-Control-Allow-Origin: *`；非空 → 只对匹配的 `Origin` 回显并加 `Vary: Origin`；预检返回 204。非 SSE 响应调用 `closeConnection(true)`，注释说明原因是 NanoHTTPD keep-alive 下的线程饥饿问题。
- **透明文件操作**：`/authorize`（`:1993-2004`）完成 Trae 网页登录回调并返回 HTML；`/ui/account/import|export|import-all` 通过管理 API 导入导出账号（导出内容含明文凭证，应视为高敏数据）。
- **安全缺口（必须在二创修复）**：
  1) `UiApiServer` 只绑 `127.0.0.1`，**没有会话 Cookie、bootstrap token、Origin 或 Host 校验**（grep `UiApiServer.kt` 无 `Origin/auth/token/Cookie` 相关逻辑；`UiRoutes.kt` 只做 `ensurePost` 与 `host.mutate`）。本机任何进程、甚至浏览器里通过简单跨站 POST（取决于内容类型解析）都可能调用管理 API。需要加一次性 bootstrap token + `HttpOnly; SameSite=Strict` 会话 Cookie + `Origin`/`Host` 围栏（仓库 3 的 `management.mjs:548-590` 可直接照思路移植）。
  2) `allowNoKey=true` 与默认 `corsAllowedOrigins=""`（→ `*`）组合下，任何网页都能让本机浏览器调用 `http://127.0.0.1:8790/v1/chat/completions` 而不带 Key，消耗本机账号额度。二创应默认 `allowNoKey=false`，并在“无 Key 本机调用”时校验 `Origin` 为空或属于白名单。
  3) 主密钥 `master.key` 以裸 32 字节文件存放（仅靠 ACL），复制到同机/其他机器仍可用；二创应加 Windows DPAPI（`CryptProtectData`，CurrentUser）包裹。

### 2.8 管理 API、Web 前端与交互层

- **`UiApiServer`**（`server/.../UiApiServer.kt`）：NanoHTTPD 仅绑 `127.0.0.1`；静态资源路径穿越防护用规范化路径前缀比较（`:149-158`）；静态响应固定长度（非 chunked）；`readBody` 校验 Content-Length，`> MAX_BODY_BYTES` 返回 413，不完整返回 400；记录 UI 500 与 >1500 ms 的慢请求。
- **`UiRoutes` 路由表**（`UiRoutes.kt:25-31` 约定，`:43-203` 路由）：
  - 读：`/ui/state`（可选 `?models`）、`/ui/models`、`/ui/logs`、`/ui/calls`、`/ui/strategy`、`/ui/ping`、`/ui/groups`、`/ui/custom`、`/ui/keys`。
  - 写（全部 POST，串行 `host.mutate`，参数错误 400、业务失败 HTTP 200 + `{ok:false,message}`）：`/ui/gateway/start|stop`、`/ui/credits/refresh`、`/ui/account/enable|priority|delete|import|export|import-all`、`/ui/login/browser|poll`、`/ui/login/sms/send|complete`、`/ui/checkin/all`、`/ui/auto/toggle|chain|prune`、`/ui/settings`、`/ui/groups/save|delete`、`/ui/custom/save|delete|models|reload`、`/ui/theme`、`/ui/strategy/save`、`/ui/affinity/clear`、`/ui/cooling/clear`、`/ui/media/image|transcribe`、`/ui/backup` 与 `create|target|delete|restore|cancel`、`/ui/quit`（flushStore 后 250 ms 再 flush，最后 `Runtime.getRuntime().halt(0)`）、`/ui/update/check`。
  - `/ui/gateway/start` 在强制更新门禁期间被阻止（`gateClosed`）。
- **备份** `BackupManager.kt`：`autoSnapshot(fingerprint)`、`create(dir, auto)`、`list()`、`setTarget(dir)`、`delete(name)`、`requestRestore(name)`、`requestRestorePath(path)`、`cancelRestore()`、`applyPending()`；备份 zip 存放在数据目录之外；恢复为两阶段，下次启动前 `applyPending()`；手动备份目录做绝对路径校验。
- **Web 前端** `web/dist/app.js`：
  - 文件头注释：“全部状态由服务端 `/ui/state` 提供；前端只做渲染与交互，不发推理请求”（`app.js:2`）。
  - 状态 2 秒轮询：`setInterval(loadState, 2000)`（`app.js:5413`）；日志增量拉取 `/ui/logs?since=S.logSeq`（`app.js:5382`）并有 10 秒超时的兜底计时器（`:5414` 附近）；调用记录按需 `/ui/calls?limit=200`（`:4301`）；自定义供应商区块异步取一次，不进 `/ui/state`（`:2073` 注释）。
  - 由于没有前端源码工程，这部分**不能直接维护**，二创建议重建为有源码、有类型、可测试的前端工程，并保留 `/ui/state` 的“服务端聚合快照 + 前端纯渲染”设计。
- **Swing 旧壳** `desktop/Main.kt`（2765 行）：页面：overview、provider、account、model、gateway、smartRoute、keys、advanced、log；`installTray()`（`:2477-2529`）用 AWT `SystemTray` + Swing `JPopupMenu`（注释说明 AWT PopupMenu 有中文渲染 bug），菜单项“显示 / 隐藏”“启动 / 停止网关”“复制接入地址”“开机自启（仅安装版）”“退出”；托盘图标反映运行状态。
- **两套 UI 的取舍**：WebView2 版前端能力更全（12 个导航页），但依赖预构建 JS 且壳缺开机自启；Swing 版有托盘与自启、但页面与视觉老旧。**二创应只保留一套**：推荐保留 WebView2/Tauri 体系并把 `Startup.kt` 的自启逻辑迁入新壳。

### 2.9 日志与错误处理

| 维度 | 实现 | 位置 |
| --- | --- | --- |
| 请求日志（环形缓冲） | `RequestLog`，`LogLine`，容量 `requestLogCapacity`（默认 300，范围 50..5000），持久化键 `logs/requests.json`；按 `since` 增量读取 | `core/.../gateway/`、`UiRoutes /ui/logs` |
| 调用记录（用量） | `CallLogStore`：`CallRecord`、`UsageStats`、`add/fullText/list/delete/clear/totalStats/todayStats/dailyStats/purgeOlderThan/truncateFields/storageChars`；前缀 `logs/calls/`；默认保留 30 天；摘要 8 KB；溢出单字段 512 KB、总量 64 MB | `core/.../usage/CallLogStore.kt` |
| 服务日志 | `EngineHost` 通过 `onLog` 输出 `[aigw] ...`；壳的 `ServerLauncher` 写 `<dataDir>\shell-launcher.log`；**没有统一的滚动文件日志器**（服务 stdout 重定向细节未完整核实） | `EngineHost.kt:31-60`、`shell/Program.cs:95`、`shell/ServerLauncher.cs` |
| 上游错误分类 | `Provider.classify(status, body): UpstreamError` → `ClassifiedError.decide()`；最终 `GatewayErrorMapping.map` 输出 OpenAI 风格错误 | `GatewayErrorMapping.kt:15-68`、`Provider.kt` |
| HTTP 层错误 | 413（超限）、400（解析/参数）、404（未匹配 + 排空 body）、500（未捕获异常，UI 侧记录 500 日志） | `GatewayHttpServer.kt`、`UiApiServer.kt` |
| 出站脱敏 | `PrivacyRedactor.redactOpenAiBody` 对敏感串占位替换、响应还原（README 称有“脱敏变异测试”） | `core/src/main/kotlin/dev/aigw/core/security/PrivacyRedactor.kt` |
| 安全改写 | `RequestSanitizer` 零宽字符 system 注入（反审核）——**高风险，不得继承**；`PromptRiskRewriter` 仅存在于仓库 2 | `core/.../security/RequestSanitizer.kt`、仓库 2 `PromptRiskRewriter.kt` |
| 崩溃/自检 | 桌面 `CrashReporter`（Android 侧）；桌面 `SelfCheck.kt` 含 12 项自检（如注册表往返）；服务侧无独立崩溃转储 | `desktop/.../SelfCheck.kt`（Android `data/CrashReporter.kt`） |

### 2.10 构建与打包机制

- **Gradle**：多模块 Kotlin JVM 17；`:core` 只依赖 Gson + NanoHTTPD，便于被 `:cli`/`:desktop`/`:server`/Android 复用；`:server` 用 `application` 插件生成 `aigw-server` 分发包（`installDist`）。
- **WebView2 发布目录** `build\release-web\`（`build-web.ps1` 文件头）：
  - `AI Gateway.exe`（由 `shell/out/release/AiGatewayWeb.exe` 改名）；
  - 同目录必须有 `Microsoft.Web.WebView2.*.dll` 与 `WebView2Loader.dll`（托管包装按相对路径加载原生 loader）；
  - `runtime\`：来自 `build-release.bat` 用 `jlink` 生成的精简 JRE（`--add-modules java.base,java.compiler,java.desktop,java.sql,java.logging,jdk.crypto.ec,jdk.unsupported` 的 app-image）；
  - `app\`：`server:installDist` 的所有 jars，其中 `server.jar` 改名为 `aigw-server.jar` 供 `ServerLauncher` 定位；
  - `web\`：`web/dist` 的拷贝。
- **Inno Setup** `build-installer.ps1` + `shell/setup-aigw.iss`：`PrivilegesRequired=admin`（为了允许自选安装目录，尤其是 Program Files）；`Compression=lzma2/max`、`SolidCompression=yes`；中文 `.isl` 内置在仓库；`ExtraDiskSpaceRequired=0`（不写则 Inno 估算 55.9 MB，偏大）；`DirExistsWarning=no`；安装后可选启动；卸载时清理两处桌面的 `.lnk`。
- **打包缺陷/坑（来自脚本注释与代码）**：
  - 安装包**删除所有许可证/第三方声明**（`build-installer.ps1`），与 Gson（Apache-2.0）、NanoHTTPD（BSD-3-Clause，需按 POM 核对）、Kotlin（Apache-2.0）、OpenJDK（GPLv2+CE）等许可义务冲突，必须修复。
  - `build-web.ps1` 依赖旧版构建产物 `build\release\dist\AI Gateway\runtime`，两条流水线隐式耦合；`VER` 在 `build-release.bat`（`0.7.0`）、`build-installer.ps1`（`1.0.2`）、`EngineHost.kt` 的 `APP_VERSION = "1.0.2"`（`:624`，注释提示需与更新清单同步）、`UpdateChecker` 远端 `update.json` 四处手工同步，容易漂移。
  - `shell/build-shell.bat` 用系统 `csc.exe`，依赖 .NET Framework 4.8；没有 Debug/Release 单元测试、没有 NuGet 包锁定。
  - 硬编码的外部更新源：`UpdateChecker.kt:21-35` 的 `UpdateSource` 为 owner `Squemadylan`、repo `AI-Gateway-updata`、branch `main`、file `update.json`，`RAW_URL` + GitHub Contents API 双通道，`HOME_URL=https://pan.quark.cn/s/8fd93162bcab`，`CACHE_MS=30min`、`TIMEOUT_MS=8000`，并带强制更新闸门。二创必须替换或移除。

### 2.11 仓库 1 设计资产“保留 / 改造 / 删除”速查

| 资产 | 判定 | 理由 |
| --- | --- | --- |
| `Provider` 接口 + `ProviderRegistry` + `ProviderBootstrap` | **保留** | 清晰的扩展点；二创只注册 `CustomProvider` |
| `GatewayEngine` 的路由/候选/熔断/冷却/并发闸门/会话粘性/错误映射 | **保留并加测试** | 核心价值所在，逻辑与具体供应商解耦 |
| `GatewayHttpServer` 的 OpenAI 入站、鉴权顺序、错误体、SSE 透传、CORS | **保留并加固** | 修正默认 CORS/allowNoKey 风险；移除反审核净化 |
| `ClientKeys` + 用量台账 | **保留** | 满足“给不同工具发不同 Key 并限量”的刚需 |
| `EncryptedKeyValueStore` + `Split/BatchedKeyValueStore` | **保留并升级** | 加密/拆分/批量设计好；主密钥加 DPAPI 包裹 |
| `CallLogStore` + `RequestLog` | **保留** | 但降级为滚动文件日志 + 限额存储，注意溢出文件位置 |
| `server` 的 `InstanceScope`、`EngineHost`、`UiApiServer/UiRoutes`、`BackupManager` | **保留并改造** | 加 UI 会话鉴权；去掉强制更新/签到/外链更新源；合并有效路由 |
| `shell/` C# WebView2 套壳 | **可保留或替换为 Tauri 2** | 已有单实例/托盘/启动/就绪探测；缺自启、缺签名校验、前端无源码、工具链陈旧 |
| `desktop/` Swing UI 与 `Startup.kt`、`AutoRouteManager.kt` | **删除 UI，迁移 2 个类** | `EncryptedKeyValueStore`/`AutoRouteManager` 被 server 依赖；`Startup.kt` 逻辑迁到新壳 |
| `web/dist` 预构建前端 | **替换** | 无源码无法持续迭代；其“`/ui/state` 快照 + 纯渲染”模式保留 |
| 内置 Provider（trae/codebuddy/antigravity/chatgpt/loomy/raccoon） | **MVP 移除** | 依赖非官方登录态/私有协议/反检测，ToS 与维护风险高 |
| `RequestSanitizer`、`AutoCheckin`、`UpdateChecker` 强制门禁、`sync-core.ps1` | **删除** | 合规/供应链/可重复构建风险 |
| 构建脚本里删除许可证的逻辑 | **删除** | 必须保留并随包分发第三方声明 |

---

## 3. 仓库 2、仓库 3 的可复用内容与适配方式

### 3.1 仓库 2（Android）→ Windows exe

#### 3.1.1 可迁移设计（按价值排序）

| 编号 | Android 设计 | 源码依据 | 迁移到 Windows exe 的改造方式 |
| --- | --- | --- | --- |
| A1 | **单 State + 快照刷新（快照/轻量刷新分离）** | `AppUiState`（`app/.../ui/AppViewModel.kt:284-388`）、`refresh()`（`:546-624`）、`refreshRecords()` | 服务端已有 `/ui/state` 聚合；把 `/ui/state` 定型为带 `seq` 的快照结构（gateway、providers、accounts、models、settings、stats、update），前端只读渲染；调用记录/日志单独轻量接口 + SSE 增量。对应 `web/dist/app.js:5413` 的 2 秒轮询可升级为 SSE + 低频兜底 |
| A2 | **ProviderUi 注册表：页面不认识具体供应商** | `ui/providers/ProviderUi.kt`、`ProviderUiRegistry.kt` | Web 前端用**元数据驱动的通用表单**替代 Compose：后端在 `/ui/providers` 返回每个 Provider 的 `uiMeta`（字段 schema、登录方式、能力、帮助链接），前端按 `authKind` 选通用组件。新增 API Key 型供应商 = core 新增 `Provider` + 引导注册 + `uiMeta`，不改页面 |
| A3 | **存储拆分 + 批量提交 + 加密** | `AiGatewayApp.kt:111-123`、`EncryptedKeyValueStore.kt` | 直接沿用仓库 1 已有的三层（同源），但把主密钥保护升级为 DPAPI；Windows 上文件权限改用 ACL 收紧；保留“凭证/设置同步写、日志批量写”的语义 |
| A4 | **模型目录流式加载 + 每组进度** | `ARCHITECTURE.md:151-171`、`ProviderModelsChunk`、`modelsLoading/modelLoadStates` | 服务端把 `engine.modelsStreaming(forceRefresh, onChunk)` 暴露为 SSE 事件 `models:chunk`，前端显示每个 Provider 的 `Loading/Done(count)/Failed(reason)` 骨架；失败保留旧目录（stale-while-revalidate） |
| A5 | **“期望运行”与“实际运行”分离（wantRunning）** | `data/KeepAlive.kt` 的 `KeepAlivePrefs` | Windows 壳配置 `desktop.gatewayAutoStart`（上次退出时是否运行）与 `desktop.autoStart`（开机自启）；启动时若 `wantRunning` 则自动拉起后端，用户点“停止网关”时仅停 HTTP 服务不改配置；关闭窗口→托盘不改变运行意图 |
| A6 | **真实探针 watchdog + 自愈** | `GatewayService.kt` 的 `EngineWatchdog`（真实 socket 探测，多次失败才重启/放弃） | Rust/C# 壳侧实现：每 3–5 秒探测 `/healthz` 或 stdout 管道存活；连续 N 次失败按 1s/2s/4s 退避重启后端（最多 3 次），仍失败则在窗口显示错误页与日志路径；避免仅凭“进程在”误判健康 |
| A7 | **崩溃日志与存储审计** | `data/CrashReporter.kt`、`StorageAudit` | Windows 壳：未捕获异常写 `crash\crash-YYYYMMDD-HHmmss.log`（含版本、OS、最近日志尾部、脱敏后的配置摘要），可选 WER LocalDumps/minidump；存储页展示各目录占用并可清理（更新缓存、崩溃日志、溢出全文） |
| A8 | **接入设置页的信息架构** | `ui/ApiSettingsScreen.kt:32-210` | 直接映射为 Web“网关设置”页：地址一键复制、端口（1–65535 校验）、`exposeLan` 开关与风险提示、`apiKey`、`allowNoKey`（默认关闭）、CORS 白名单（默认拒绝跨域）、默认供应商选择、刷新窗口、最大换号次数；保存时服务端钳制 |
| A9 | **批量操作进度/结果模型** | `AppViewModel` 的 `batchProgress`、`batchOutcome`、`busy` | 前端批量刷新额度/测试模型/导入账号时展示逐项进度与最终 `{ok, failed:[{id,reason}]}`；后端为每个批量任务返回任务 id 或同步返回分项结果 |
| A10 | **代理配置、容错参数页、幂等迁移** | `ProxyScreen.kt`、`ResilienceScreen.kt`、`migrateLegacy()` | Windows 侧可保留每 Provider/全局代理与排除列表；并发/退避/熔断参数做成显式设置表单，每项有范围校验与说明（Android `ResilienceScreen` 的做法）；数据迁移幂等并在迁移后写标记 |
| A11 | **主题/外观偏好持久化** | `AppearanceStore`、`HomeLayoutStore` | 前端本地存 `themeMode`、`density`，也可回写 `settings/ui.json`；不是核心，放 P6 |
| A12 | **发布版本以 `versionName` 单点驱动** | `.github/workflows/android-release.yml` | Windows 侧建立唯一版本源（如 `version.properties`），由脚本注入 `EngineHost`、Tauri/C# 资源、安装器与更新清单，避免仓库 1 四处版本漂移 |

#### 3.1.2 不应直接照搬到 Windows 的部分

| 类别 | 具体内容 | 原因 |
| --- | --- | --- |
| 进程存活 | `GatewayService` 前台服务、`START_STICKY`、`onTaskRemoved` 自愈、`GatewayBootReceiver`、`GatewayTileService`、`FloatingKeepAlive` 悬浮窗 | Android 的进程回收/Doze/厂商 ROM 保活模型；Windows 由壳进程监督 + 托盘 +（可选）计划任务解决 |
| 电源/网络锁 | `WakeLock`、`WifiLock`、电池优化白名单、`ConnectivityManager.restrictBackgroundStatus` | 无对应概念；Windows 用“阻止系统睡眠”仅在网关请求在途时按需调用 `SetThreadExecutionState`，默认不调用 |
| 密钥库 | `androidx.security.crypto.EncryptedSharedPreferences` + Android Keystore | Windows 无 Keystore；改用仓库 1 的 AES-256-GCM 每键一文件 + DPAPI 包裹主密钥 |
| 登录流程 | Custom Tabs、`LoginWaitService`、`CheckinOauthLoginActivity`、`CheckinWebLoginActivity` 等 | 依赖 Android Intent/Custom Tabs 规避进程冻结问题；Windows 原生浏览器回调与 127.0.0.1 回环即可（且非官方登录流程本身在二创中移除） |
| UI 技术 | Jetpack Compose、Material3、Miuix/Haze、reorderable、`MainActivity` 底部 Tab、悬浮玻璃导航栏、`Motion.kt` | Android 移动端交互与依赖；Windows 管理台用 Web 前端，桌面密度/键鼠交互另做 |
| 更新安装 | `ApkInstaller.kt`、FileProvider、“安装未知应用”权限、`ApkInstaller` 版本校验 | 改为 NSIS/Inno 安装器 + 代码签名 + 更新清单签名校验 |
| 权限/广播 | `AndroidManifest` 权限、通知渠道（`aigw_live` 等）、`LanAddresses` 的 Android WifiManager 实现 | Windows 用系统托盘通知/气泡（如需）、`GetAdaptersAddresses` 枚举网卡 |
| 编译与依赖 | `app/build.gradle.kts` 的 Android 插件/R8/Compose 依赖树 | 平台完全不同，不迁移依赖 |

### 3.2 仓库 3（dsh-our-free-model）→ Windows exe

#### 3.2.1 可借鉴的插件/模型接入模式

| 编号 | 模式 | 源码依据 | 在二创中的用法 |
| --- | --- | --- | --- |
| B1 | **结构化适配器契约（不绑定内核基类）** | `src/adapter.js:1-25`、`index.js:645-666`、`docs/architecture.md:5-52` | 二创的 `Provider` 继续走仓库 1 的接口，不用做插件运行时；但借鉴“能力发现 + 可选能力降级”：`listModels/resolveModel/openChat/classify` 必选，图片/音频/额度可选，UI 通过 `uiMeta` 显示可用能力 |
| B2 | **一个适配器、多条路由表达“可用性分组”** | `index.js:645` `registerAdapter([ROUTE_MAIN, ROUTE_REGION], adapter)`；`REGION` 路由用于地区受限模型 | 二创可把 `/v1/models` 的模型按“可用/冷却/无可用账号”分组呈现给管理台；路由层仍用单一 Provider id 对外，不引入多路由复杂度 |
| B3 | **能力按依赖延迟挂载，缺了只降级** | `index.js:135-152` `inject=['llm']` + `ctx.inject([...])` | 与二创的服务端模块化一致：管理 API、Web 静态资源、备份、更新检查各自可失败而不阻塞网关启动；例如 Web 根缺失时给出明确错误页入口，而不是整个后端退出（仓库 1 目前是直接退出码 2） |
| B4 | **子进程 stdout 握手 + 一次性登录能力** | `packages/desktop/src-tauri/src/service.rs:21-37,66-83,139-214`、`management.mjs:255-324,548-600` | 直接移植到二创壳：后端启动后向 stdout 输出 `{"protocol":"aigw-desktop-ready/v1","pid":...,"port":8792,"gatewayPort":8790,"bootstrap":"<43字符>"}`；壳校验 pid 后把 `http://127.0.0.1:<uiPort>/#login=<bootstrap>` 交给 WebView；管理 API `POST /ui/session` 用一次性 bootstrap 换 `HttpOnly; SameSite=Strict` Cookie；绝不通过探测端口判断服务身份 |
| B5 | **唯一数据目录锁 + 不接管未知服务** | `service.mjs:48-123`、`PACKAGING.md` 启动/登录/退出章节 | 保留仓库 1 的 `InstanceScope` 文件锁，再加壳层互斥量；发现已有同目录服务时，壳只打开管理台而不杀进程；退出只清理自己的子进程与自己的锁（token+pid 双校验） |
| B6 | **管理面安全模型** | `management.mjs:250-330,548-633,1120-1128`：bootstrap 单次、10 分钟 TTL、会话 64 上限、滑动续期、`HttpOnly; SameSite=Strict`、同源 Origin 校验、特权路由二次校验 | 修复仓库 1 `/ui` 无鉴权的核心参考；开关/配额/导出等“特权路由”要求已认证会话；静态页面只接受本机 Host |
| B7 | **LAN 中继与管理面隔离** | `src/forward.js:687-811`、`packages/standalone/README.md:46-90` | 二创若开放局域网推理：**新增独立监听器与独立 LAN Key**（不放管理页、不转发 `/`、`/healthz`、管理路径），或至少要求 `exposeLan=true` 时 `apiKey` 非空且 `allowNoKey` 对 LAN 不生效（仓库 1 已有 `noKeyAllowedFor` 规则），并把 LAN Key 与客户端 Key 体系分离、支持轮换 |
| B8 | **客户端 API Key 与 LAN Key 独立、可轮换** | `service.mjs` 端点 `GET /api/management/lan/key`、`POST /api/management/lan/key/rotate`（需 `{confirm:true}`）；`src/forward.js:103-136` | 二创把 `forwardKey`（本机）与 `lanKey`（LAN）分开存、分开轮换；轮换 LAN Key 立即使旧值失效；`constant-time` 比较 |
| B9 | **签名/完整性清单与可回滚更新** | `catalog/dsh-plugin.json`、`catalog/integrity.json`、`catalog/provenance.json`、`feed/manifest.json`、`src/updater.js`、`packages/desktop/src-tauri/src/update.rs:25-221` | 二创发布清单：`release.json` 含版本、安装包 URL、大小、SHA-256、Ed25519 签名（公钥内置壳中）；下载后校验哈希 + 签名、安装包必须位于缓存目录内、规范化路径防目录穿越；安装器 `Start-Process /S -Wait`，失败保留旧版，不启动强制门禁 |
| B10 | **单一版本/资源构建脚本** | `scripts/prepare-desktop.mjs:58-91`、`PACKAGING.md` | 一个 `prepare-desktop.ps1` 负责：校验并复制裁剪 JRE、后端 jars、前端产物、第三方声明、图标、许可证；失败即中止；版本号单点注入 |
| B11 | **Tauri 2 壳工程模板** | `packages/desktop/src-tauri/{Cargo.toml,tauri.conf.json,src/{lib.rs,service.rs,update.rs}}`、`packages/desktop/ui/titlebar.*` | 二创推荐方案 A′ 的壳直接采用：`single-instance` 插件、`TrayIconBuilder`、`CloseRequested` 拦截隐藏到托盘、单窗口权限仅授予服务地址、NSIS `installMode: currentUser`、资源映射 `service/` 与 `runtime/` |
| B12 | **独立服务 CLI 作为回退入口** | `packages/standalone/cli.mjs` | 二创保留 `aigw-server` 的 CLI 启动方式（已有 `serve.bat`），便于无 UI 服务器/调试/故障回退；CLI 打印管理地址（含一次性登录参数）与数据目录，不打印 Secret |
| B13 | **模型思考档位映射为预算、而非提示词** | `src/effort.js`、`docs/architecture.md:110-128` | 若二创要做“推理强度”参数，采用“档位 → `max_completion_tokens`/`reasoning` 预算”的显式映射表并写单测；不向 system 注入提示词（与反审核注入相反） |
| B14 | **失败统一词汇 + 冷却策略** | `src/route/classify.js`、`src/combos.js`、`CHAIN_SILENCE_MS = 25_000`（`src/adapter.js:41-56`） | 与仓库 1 的 `UpstreamError`/`ClassifiedError` 对齐；对“上游已接受但无任何 delta”的流式候选加静默超时后再切换（仓库 1 当前主要按异常/空补全处理，二创可为聚合/流式首包加 deadline 配置） |
| B15 | **前端纯静态构建 + 本地管理同源** | `packages/standalone/{frontend,web}`、`vite.config.mjs` | 二创 Web 工程使用 Vite + TS + 组件库；构建产物进 `web/dist`（或 `admin/`），由后端同源静态托管，避免 CORS 与额外端口 |

#### 3.2.2 不应照搬或需谨慎的部分

- **整体架构**：仓库 3 是 dsh 插件 + Node 运行时 + 多个渠道包 + Magpie（Go）本地引擎 + 扩展市场的巨型体系；二创不需要 dsh/Cordis、不需要 `client.js` 的手写 ModuleLoader bundle、不需要扩展市场与插件签名市场、不需要 `token-saver`/`local-optimize`/`effort` 等请求改写（其中部分带提示词注入）。
- **Node 运行时打包**：若二创选择 Kotlin 后端，不应再引入随包 `node.exe`；体积与攻击面都会上升。只有方案 B/C（Node 后端）时参考其打包。
- **渠道包与账号渠道**：`vendor/channel-pack/pack.js` 实现 LobsterAI、Qoder、TRAE、Cline、Loomy、Raccoon、MiniMax、ZCode、Gemini 等账号渠道，复用第三方登录态、含反检测/指纹逻辑，且带 `qoder-auth-wasm.wasm`（分发依据未决）。二创不复制、不启用。
- **匿名免费通道、EAC 协付/登录、Kilo、NVIDIA NIM、GitHub OAuth/Cloudflare Worker（`worker/`）**：均依赖作者或特定上游服务，不能当作自有能力；`worker/` 只可借鉴“部署校验/治理”的工程写法，不复用其外部服务。
- **自更新/公告/热重载**：`distribution=self` 模式会从作者仓库拉取更新并替换自身文件；二创不得沿用作者更新源，应按 B9 自建“自己的签名清单 + 自己的发布源”。
- **`forward.js` 的请求改写与流式修复**：`chatCompletions` 中包含工具参数中途截断修复、SSE 心跳、Anthropic/Responses 端点转换，这些是大量真实踩坑的结晶，但混杂大量业务策略；应按需抽取“SSE 心跳/取消传播/工具调用配对”小模块，并保留 MIT 归属声明。
- **`LICENSES/` 中列出的历史来源**：`src/o2a`、`src/local-optimize.js`、`src/token-saver/compact/` 等与 AGPL/GPL 历史代码有可追溯关系，二创不要复制这些目录。

### 3.3 两仓库可复用模式与二创组件映射汇总

| 二创组件 | 来自仓库 1 | 来自仓库 2 | 来自仓库 3 |
| --- | --- | --- | --- |
| 网关核心（路由/故障转移/密钥） | 主体复用 + 加固 | `SplitKeyValueStore`、流式模型目录、批量进度语义 | 失败词汇对齐、流式静默超时思路 |
| Provider 扩展 | `Provider` 接口 + `CustomProvider` | `ProviderUiRegistry` → 元数据驱动表单 | 能力降级、单适配器多路由分组思路 |
| 配置与存储 | AES-GCM 存储 + 三层包装 | wantRunning 模型、迁移幂等、EncryptedSharedPreferences 的“仅白名单异常才清空”原则 | `JsonStore` 损坏备份、权限收紧、原子写思想 |
| 管理台 | `/ui/state` 快照 + 纯渲染前端 | 设置页信息架构、状态/进度字段设计 | React/Vite 工程结构、同源静态托管 |
| 桌面壳 | 单实例、托盘、后端拉起、就绪探测、关闭到托盘 | 真实探针 watchdog、崩溃日志、自启语义 | Tauri 2 壳、stdout 握手、一次性登录、单实例插件、NSIS 配置 |
| 安全 | 客户端密钥、CORS、常量时间比较、实例锁 | 存储自愈边界 | bootstrap Cookie 会话、Origin 校验、LAN Key 独立、更新清单签名/路径校验 |
| 打包/发布 | jlink + jpackage/Inno 流水线经验 | 单点版本号 + CI 测试门禁 | `prepare-desktop` 资源准备、NSIS currentUser、第三方声明随包、安装/卸载不删用户数据 |

---

## 4. 基于仓库 1 的 exe 二创方案

### 4.1 定位与前提（必须先确立的三件事）

1. **产品定位**：一款**本地优先的 OpenAI 兼容网关桌面应用**（代号 `AIGW-Desktop`，占位名称）。用户把自己的 OpenAI 兼容上游（官方或自建）以 API Key 形式接入，桌面应用在本机暴露 `http://127.0.0.1:8790/v1` 与管理台，负责多 Key 轮换、模型路由、故障转移、用量/调用日志、客户端密钥分发。它不内置任何“免登录/免 Key”渠道，不替用户绕过上游计费或审核。
2. **授权前提（Gate）**（详见 §6）：
   - **路径 I（授权复用）**：取得仓库 1 作者对二创与分发的书面许可，并遵守仓库 2 `core` 的 MIT + 使用声明（若目标为商业用途，需另行取得 夕白 对商业使用的许可，或替换/重写受该声明约束的 core 代码）。只有路径 I 才可以直接复制/修改仓库 1 源码。
   - **路径 II（未获授权）**：不得复制仓库 1 代码；本报告的架构、接口、数据结构和排期可作为规格，用净室方式重写（或选择方案 C 的 .NET 技术栈从零实现），且仍不得复制仓库 2 的受限代码与仓库 3 的受限组件。
   - 本方案后续默认以**路径 I 成立**为前提描述“复用仓库 1”；若走路径 II，模块边界与里程碑不变，工作量按 §5 各阶段“重写系数 ×1.6~2.0”估算。
3. **只保留一套桌面壳**：废弃 Swing UI（保留迁移 `EncryptedKeyValueStore`、`AutoRouteManager` 与 `Startup.kt` 的思路），在前端源码化 + Tauri 2 壳与仓库 1 现有 C# WebView2 壳之间选定一套。默认推荐 Tauri 2（见 §4.3），团队无 Rust 能力时可直接沿用 C# 壳（方案 B），不影响其余设计。

### 4.2 MVP 范围与暂不实现范围

#### 4.2.1 MVP（必须交付）

| 模块 | 功能点 | 验收口径 |
| --- | --- | --- |
| 协议入口 | `POST /v1/chat/completions`（`stream=true/false`）、`GET /v1/models`、`GET /healthz` | 用 OpenAI 兼容 SDK / `curl` 走通流式与非流式；模型列表返回路由后的模型 id |
| 上游 Provider | 仅 `custom:*`（用户填 `baseUrl` + 一个或多个 API Key + 模型列表）与必要的 OpenAI 协议适配；支持“从上游拉模型列表” | 可创建/编辑/删除自定义供应商；Key 测试可用；上游错误正确映射 |
| 账号/Key 池 | 同一自定义供应商多 Key；启用/禁用、优先级、冷却/熔断、最多换号次数；会话粘性 | Key 失效/429/5xx 自动切换下一个 Key；全部失败时返回 §2.5 规定的错误码 |
| 路由 | 显式 `provider/model`、`model=auto`（同名模型跨 Provider 故障转移/轮询）、默认 Provider | 明确的路由规则与单测；不引入“智能链”自动生成 |
| 客户端密钥 | 创建/编辑/停用/轮换/删除；模型白名单；时间窗口 token/费用限额；用量查询 | 限额与白名单分别返回 429 与 403 `model_not_allowed` |
| 安全 | `/v1/*` 鉴权顺序沿用；`allowNoKey=false` 默认；CORS 默认拒绝跨域（显式白名单）；`/ui/*` 一次性 bootstrap + 会话 Cookie + Origin/Host 校验；主密钥 DPAPI 保护；本地文件 ACL | 无会话访问 `/ui/*` 返回 401；跨站 Origin 被拒；复制的 `master.key` 在另一 Windows 用户下无法解密 |
| 管理台 | 概览（运行状态/地址/今日用量/活跃请求）、供应商、账号/Key、模型、网关设置、客户端密钥、调用记录/日志、路由规则、备份与恢复、关于/更新 | 10 个页面全部可用；`/ui/state` 快照 + SSE 增量；断 SSE 自动回退 3–5 秒轮询 |
| 可观测 | 调用记录（保留天数可配）、请求日志环形缓冲、滚动文件日志 `shell.log`/`server.log`/`gateway.log`、日志导出（脱敏） | 日志可定位到请求 id、Provider、账号（脱敏）、状态码、耗时、错误分类 |
| 桌面能力 | 单实例、托盘（显示/隐藏、启停网关、复制地址、开机自启、打开日志、退出）、关闭到托盘、开机自启（HKCU Run，`--minimized`）、崩溃日志、后端进程监督与退避重启 | 见 §4.7 与 P3 验收 |
| 数据 | 加密 KV 存储（复用 `secure/` 格式并加 DPAPI）、旧版 `%APPDATA%\AIGateway\data` 的可选首次迁移、备份导出采用口令加密（Argon2id/PBKDF2 + AES-256-GCM） | 备份在另一台机器用口令可恢复；导出的明文凭证不以明文落盘 |
| 打包 | `jlink` 裁剪 JRE + NSIS 按用户安装（默认 `currentUser`，可选 admin 全局）+ 便携 zip（`portable.flag` 时数据在 exe 同级 `data\`）；随包第三方声明；代码签名 | 全新 Win11 虚拟机（无 JDK/Node）安装即用；含空格/中文路径安装与运行通过 |

#### 4.2.2 暂不实现（Out of Scope，明确不做或有条件再做）

| 项 | 决策 | 说明 |
| --- | --- | --- |
| 非官方 Provider 登录（trae/codebuddy/antigravity/chatgpt/loomy/raccoon/newapi 及仓库 3 的 10 个渠道） | **不做** | 依赖非官方登录态/私有协议/指纹与客户端伪装，ToS 与合规风险高；仅在取得上游书面许可并逐项评估后作为可选插件（P6+） |
| 自动签到、积分任务、额度自动领取 | **不做** | 与“自带 Key”定位无关，且仓库 1 的实现针对特定上游非公开接口 |
| `RequestSanitizer` 零宽字符反审核、`PromptRiskRewriter` | **不做** | 规避上游内容审核，违反上游条款与平台安全；从代码中删除 |
| 请求中间件“系统提示词注入/追加” | **MVP 不做** | 仓库 1 `GatewayMiddleware` 的 system 追加、think 标签等默认关闭或删除；如保留仅允许无提示词改写的“模型别名映射” |
| 智能路由 `AutoRouteManager` 的自动链生成 | **P6 可选** | MVP 只做显式路由组与同名模型故障转移；自动链生成依赖模型目录刷新，先不做 |
| 强制更新门禁、远端 `update.json`、夸克网盘链接 | **不做** | 替换为自建签名更新清单（默认只提示、不强制）；删除仓库 1 写死源 |
| 每日 10:00 自动签到调度 | **不做** | 随签到功能移除；`java.desktop` 模块是否仍需保留由 `jdeps` 复验（见 §7） |
| Anthropic `/v1/messages` 入站、图片生成、音频转写 | **P6 可选** | 代码已在 core，启用前需补测试与 UI；MVP 只做 OpenAI chat + models |
| 局域网访问/中继 | **P6 可选** | 若启用，必须独立 LAN Key + 管理面不暴露（借鉴仓库 3 B7/B8）；MVP 仅回环 |
| 多语言界面 | **P6** | 默认简体中文，文案抽 key 以便后续加英文 |
| 云端同步、账号体系、遥测 | **不做** | 纯本地；不做任何默认外发数据（更新检查在用户点击时才发请求） |
| 自动更新安装 | **P4 做到“检查 + 签名校验 + 半自动安装”，P6 再做应用内一键升级** | 首个版本允许“打开下载页 + 手动安装”或 `--silent` 升级器 |
| macOS/Linux | **不做** | 只做 Windows x64（Win10 1903+ / Win11）；架构上 core 为纯 JVM，保留未来可能 |

### 4.3 技术栈方案对比与推荐

| 维度 | **方案 A′（推荐）：Kotlin core+server + Tauri 2 壳 + React/Vite/TS 管理台 + jlink JRE** | 方案 B：保留仓库 1 C# WinForms + WebView2 壳 + Kotlin 后端 + 现有 `web/dist` 或重写前端 | 方案 C：.NET 10（C#）全量重写：Kestrel + Blazor Hybrid/WebView2（或 Avalonia） |
| --- | --- | --- | --- |
| 复用仓库 1 | core/server 逻辑最大化复用；仅替换壳与前端 | 最高（现有 `shell/` 与打包脚本可直接沿用） | 不能复用 Kotlin 代码（路径 II 可作净室重写选项），需重写约 8k+ 行核心逻辑及其测试 |
| 桌面壳能力 | Tauri 2 原生托盘、单实例插件、窗口权限、NSIS currentUser、进程监督脚手架完整（仓库 3 已验证） | WinForms 自带托盘/单实例/WebView2；缺开机自启与签名校验，需手写；`csc.exe` 直编、无 NuGet 锁、无测试工程 | WebView2/Blazor Hybrid 或 Avalonia 成熟；托盘需 WinForms 或第三方库 |
| 前端可维护性 | React 19 + Vite + TS 源码工程，类型共享、组件测试、Playwright | 若保留 `web/dist`：只有 5476 行预构建 `app.js`，**没有源码工程**，几乎不可持续迭代；重写则变成 方案 A′ 的前端 + 旧壳 | Blazor 组件可复用 C# 类型；但 UI 生态与招聘面较窄 |
| 运行时体积/依赖 | 裁剪 JRE（约 40–55 MB，待实测）+ Tauri exe（数 MB）+ 系统 WebView2；总安装包估计 55–70 MB | 裁剪 JRE + .NET Framework 4.8（系统自带）+ WebView2 DLL；约 55–65 MB | .NET 10 自包含裁剪 + 系统 WebView2；约 60–90 MB（Avalonia 原生更小） |
| 构建工具链 | JDK 17/21 + Gradle 8.11 + Rust MSVC + Node 24（前端） + NSIS（Tauri 自动下载） | JDK + Gradle + .NET Framework 4.8 `csc.exe` + Inno Setup 6（无需 Rust/Node） | .NET 10 SDK + Node（若用前端）/ 纯 C# |
| 进程监督/握手 | Rust 侧实现 stdout 握手、pid 校验、退避重启、日志接管，直接移植仓库 3 `service.rs` 模式 | C# 侧已有 `ServerLauncher`/`WaitReady`，需补握手（目前靠 `/ui/ping` 识别）与重启策略 | .NET 可直接用 `Process` + 命名管道，强类型好写 |
| 主要风险 | 两种工具链（JVM + Rust）运维；Tauri 首次构建需下载 NSIS/WebView2 组件；需要自定义 JRE 资源准备脚本 | 前端不可维护；工具链陈旧；无自启；打包脚本需大修；更容易继续积累合规债 | 重写成本最高；路由/故障转移边界条件多，回归风险大；失去与上游 core 的同步能力 |
| 适用场景 | 有 1–2 名会 Kotlin + 前端、能接受 Rust 模板代码的工程师；计划长期迭代 | 只有 1 人、必须 2–3 周内出可用版本、且能接受重写前端或维持现有页面 | 团队是 .NET 栈、无 Kotlin 经验，或授权路径 II 下决定不再沿用仓库 1 代码 |
| 结论 | **推荐** | 作为方案 A′ 的“壳降级路径”：后端与前端计划不变，只把 Tauri 壳换回 C# 壳并补自启/握手 | 仅在无 Kotlin 团队或无法取得授权时选择 |

**不推荐方案 D**：照搬仓库 3 的“Tauri 2 + Node 后端 + 渠道包”整套。原因：仓库 3 带大量账号渠道、Magpie Go 引擎、AGPL/GPL 历史代码来源与未决的 WASM 分发依据；Node 运行时 + 原生二进制使包体与攻击面显著增大；且其模型接入语义（combo、token-saver、effort 注入）与仓库 1 的 Provider 抽象并不一致，改造成本高于收益。

**推荐理由（方案 A′）**：
1. 仓库 1 的核心复杂度在路由/故障转移/密钥/存储，已有 110 个 core 测试文件可作回归基础；换语言重写没有收益。
2. 仓库 1 的 C# 壳+预构建前端是“能跑但不可持续”的状态：无前端源码、无自启、无签名校验、手工 `csc`；用 Tauri 2 壳 + Vite 前端一次性解决这四项，且仓库 3 已经把 Tauri 2 的关键踩坑细节（单实例、托盘、关闭到托盘、握手、NSIS、资源映射）踩过一遍。
3. 运行时只用 JVM（裁剪 JRE）+ 系统 WebView2，不引入 Node/Go 运行时；体积可控，离线安装可行。
4. 未来若要开放“插件式 Provider”，`Provider` 接口 + `ProviderUiMeta` JSON + 可选 JSON 描述文件即可扩展，不需要 Cordis 运行时。

### 4.4 目标目录结构

```
aigw-desktop/
├─ settings.gradle.kts / build.gradle.kts / gradle.properties / gradle/ (wrapper 8.11.1)
├─ core/                                   # Kotlin 17 库（裁剪自仓库 1 core）
│  └─ src/main/kotlin/dev/aigw/core/
│     ├─ provider/{Provider.kt, ProviderRegistry.kt, ProviderBootstrap.kt, custom/CustomProvider.kt}
│     ├─ gateway/{GatewayEngine, GatewayHttpServer, GatewaySettings, OpenAiApi, GatewayMiddleware, RoutingGroups, ClientKeys, ...}.kt
│     ├─ failover/{ProviderCircuitBreaker, ProviderMetricsTracker, ModelCooldownTracker, ConcurrencyGate, ...}.kt
│     ├─ pool/{AccountPool, AccountRateLimiter, ...}.kt
│     ├─ security/{PrivacyRedactor.kt}      # 移除 RequestSanitizer
│     ├─ store/ usage/ util/ update/
│     └─ src/test/…                         # 保留并补充测试
├─ server/                                 # Kotlin 17 应用 aigw-server
│  └─ src/main/kotlin/dev/aigw/server/
│     ├─ Main.kt                           # --data --ui-port --gateway-port --handshake --no-open
│     ├─ EngineHost.kt                     # 去掉签到/更新门禁；保留 mutate 写锁、备份
│     ├─ InstanceScope.kt                  # 文件锁 + 端口派生（沿用）
│     ├─ UiApiServer.kt                    # 静态资源 + /ui API + 会话鉴权入口
│     ├─ UiRoutes.kt                       # 仅保留 MVP 路由
│     ├─ UiAuth.kt                         # 新增：bootstrap/session/Origin/Host 校验
│     ├─ DesktopHandshake.kt               # 新增：stdout ready 握手
│     ├─ DesktopConfig.kt                  # 新增：读取壳层 config.json
│     ├─ FileLogger.kt                     # 新增：滚动日志（server.log / gateway.log）
│     ├─ BackupManager.kt / BackupCodec.kt # 改造：口令加密导出
│     └─ UpdateManifest.kt                 # 新增：验签更新清单（P4）
├─ platform-windows/                       # Kotlin 库：替代 desktop/ 的平台能力
│  └─ src/main/kotlin/dev/aigw/platform/windows/
│     ├─ EncryptedKeyValueStore.kt         # 迁自 desktop/，每键 AES-256-GCM
│     ├─ DpapiMasterKey.kt                 # JNA CryptProtectData/UnprotectData 包裹 master.key
│     ├─ AutoRouteManager.kt               # 暂不启用，P6 再迁
│     └─ WinAcl.kt                         # ACL 收紧（icacls / 安全描述符）
├─ shell/                                  # Tauri 2 壳（Rust）
│  ├─ src-tauri/
│  │  ├─ Cargo.toml / Cargo.lock / build.rs
│  │  ├─ tauri.conf.json                   # NSIS currentUser；资源 resources/service|runtime
│  │  ├─ nsis/{installer.nsi, hooks.nsh}
│  │  ├─ capabilities/default.json         # 仅授予本机管理地址与主窗口
│  │  ├─ icons/
│  │  └─ src/{main.rs, lib.rs, config.rs, paths.rs, service.rs, bootstrap.rs, tray.rs,
│  │            autostart.rs, logging.rs, update.rs}
│  └─ ui/{splash.html, error.html, titlebar.js, titlebar.css}
├─ web/                                    # React 19 + Vite + TS 管理台（有源码）
│  ├─ package.json / pnpm-lock.yaml / vite.config.ts / tsconfig.json / index.html
│  └─ src/
│     ├─ main.tsx / App.tsx / routes.tsx / theme.ts
│     ├─ api/{client.ts, types.ts, session.ts, events.ts}
│     ├─ store/{useSnapshot.ts, useSse.ts}
│     ├─ pages/{Overview, Providers, Accounts, Models, Gateway, ClientKeys, Routing, Logs, Backup, Settings}.tsx
│     └─ components/{AddressCopy, SchemaField, ProviderForm, StatCard, LogTable, ConfirmDialog, EmptyState}.tsx
├─ packaging/
│  ├─ runtime.modules                      # jlink 模块列表（构建时用 jdeps 校验）
│  ├─ portable/{README.txt, portable.flag}
│  └─ licenses/THIRD_PARTY_NOTICES.txt     # 随安装包与便携包分发
├─ scripts/
│  ├─ prepare-desktop.ps1                  # 校验/复制 JRE、jars、web/dist、声明、图标
│  ├─ build-server.ps1 / build-web.ps1 / build-runtime.ps1 / build-shell.ps1
│  ├─ package.ps1 / sign.ps1 / release.ps1 / verify-artifacts.ps1
├─ tests/
│  ├─ e2e/                                 # Playwright 冒烟与设置流程
│  └─ fixtures/                            # OpenAI 假上游（SSE 流、429、500、慢流）
├─ docs/
│  ├─ ARCHITECTURE.md / API.md / SECURITY.md / LICENSE_DECISIONS.md / RELEASE_CHECKLIST.md
└─ .github/workflows/{ci.yml, release.yml}
```

**运行时资源布局**（对应 Tauri `bundle.resources`，借鉴仓库 3 的 `resources/service` 与 `resources/runtime`）：

```
resources/
├─ runtime/                # jlink 裁剪 JRE：bin/java.exe、bin/javaw.exe、conf/、legal/、release
├─ app/                    # aigw-server.jar + core.jar + gson.jar + nanohttpd.jar + jna*.jar
├─ web/                    # Vite 构建产物（index.html、assets/*）
└─ notices/THIRD_PARTY_NOTICES.txt
```

对仓库 1 `ServerLauncher.cs` 的对应关系：随包启动命令由 `runtime\bin\javaw.exe -cp "app\*" dev.aigw.server.MainKt --data "<dataDir>" --handshake --no-open` 组成；预留 `--gateway-port`/`--ui-port` 由壳传入。

### 4.5 模块划分、关键接口与数据结构

#### 4.5.1 Kotlin 侧（沿用并新增）

```kotlin
// ---- 沿用仓库 1：core/provider/Provider.kt（节选成员，二创保留全接口）----
interface Provider {
    val id: String                      // "custom:<key>"
    val displayName: String
    val authKind: AuthKind              // 二创 MVP 只会出现 NONE（API Key 型）
    val capabilities: Set<ProviderCapability>
    fun listModels(account: ProviderAccount?): ProviderModelCatalogView
    fun resolveModel(requested: String): String
    fun openChat(account: ProviderAccount, openAiBody: String): ChatCall
    fun refreshAccount(account: ProviderAccount, skewSeconds: Int): ProviderAccount?
    fun migrateAccount(account: ProviderAccount): ProviderAccount
    fun classify(status: Int, body: String): UpstreamError
    fun hosts(): List<String>
    fun importCredentials(raw: String): ProviderAccount?
}

// ---- 新增：Provider 的管理台元数据（借鉴仓库 2 ProviderUiRegistry / 仓库 3 configurableProviders）----
enum class UiFieldType { TEXT, PASSWORD, URL, NUMBER, BOOLEAN, STRING_LIST, SELECT }

data class UiField(
    val key: String,                    // 对应 ProviderSettings.options / CustomProviderConfig 字段
    val label: String,
    val type: UiFieldType,
    val secret: Boolean = false,        // true 时接口只回掩码，永不回显原文
    val required: Boolean = false,
    val placeholder: String? = null,
    val help: String? = null,
    val defaultValue: String? = null,
)

data class ProviderUiMeta(
    val id: String,
    val displayName: String,
    val authKind: String,               // "none" | "apikey"（MVP 只有 apikey）
    val capabilities: List<String>,     // ["chat","models"]，可选 "images","audio"
    val fields: List<UiField>,          // 驱动前端通用表单
    val docsUrl: String? = null,
    val description: String = "",
)

// ---- 新增：壳 ↔ 后端 stdout 单行握手（借鉴仓库 3 service.rs ready_address）----
data class DesktopReady(
    val protocol: String = "aigw-desktop-ready/v1",
    val pid: Long,
    val version: String,
    val dataDir: String,
    val gatewayPort: Int,
    val uiPort: Int,
    val bootstrap: String,              // 32 字节随机数 base64url，一次性，10 分钟有效
    val managementUrl: String,          // "http://127.0.0.1:<uiPort>/#login=<bootstrap>"
)
// 其它 stdout 协议消息：aigw-desktop-error/v1 { code, message }；日志一律走 stderr / server.log

// ---- 新增：壳与后端共享的“会话/鉴权”约定 ----
// POST /ui/session  { "bootstrap": "<token>" }  -> 204 + Set-Cookie: aigw_ui=<id>; Path=/; HttpOnly; SameSite=Strict
// 所有 /ui/*（除 /ui/session、/ui/ping、静态资源）要求有效 Cookie 且 Origin/Host 属于本机白名单
// 特权操作（导出账号、恢复备份、退出、改端口/密钥）二次校验 X-AIGW-Request: 1 与同源 Origin

// ---- 新增：壳层配置（明文、非敏感）DesktopConfig ----
data class DesktopConfig(
    val schemaVersion: Int = 1,
    val dataDir: String = "",                    // 空 = %APPDATA%\AIGW-Desktop\data
    val gateway: GatewayShellConfig = GatewayShellConfig(),
    val desktop: DesktopShellConfig = DesktopShellConfig(),
    val logging: LoggingConfig = LoggingConfig(),
    val update: UpdateShellConfig = UpdateShellConfig(),
)
data class GatewayShellConfig(val autoStart: Boolean = true, val port: Int = 8790, val uiPort: Int = 8792)
data class DesktopShellConfig(val closeToTray: Boolean = true, val autoStart: Boolean = false, val startMinimized: Boolean = false)
data class LoggingConfig(val level: String = "info", val maxFileMb: Int = 10, val maxFiles: Int = 7)
data class UpdateShellConfig(val channel: String = "stable", val feedUrl: String = "", val checkOnStart: Boolean = true)
```

**后端模块职责（最小改动原则）**：

| 模块 | 职责 | 相对仓库 1 的改动 |
| --- | --- | --- |
| `EngineHost` | 进程内唯一引擎、`mutate` 写锁、快照、备份 | 删除 `scheduleDailyCheckin`、`UpdateChecker`/`enforceGate`、`AutoRouteManager` 调用（P6 再启用） |
| `GatewayEngine` | 路由、候选、熔断、并发、账号池 | 删除 `sanitizer` 调用与 `reloadCustomProviders` 之外的内置 Provider 注册（`ProviderBootstrap` 只留 `custom`） |
| `GatewayHttpServer` | OpenAI 入口 | `CORS` 默认拒绝跨域；`allowNoKey` 默认 `false`；无 Origin 才允许无 Key；删除 `RequestSanitizer`；保留 `/v1/chat/completions`、`/v1/models`、`/healthz`，其余端点 P6 再按需启用 |
| `UiAuth`（新） | bootstrap 兑换、会话表（上限 64、8 小时滑动）、`Origin`/`Host` 检查 | 参照仓库 3 `management.mjs:255-324, 566-590` |
| `DesktopHandshake`（新） | 就绪后向 stdout 打一行 JSON；stderr 行转 `server.log` | 无 |
| `FileLogger`（新） | 滚动文件日志、请求 id、脱敏 | 无（替代 `println` 与 `shell-launcher.log` 单文件） |
| `platform-windows`（新） | `DpapiMasterKey`、`EncryptedKeyValueStore`、`WinAcl` | 从 `desktop/` 迁移并升级主密钥保护 |

#### 4.5.2 管理 API 契约（MVP）

| 方法与路径 | 请求/响应要点 | 鉴权 |
| --- | --- | --- |
| `POST /ui/session` | `{bootstrap}` → `204` + `Set-Cookie: aigw_ui=…; HttpOnly; SameSite=Strict`；bootstrap 单次使用、10 分钟过期；支持本机 `X-AIGW-UI-Token`（仅壳经 stdout 获得） | 无会话，但校验 `Origin`/`Host` 与 bootstrap |
| `GET /ui/ping` | `{ok:true, product:"aigw-desktop", dataDir, pid, version}`；不泄露端口以外信息 | 无（仅回环） |
| `GET /ui/state` | `?models=1` 可含模型；返回 `Snapshot`（含 `seq`）；前端首屏与轮询 | 会话 |
| `GET /ui/events` | SSE：`event: snapshot|gateway|models.chunk|log|call|config|notice`，每个事件带 `seq`；断线重连带 `Last-Event-ID` | 会话 |
| `GET /ui/logs?since=<seq>` | 增量日志行 `{seq, ts, level, text}` | 会话 |
| `GET /ui/calls?limit=200&before=<id>` | 调用记录分页；`GET /ui/calls/<id>` 取全文摘要 | 会话 |
| `GET/POST /ui/settings` | 读写 `GatewaySettings` 视图（敏感字段掩码） | 会话；写经 `mutate` |
| `GET /ui/providers` | Provider 列表 + `ProviderUiMeta` + 状态 | 会话 |
| `GET /ui/custom`、`POST /ui/custom/save|delete|models` | 自定义供应商 CRUD；`models` 用给定 `baseUrl`+`apiKey` 拉 `/v1/models` | 会话；key 不回显 |
| `POST /ui/account/save|delete|enable|priority|test` | 账号（API Key）CRUD/启停/排序/测试；`account` 只回掩码与指纹 | 会话 |
| `GET/POST /ui/keys`，`POST /ui/keys/rotate|delete|usage/reset` | 客户端密钥（`sk-gw-` 前缀）CRUD/轮换/用量重置 | 会话；写需 `X-AIGW-Request: 1` |
| `POST /ui/gateway/start|stop` | 启停 HTTP 网关（不改变 `autoStart` 意图以外的配置） | 会话 |
| `GET /ui/backup`、`POST /ui/backup/create|delete|restore` | 导出为口令加密文件；恢复两阶段（重启前 `applyPending()`） | 会话；导出/恢复需二次校验 |
| `POST /ui/quit` | 刷新存储后退出进程（壳同时收到 EOF 并清理） | 会话 + 二次校验 |

**统一约定**（沿用仓库 1 并修正）：所有写操作只允许 `POST` + `Content-Type: application/json`；写操作在 `host.mutate` 内串行；参数错误返回 400，业务失败返回 HTTP 200 + `{ok:false, message}`（或统一为 4xx，但**全项目必须一致**，前端集中处理）；错误体遵循 `{error:{message,type,code}}`。

#### 4.5.3 前端 TypeScript 类型（关键部分）

```ts
// web/src/api/types.ts（设计骨架，非仓库现有文件）
export interface Snapshot {
  seq: number
  ts: number
  gateway: { running: boolean; port: number; uiPort: number; localUrl: string; activeRequests: number }
  settings: GatewaySettingsView
  providers: ProviderView[]
  accounts: AccountView[]
  models: ModelView[]
  stats: { today: UsageView; total: UsageView; daily: DailyUsage[] }
  keys: ClientKeyView[]
  routing: RoutingGroupView[]
  update?: { available: boolean; current: string; latest?: string; notes?: string }
}

export interface UiEvent<T = unknown> { seq: number; type: UiEventType; payload: T }
export type UiEventType =
  | 'snapshot' | 'gateway' | 'models.chunk' | 'log' | 'call'
  | 'config' | 'notice' | 'provider.status'

export interface ApiError { error: { message: string; type: 'api_error'; code: string } }

export interface GatewaySettingsView {
  port: number; uiPort: number; apiKeyMasked: string; hasApiKey: boolean
  allowNoKey: boolean; exposeLan: boolean; corsAllowedOrigins: string
  onlyUsableModels: boolean; maxRotate: number; refreshSkewSeconds: number
  logRetentionDays: number; requestLogCapacity: number; callLoggingEnabled: boolean
  defaultProvider: string
}
```

**前端实现要点**：
- `useSnapshot` 负责首屏 `GET /ui/state?models=1`，随后建立 `EventSource('/ui/events')`；`seq` 小于当前 `Snapshot.seq` 的事件丢弃；SSE 断开超过 2 个心跳周期则回退 3 秒轮询并指数退避重连。
- `SchemaField` 按 `ProviderUiMeta.fields` 渲染输入；密码字段永不回显，保存时留空表示“不修改”。
- 地址/Key 复制用 `navigator.clipboard.writeText`（WebView2 需要窗口聚焦与权限，Tauri 侧用 `clipboard-manager` 插件或 `document.execCommand` 兜底）。
- 路由使用 `react-router` 的 Hash 模式或 `MemoryRouter`（WebView 内加载 `http://127.0.0.1:<uiPort>/#/providers`），避免刷新 404；后端静态回退到 `index.html`（仅对无扩展名的 GET）。
- 不使用任何 CDN 资源；字体/图标本地打包。

#### 4.5.4 配置格式

**A）壳层配置** `%APPDATA%\AIGW-Desktop\config.json`（明文，非敏感；手工可编辑；壳与服务都读，服务只读不写非敏感字段）：

```json
{
  "schemaVersion": 1,
  "dataDir": "",
  "gateway": { "autoStart": true, "port": 8790, "uiPort": 8792 },
  "desktop": { "closeToTray": true, "autoStart": false, "startMinimized": false },
  "logging": { "level": "info", "maxFileMb": 10, "maxFiles": 7 },
  "update": { "channel": "stable", "feedUrl": "https://updates.example.com/aigw-desktop/stable.json", "checkOnStart": true }
}
```
- 数据目录解析顺序：CLI `--data-dir` > 环境变量 `AIGW_DATA` > `config.json.dataDir`（非空）> 便携模式 `<exeDir>\data`（exe 同级存在 `portable.flag`）> 默认 `%APPDATA%\AIGW-Desktop\data`。
- 首次启动若默认目录不存在但 `%APPDATA%\AIGateway\data` 存在，弹窗询问“迁移旧数据”（复制而非移动，迁移前自动备份 `legacy-backup/`）；不静默接管。

**B）网关设置**（存储键 `settings/gateway.json`，经 `/ui/settings` 读写；**密钥类字段永不出现在明文文件**）：

```json
{
  "version": 2,
  "port": 8790,
  "apiKey": "<加密存储内；接口仅返回掩码>",
  "allowNoKey": false,
  "exposeLan": false,
  "corsAllowedOrigins": "http://127.0.0.1:8792",
  "onlyUsableModels": false,
  "refreshSkewSeconds": 300,
  "maxRotate": 3,
  "verboseLogging": false,
  "logRetentionDays": 30,
  "callLoggingEnabled": true,
  "requestLogCapacity": 300,
  "defaultProvider": "custom:my-openai",
  "uiAuth": { "enabled": true, "bootstrapTtlMs": 600000, "sessionTtlMs": 28800000 }
}
```

**C）自定义供应商**（存储键 `settings/custom.json`；`custom:<key>`）：

```json
{
  "providers": [
    {
      "key": "my-openai",
      "name": "My OpenAI",
      "baseUrl": "https://api.openai.com/v1",
      "apiKeys": ["<加密存储内，接口只回掩码>"],
      "protocol": "openai",
      "models": ["gpt-4.1-mini", "gpt-4.1"],
      "imageModels": [],
      "supportsImage": false,
      "supportsAudio": false,
      "timeoutMs": 300000
    }
  ]
}
```
- `key` 规范化规则沿用 `[^a-z0-9_-]+ → "-"`（`GatewaySettings.kt` 的 `normalizeKey`）；`providerId = "custom:" + key`。
- 账号仍按仓库 1 规则存在 `account/custom:<key>/<uid>`（一个 API Key 一个账号，`uid` 形如 `key-<hash 前缀>`）。

**D）客户端密钥视图**（存储键 `settings/client_keys.json` + 台账 `clientkey/*`，接口示例）：

```json
{
  "id": "ck_7f3a",
  "name": "laptop-cline",
  "secretMasked": "sk-gw-****-****-ab12",
  "allowedModels": ["custom:my-openai/gpt-4.1-mini", "auto"],
  "limit": { "windowSeconds": 86400, "maxTokens": 500000, "maxCostMicros": 2000000 },
  "enabled": true,
  "createdAt": 1790000000000
}
```
（Secret 原文只在创建/轮换响应的那一次返回；具体存储形态沿用仓库 1 `ClientKeyStore`。）

**E）更新清单（自建，签名）** `stable.json`：

```json
{
  "schemaVersion": 1,
  "channel": "stable",
  "version": "1.1.0",
  "minSupportedVersion": "1.0.0",
  "publishedAt": "2026-12-20T00:00:00Z",
  "notesUrl": "https://example.com/aigw-desktop/releases/1.1.0",
  "installer": {
    "url": "https://example.com/aigw-desktop/AIGW-Desktop-1.1.0-x64-setup.exe",
    "size": 61234567,
    "sha256": "<64 hex>"
  },
  "signature": "<Ed25519(base64) over canonicalJSON({schemaVersion,channel,version,minSupportedVersion,installer})>"
}
```
- 壳内置 Ed25519 公钥；验签失败或哈希不符即拒绝安装并删除临时文件；`version <= current` 忽略；下载文件保存到 `%LOCALAPPDATA%\AIGW-Desktop\updates\installer-<sha256>.exe`，安装前再次校验文件位于该目录（防路径穿越/符号链接，参照 `update.rs:67-96`）。
- 不实现“低于 `minSupportedVersion` 即停用网关”的强制闸门；最低版本只用于提示与阻止带已知漏洞的版本继续接收更新。

### 4.6 与仓库 1 的复用关系（保留 / 重写 / 新增 / 移除）

| 仓库 1 位置 | 关系 | 说明 |
| --- | --- | --- |
| `core/`：`GatewayEngine`、`GatewayHttpServer`、`Provider`、`ProviderRegistry`、`CustomProvider`、`AccountPool`、`ClientKeys`、`RoutingGroups`、`failover/*`、`GatewayErrorMapping`、`OpenAiApi` | **裁剪复用** | 删除内置 Provider 注册、`RequestSanitizer` 调用、anti-moderation 相关测试；`ProviderBootstrap` 只保留 `CustomProvider`；修正 CORS/allowNoKey 默认值；补 `ProviderUiMeta` |
| `core/`：`store/KeyValueStore.kt`、`SplitKeyValueStore`（来自仓库 2） | **复用/按需移植** | 仓库 1 core 当前没有 `SplitKeyValueStore`（在 `desktop/` 的存储包装中由 `BatchedKeyValueStore` 封装）；若移植仓库 2 版本需同时遵守其许可 |
| `desktop/`：`EncryptedKeyValueStore.kt`、`AutoRouteManager.kt`、`Startup.kt` | **迁移** | 前两者迁至 `platform-windows/`；`Startup.kt` 的 HKCU 逻辑改写进 Tauri `autostart.rs`；Swing UI 整体删除 |
| `server/`：`Main.kt`、`EngineHost.kt`、`InstanceScope.kt`、`BackupManager.kt`、`BackupCodec.kt` | **改造复用** | 加 `--handshake`、壳层端口参数；删签到/更新门禁/自动备份里的敏感字段；`applyPending()` 保留 |
| `server/`：`UiApiServer.kt`、`UiRoutes.kt` | **重写约 40%** | 加 `UiAuth` 会话；精简路由；删除 login/sms/checkin/auto/media/update/credits 路由；静态托管新前端 |
| `server/`：`UpdateChecker.kt`、`core/.../update/` | **替换** | 新建 `UpdateManifest.kt`（验签、提示、不自停服） |
| `core/`：`AutoCheckin.kt`、`core/.../security/RequestSanitizer.kt`、`core/.../gateway/GatewayMiddleware.kt`（system 注入部分） | **删除** | 高风险/非 MVP；`GatewayMiddleware` 若保留仅做别名映射 |
| `shell/`（C#） | **被替换（或作降级保留）** | 方案 A′ 用 Tauri 2；若选方案 B 则补握手、自启、重启策略、签名更新并换新前端 |
| `web/dist/` | **替换** | 新 React/Vite 工程产出到 `web/dist`，并提交源码与 lockfile |
| `build-web.ps1`、`build-installer.ps1`、`shell/setup-aigw.iss`、`build-release.bat` | **重写** | 拆为 `prepare-desktop.ps1` + `build-runtime.ps1` + `package.ps1`；单一版本源；**不删除任何许可证/声明**；NSIS 默认按用户安装（admin 可选） |
| `sync-core.ps1/.bat`、`upstream.ref` | **删除** | 用 `docs/LICENSE_DECISIONS.md` + 固定快照替代；如需吸收上游更新走人工 PR + 回归测试 |
| `cli/` | **保留** | 作为无 UI 回退入口（`aigw serve`）；与 server 的 `Main` 共用启动代码 |
| `design/`、`tools/` | **不打包** | 设计参考与探针脚本不进入发布物 |

### 4.7 Windows 平台能力设计

| 能力 | 实现设计 | 关键细节与验收 |
| --- | --- | --- |
| 配置持久化 | ① 壳层 `config.json`（明文、非敏感、原子写 + 读取校验，损坏时备份 `.corrupt-<ts>` 并用默认值）；② 网关/账号/密钥走 `EncryptedKeyValueStore` + `SplitKeyValueStore` + `BatchedKeyValueStore`；③ `master.key` 由 DPAPI 保护 | DPAPI 包裹格式：`"DPAPI1"` + 4 字节版本 + `CryptProtectData` 密文（`DATA_BLOB`，entropy 使用固定应用标识字节）；首次启动若发现旧裸 32 字节 `master.key`，解包正常后立即改写为 DPAPI 包裹并保留 `master.key.bak`；复制 `secure/` + `master.key` 到另一 Windows 账户后启动应提示“无法解密，是否重置密钥库”，**不得静默清空**（借鉴仓库 2 `EncryptedKeyValueStore.isKeyInvalidation` 白名单思路，只对确认不可解的错误提供显式重置按钮） |
| 单实例 | Tauri `tauri-plugin-single-instance`；第二次启动唤起已有主窗口并刷新一次性登录链接；服务端 `InstanceScope` 文件锁 + `.instance.json` 仍保留（防止绕过壳直接运行服务） | 双击两次只出现一个窗口；若同数据目录已有 CLI 服务在跑，壳显示“已有服务占用该数据目录”并给出打开管理台或选择其他目录的选项，不杀进程 |
| 系统托盘 | Tauri `TrayIconBuilder`：左键单击显示/隐藏主窗口；右键菜单：打开管理台、启动/停止网关、复制接入地址、开机自启（勾选）、打开日志目录、重启后端、退出；图标按状态切换（运行绿点/已停止灰/错误红） | 关闭窗口仅隐藏；托盘“退出”才真正退出并优雅停止后端（先 `POST /ui/quit` 或发 stdin 关闭指令，超时 5 秒再 `kill`，最后 wait）；Windows 关机时直接退出不阻塞 |
| 开机自启 | HKCU `Software\Microsoft\Windows\CurrentVersion\Run`，值名 `AIGWDesktop`，数据 `"<installDir>\AIGW Desktop.exe" --minimized`；由壳在读取 `config.json.desktop.autoStart=true` 时写入；不写 HKLM；提供 `--disable-autostart --self-test` 诊断模式（借鉴 `Startup.kt` 的自测值思路） | 打开开关 → 注册表值出现 → 注销/重启后托盘图标出现且网关按 `gateway.autoStart` 启动；关闭开关或卸载后值被删除；安装包升级不重复写多值 |
| 后端进程监督 | Rust `service.rs`：`Command::new(resources/runtime/bin/javaw.exe).args([...])`，`stdin` 用于发送关闭指令，`stdout` 读取握手/就绪行，`stderr` 写入 `server.log`；握手校验 `protocol` 与 `pid`；退出码映射到错误页 | 启动失败（Java 缺失/JAR 损坏/端口被占）→ 窗口显示错误页（含日志路径与“重试/选择目录/打开日志”）；运行中崩溃 → 退避 1s/2s/4s 重启最多 3 次，仍失败则停在错误页；用户主动停止网关（HTTP 服务）不等同于后端进程退出 |
| 日志目录 | `%LOCALAPPDATA%\AIGW-Desktop\logs\`（或随 `--data-dir` 时的 `<dataDir>\logs\`）：`shell.log`（壳）、`server.log`（后端 stdout/stderr 与业务日志）、`crash\crash-YYYYMMDD-HHmmss.log`；按 10 MB × 7 滚动；日志行统一带 ISO 时间、级别、模块、request id；对 `Authorization`、`x-api-key`、`sk-`、`sk-gw-`、`apiKey` 字段做正则脱敏 | 日志页“打开日志目录”调用系统资源管理器；导出诊断包只含最近 3 个日志文件 + 配置摘要（脱敏）+ 版本信息，不含 `secure/` 与账号 |
| 崩溃处理 | 壳捕获 Rust panic（`std::panic::set_hook`）与后端非零退出；记录子进程退出码、最近 200 行 stderr、版本；可选启用 WER LocalDumps 写 `%LOCALAPPDATA%\AIGW-Desktop\logs\crash\` | 人为杀掉 `javaw.exe` 后 5 秒内壳能重启或显示错误页并生成崩溃记录 |
| 安装包 | 首选 **NSIS**（Tauri 2 bundle）：默认 `installMode: currentUser` 安装到 `%LOCALAPPDATA%\Programs\AIGW Desktop\`（无需管理员）；可选构建“所有用户”安装器（`perMachine`，`RequestExecutionLevel admin`，默认目录 `C:\Program Files\AIGW Desktop\`）；安装/卸载钩子不按端口杀进程、不删用户数据；卸载默认保留 `%APPDATA%\AIGW-Desktop\`（仅删除安装目录与自启项） | 含空格与中文路径安装成功；安装后首次启动可用；卸载后自启项清除、快捷方式清除、用户数据保留；安装包内含 `THIRD_PARTY_NOTICES.txt`、JRE `legal/` 目录（**不删除**） |
| 绿色版 | `AIGW-Desktop-<ver>-portable-x64.zip`：解压到任意目录，exe 同级放 `portable.flag`，数据写 `<exeDir>\data`，日志写 `<exeDir>\logs`；不写 `%APPDATA%`（除 WebView2 用户数据目录由系统管理）；自启开关在便携模式禁用并说明 | 从 U 盘/中文路径运行正常；删除整个目录即卸载干净；同目录数据随目录迁移可用（`master.key` DPAPI 受当前用户限制，换机器/换用户需重新登录/重置密钥，需在文档说明） |
| WebView2 | Tauri 默认引导安装 WebView2 Runtime；启动前检测缺失则提示并打开微软下载页（离线部署可另附 Evergreen Bootstrapper 安装器） | 无 WebView2 的干净 Win10 上给出明确提示而不是白屏 |
| 代码签名 | CI 中对 `AIGW Desktop.exe`、卸载器、安装器做 Authenticode 签名并加时间戳；发布清单中的安装包 SHA-256 与签名绑定 | `signtool verify /pa` 通过；SmartScreen 信誉随证书积累 |
| 网络与防火墙 | 默认只监听 `127.0.0.1`；不自动创建防火墙规则；`exposeLan` 开启时在 UI 顶部展示监听地址与安全提示，用户手动放行或仅在 P6 由用户点击“添加防火墙规则”后执行 `netsh advfirewall`（需管理员） | 默认配置下外网/局域网无法访问；关闭 `exposeLan` 立即停止监听所有网卡 |
| 深链接/单实例唤醒 | 不需要自定义 URL 协议；`--minimized` 用于自启；`--data-dir <path>` 用于多数据目录（高级） | — |

### 4.8 关键代码骨架（设计骨架，非仓库现有实现）

> 以下仅为落实上述设计的最小骨架，明确标注为“新增/改造后的目标代码形态”，用于开发启动，不代表已经过编译验证。

**① 后端启动与握手（`server/.../Main.kt` 改造方向）**

```kotlin
fun main(args: Array<String>) {
    val opts = parseArgs(args)                       // --data --ui-port --gateway-port --handshake --no-open
    val dataDir = resolveDataDir(opts)               // 与仓库 1 优先级兼容
    val scope = InstanceScope.acquire(dataDir)       // 已有实例：打印错误并 exit(1)；否则写 .instance.json
    BackupManager(dataDir).applyPending()
    val host = EngineHost(dataDir, opts.installDir, handshakeMode = opts.handshake)
    val uiPort = opts.uiPort ?: scope.uiPort ?: 8792
    val gatewayPort = opts.gatewayPort ?: host.settings().port
    val ui = UiApiServer(host, resolveWebRoot(), uiPort)   // 内部挂 UiAuth
    ui.start(SOCKET_READ_TIMEOUT, false)
    host.engine.startOn(gatewayPort)                 // 失败按 startGatewayFallback 重试
    if (opts.handshake) {
        val bootstrap = UiAuth.mintBootstrap()       // 32B random, 10min TTL, 单次
        println(DesktopHandshake.toJson(DesktopReady(
            pid = ProcessHandle.current().pid(), version = APP_VERSION, dataDir = dataDir.canonicalPath,
            gatewayPort = host.engine.boundPort(), uiPort = uiPort, bootstrap = bootstrap.raw,
            managementUrl = "http://127.0.0.1:$uiPort/#login=${bootstrap.raw}")))
        System.out.flush()
    }
    Runtime.getRuntime().addShutdownHook(Thread { ui.stop(); host.engine.stop(); scope.release() })
    Thread.currentThread().join()                    // 关闭由 stdin 指令 / /ui/quit / SIGTERM 触发
}
```

**② Tauri 侧子进程启动与握手校验（`shell/src-tauri/src/service.rs`，参照仓库 3 `service.rs` 简化）**

```rust
pub struct ServiceProcess { child: Child, stdin: ChildStdin, ready: DesktopReady }

impl ServiceProcess {
    pub fn start(java: &Path, app_dir: &Path, web_dir: &Path, data_dir: &Path) -> Result<Self, String> {
        let mut child = Command::new(java)
            .arg("-cp").arg(format!("{}/*", app_dir.display()))
            .args(["dev.aigw.server.MainKt", "--handshake", "--no-open", "--data"])
            .arg(data_dir)
            .stdin(Stdio::piped()).stdout(Stdio::piped()).stderr(Stdio::piped())
            .spawn().map_err(|e| format!("无法启动内置 JRE：{e}"))?;
        let mut lines = BufReader::new(child.stdout.take().unwrap()).lines();
        let deadline = Instant::now() + Duration::from_secs(30);
        while Instant::now() < deadline {
            match lines.next() {
                Some(Ok(line)) if line.starts_with('{') => {
                    let v: serde_json::Value = serde_json::from_str(&line).map_err(|e| e.to_string())?;
                    // 只信任自己子进程 stdout 的握手，并校验 pid 与协议版本
                    if v["protocol"] == "aigw-desktop-ready/v1" && v["pid"].as_u64() == Some(child.id() as u64) {
                        return Ok(Self { child, stdin: child.stdin.take().unwrap(), ready: parse_ready(&v)? });
                        // 其余 stdout 行交给日志线程；真实实现需在等待循环里同时消费 stderr 与剩余 stdout
                    }
                }
                Some(Ok(_)) => { /* 非握手行转入 server.log */ }
                Some(Err(e)) => return Err(format!("读取服务握手失败：{e}")),
                None => break,
            }
        }
        let _ = child.kill();
        Err("后端在 30 秒内未就绪，请查看 logs/server.log".into())
    }
}
```
（上面为说明握手与 pid 校验的骨架；工程实现需把 stdout 读线程、stderr 读线程与超时/退出检测拆开，参照 `packages/desktop/src-tauri/src/service.rs` 的完整写法。）

**③ 管理 API 鉴权中间件（`server/.../UiAuth.kt` 逻辑骨架）**

```kotlin
class UiAuth(private val clock: () -> Long = System::currentTimeMillis) {
    private class Bootstrap(val token: String, val expiresAt: Long, var used: Boolean = false)
    private val bootstraps = mutableListOf<Bootstrap>()          // 或单例环形缓冲
    private val sessions = ConcurrentHashMap<String, Session>()  // id -> (expiresAt, privileged)

    fun mintBootstrap(): Bootstrap { /* SecureRandom 32 bytes -> base64url; expiresAt = now + 10min */ }

    /** 返回 null 表示未授权（401）；返回 Session 表示放行。 */
    fun authenticate(req: Request, isPrivileged: Boolean): Session? {
        if (!isLoopbackHost(req.headers["host"])) return null             // Host 必须是 127.0.0.1:<port> / localhost:<port>
        val origin = req.headers["origin"]
        if (origin != null && !isAllowedOrigin(origin)) return null      // Origin 若存在必须等于本机 UI 源
        val sid = req.cookies()["aigw_ui"] ?: return null
        val s = sessions[sid] ?: return null
        if (s.expiresAt < clock()) { sessions.remove(sid); return null }
        if (isPrivileged && !s.privileged) return null
        s.expiresAt = clock() + SESSION_TTL_MS                           // 滑动续期（上限 8h）
        return s
    }

    fun redeem(req: Request, token: String): Session? {
        // POST /ui/session：校验 Origin 同源 + token 精确匹配（常量时间）+ 未使用 + 未过期
        // 成功：标记 used、生成 session id、sessions[sid] = Session(now+SESSION_TTL_MS)，并触发 Set-Cookie
        // 失败：401，不区分“token 错误/过期”的细节
    }
}
```

**④ 前端会话与 SSE 客户端（`web/src/api/session.ts` / `events.ts` 设计骨架）**

```ts
// session.ts
export async function redeemBootstrap(token: string): Promise<void> {
  const r = await fetch('/ui/session', {
    method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ bootstrap: token }),
  })
  if (!r.ok) throw new Error('登录链接已失效，请从托盘重新打开管理台')
}

// events.ts
export function connectEvents(onEvent: (e: UiEvent) => void, onDown: () => void): () => void {
  let es: EventSource | null = new EventSource('/ui/events')
  let retry = 1000
  es.onmessage = ev => { onEvent(JSON.parse(ev.data)); retry = 1000 }
  es.onerror = () => { es?.close(); es = null; onDown(); setTimeout(() => { es = new EventSource('/ui/events') }, retry); retry = Math.min(retry * 2, 15000) }
  return () => es?.close()
}
```

**⑤ 壳层 `autostart.rs` 逻辑骨架**

```rust
const RUN_KEY: &str = r"HKCU\Software\Microsoft\Windows\CurrentVersion\Run";
const VALUE_NAME: &str = "AIGWDesktop";

pub fn set_enabled(enabled: bool, exe: &Path) -> Result<(), String> {
    if enabled {
        let cmd = format!("\"{}\" --minimized", exe.display());
        run_checked("reg", &["add", RUN_KEY, "/v", VALUE_NAME, "/t", "REG_SZ", "/d", &cmd, "/f"])
    } else {
        let _ = std::process::Command::new("reg").args(["delete", RUN_KEY, "/v", VALUE_NAME, "/f"]).status();
        Ok(())
    }
}
```
（实现时使用 `winreg` crate 或 `windows-sys` 的注册表 API 以拿到明确错误码；`reg.exe` 仅作快速原型，且需处理非零退出码与 `reg query` 自检，参照 `Startup.kt:9-53`。）

---

## 5. 开发落地计划

> 工期为**人日估算**，假设见 §7（1 名熟悉 Kotlin + TypeScript 的工程师，Rust 仅写模板代码；授权路径 I 成立；不含设计与法务等待时间）。每个阶段结束时必须产出可运行、可验证的增量，未执行项要如实记录。

### 5.0 阶段总览

| 阶段 | 目标 | 估算 | 出口门禁（必须全部满足才进入下一阶段） |
| --- | --- | --- | --- |
| P0 授权与基线 | 解决许可、固化快照、跑通仓库 1 原始构建与测试 | 2–4 人日 | 书面许可或净室决定；基线构建/测试结果记录在案 |
| P1 核心裁剪与安全基线 | 去掉高风险/非 MVP 代码，补齐 `/ui` 鉴权与安全默认值，DPAPI + 日志 | 5–8 人日 | core/server 单测绿；安全用例通过；curl 冒烟通过 |
| P2 管理台前端重建 | React+Vite+TS 十个页面 + SSE + 通用 Provider 表单 | 8–12 人日 | 页面清单全通；Playwright 冒烟绿；无 console error |
| P3 桌面壳与服务监督 | Tauri 2 壳：启动/握手/托盘/单实例/自启/退出/重启/错误页 | 6–10 人日 | P3 验收脚本全过（含非 ASCII 路径） |
| P4 打包、安装与更新 | jlink 运行时、NSIS 安装器、便携包、签名更新清单 | 4–7 人日 | 干净 Win11 虚拟机安装即用；篡改更新被拒；卸载保留数据 |
| P5 加固与发布 | 压力/模糊/安全清单/SBOM/文档/发布流水线 | 5–8 人日 | §5.6 验收清单全部打勾；候选版本完成签名 |
| P6 可选增强 | LAN 中继、Anthropic 入站、图片/音频、应用内更新、i18n | 按需 | 每项单独评审与排期 |

### 5.1 P0 · 授权与基线（2–4 人日）

- **目标**：让项目在法律上可分发、在工程上有可重复的基线。
- **主要任务**：
  1. 联系仓库 1 作者与仓库 2 作者（夕白），取得书面授权或确定净室路径；形成 `docs/LICENSE_DECISIONS.md`（记录：仓库 1 无许可证 → 授权范围/期限/是否允许商业分发；仓库 2 MIT+使用声明 → 是否允许商业使用；仓库 3 组件不引入）。
  2. 固化快照：新建内部 Git 仓库 `aigw-desktop`，以仓库 1 `b55d5a0` 的 `core/`、`server/` 为起点，**删除 `sync-core.ps1/.bat` 与 `upstream.ref`**；记录 `upstream.lock`（来源仓库、commit、各文件哈希）。
  3. 在干净构建机上跑通原始基线（未执行，命令见 §7.3）：`gradlew.bat :core:test :server:test`、`build-release.bat`、`build-web.ps1`、`build-installer.ps1`；把实际输出、耗时、失败点写入 `docs/baseline-report.md`。
  4. 检查依赖许可证：Gradle 依赖清单（Gson、NanoHTTPD、Kotlin stdlib、JNA 若引入）、JDK 版本（GPLv2+CE）、Tauri/Rust crates、NSIS/WebView2 条款，生成 `THIRD_PARTY_NOTICES.txt` 初稿。
  5. 决定壳：A′ 默认，B 作为降级；记录在 ADR（`docs/adr/0001-desktop-shell.md`）。
- **主要改动/新增文件**：`docs/LICENSE_DECISIONS.md`、`docs/baseline-report.md`、`docs/adr/0001-desktop-shell.md`、`upstream.lock`、`THIRD_PARTY_NOTICES.txt`；删除 `sync-core.*`、`upstream.ref`；`.github/workflows/ci.yml`（先接入 `:core:test :server:test` 与 `web` 构建占位）。
- **验收标准**：
  - 法律出口明确：路径 I 有授权文本存档；或路径 II 的净室规则（参与者、参考材料隔离、不得复制源码）成文。
  - 原始仓库 1 在构建机上能产出安装包并启动，`/v1/models` 与 `/ui/state` 可访问（记录截图/命令输出）。
  - `:core:test` 与 `:server:test` 实际执行结果（通过数/失败数/耗时）写入基线报告，不使用 README 的自报数字。
- **风险**：作者不回复或拒绝授权（→ 走路径 II，成本上升；立即决策，不要边写边等）；构建环境缺 JDK 17/21、WebView2、Inno Setup、Android 无关；上游 `core` 与 `:desktop` 的依赖在拆分时暴露隐藏耦合（先跑基线再动刀）。

### 5.2 P1 · 核心裁剪与安全基线（5–8 人日）

- **目标**：把仓库 1 变成“只做自带 Key 网关”的可测试后端，并修掉已发现的高危默认值。
- **主要任务**：
  1. `ProviderBootstrap` 只保留 `custom` 注册；从构建中剔除 trae/codebuddy/antigravity/chatgpt/loomy/raccoon 目录（或整目录移出 `settings.gradle.kts` 源集），清理对应用依赖；删除 `RequestSanitizer` 及其调用、`AutoCheckin`、`UpdateChecker`、签到/登录路由；保留 `PrivacyRedactor` 但默认关闭或仅显式开启（评估误伤）。
  2. 新建 `platform-windows/`：迁移 `EncryptedKeyValueStore`、`AutoRouteManager`；实现 `DpapiMasterKey`（JNA `Crypt32.CryptProtectData/UnprotectData`）与旧 `master.key` 升级；`:server` 依赖 `:platform-windows` 而非 `:desktop`，随后把 `:desktop` 的 Swing 源码移出构建。
  3. `UiAuth` + `UiApiServer`：新增 `POST /ui/session`、会话 Cookie、`Origin`/`Host` 校验、特权操作二次校验；未认证访问 `/ui/*` 返回 401；静态资源不缓存敏感数据（`Cache-Control: no-store` 对 `/ui/*` JSON）。
  4. 安全默认值：`GatewaySettings.allowNoKey` 默认 `false`；`corsAllowedOrigins` 为空时**不再回 `*`**，而是“不发送 CORS 头”（拒绝跨域），并在设置界面明确说明；`noKeyAllowedFor` 仅当请求无 `Origin` 头且来自 loopback 时生效；`exposeLan=true` 时必须 `apiKey` 非空校验；`/metrics` 仅 loopback。
  5. `DesktopConfig` 读取 + 数据目录解析顺序；`DesktopHandshake` stdout 输出；`FileLogger`（server.log + gateway.log，滚动、脱敏）；删除 `onLog` 的裸 `println`；`Main.kt` 增加 `--handshake`、`--no-open`、`--gateway-port`。
  6. 恢复与备份：`BackupManager` 保留两阶段恢复；新增“口令加密导出”（PBKDF2-HMAC-SHA256 ≥ 60 万次或 Argon2id（若引入纯 JVM 库）+ AES-256-GCM；文件头写 KDF 参数与盐），明文 zip 仅存内存流。
  7. 测试：为 `resolveRoute`、`resolveCandidateRoutes`、`checkAuth`、`noKeyAllowedFor`、错误映射、CORS、UiAuth、DPAPI 迁移写单测；用 `fixtures/openai-stub` 起假上游覆盖 SSE/429/500/慢流/断流。
- **主要改动/新增文件**：`core/src/main/kotlin/dev/aigw/core/provider/ProviderBootstrap.kt`、`GatewayHttpServer.kt`、`GatewaySettings.kt`、`GatewayEngine.kt`；删除 `core/.../security/RequestSanitizer.kt`、`core/.../gateway/AutoCheckin.kt`、`server/.../UpdateChecker.kt`、内置 provider 目录；新增 `platform-windows/src/main/kotlin/.../{EncryptedKeyValueStore,DpapiMasterKey,WinAcl}.kt`、`server/.../{UiAuth,DesktopHandshake,DesktopConfig,FileLogger}.kt`；`server/.../Main.kt`、`UiRoutes.kt`；`server/src/test/.../{UiAuthTest,GatewaySecurityTest}.kt`；`fixtures/openai-stub/server.mjs`。
- **验收标准**：
  - `gradlew.bat :core:test :server:test` 全绿；新增安全用例全部通过：未带 Cookie 访问 `/ui/state` → 401；带错误 `Origin` 的 `POST /ui/session` → 403/401；伪造 `Host: evil.example` → 401；无 Key 且带 `Origin: https://evil.example` 调 `/v1/chat/completions` → 401；默认配置下响应不含 `Access-Control-Allow-Origin: *`。
  - 命令行冒烟（假上游）：创建自定义供应商 → 拉模型 → 创建客户端 Key → `curl` 流式/非流式 → 断开流后活跃请求数归零；上游返回 429 时切换到第二个 Key；全部失败返回 `rate_limit_exceeded`。
  - 把一个用户的 `secure/` + `master.key` 复制到另一个 Windows 用户下启动：不崩溃、不清空、给出明确的“密钥库不可解密”错误与显式重置入口（CLI/壳）。
  - 构建产物 `aigw-server` 的依赖树不再包含任何内置 Provider 专用的类文件或硬编码上游域名（grep 验收）。
- **风险**：删除内置 Provider 后 core 中仍有交叉引用（`GatewayEngine`、`ProviderModels`、`Admin` 路由等），需要按编译错误逐项清理，避免留下死代码；`desktop/` 被移出后 `EncryptedKeyValueStore` 的包名引用要同步改；DPAPI 通过 JNA 引入新本地库（`jna.jar` 自带 native stub 释放到临时目录，需验证被杀软误报与只读目录行为）。

### 5.3 P2 · 管理台前端重建（8–12 人日）

- **目标**：用有源码的 React + Vite + TypeScript 工程替换 `web/dist`，覆盖 MVP 页面。
- **主要任务**：
  1. 初始化 `web/`（pnpm + Vite + React 19 + TS + 路由 + 轻量状态库如 Zustand 或自写 Context；组件库可选 Ant Design/Radix+Tailwind，需锁版本）。
  2. `api/types.ts` 与 `api/client.ts`：统一 `fetch` 包装（credentials: same-origin、401 时提示从托盘重新打开、400/`{ok:false}` 归一化展示）。
  3. 会话：从 URL hash 读取 `#login=<token>` → `POST /ui/session` → `history.replaceState` 清掉 hash → 加载快照；失败显示“登录链接已失效，请从托盘菜单重新打开管理台”。
  4. 状态层：`useSnapshot` + `useSse`（`/ui/events`），SSE 不可用时回退 3–5 秒轮询 `/ui/state`；所有变更操作后等待对应事件或主动刷新快照。
  5. 页面（10 个）：Overview（状态卡、接入地址复制、今日/累计用量、活跃请求、最近错误）、Providers（列表 + 通用 Schema 表单 + 测试连接 + 拉模型）、Accounts（Key 掩码、启停、优先级、测试、冷却状态）、Models（目录、可用性、复制模型 id）、Gateway（端口、apiKey、allowNoKey、CORS、默认 Provider、maxRotate 等）、ClientKeys（创建时一次性显示明文、白名单、限额、用量重置、轮换）、Routing（路由组/显式映射）、Calls & Logs（调用记录分页 + 日志增量、级别过滤）、Backup（加密导出、恢复、自动备份列表）、Settings/About（外观、日志目录、更新检查、版本与第三方声明）。
  6. 组件与可用性：表格/表单的加载态与错误态、危险操作确认对话框（删除 Key、恢复备份）、键盘焦点、中文字体本地化、无外部 CDN。
  7. E2E：Playwright 启动假上游 + 后端，走“登录 → 新建自定义供应商 → 测试 → 创建 Key → 发一次请求 → 在调用记录看到 → 导出备份”主流程。
- **主要改动/新增文件**：`web/package.json`、`pnpm-lock.yaml`、`vite.config.ts`、`tsconfig.json`、`index.html`、`src/**`、`tests/e2e/**`；`build-web.ps1`（改为先 `pnpm build` 再拷贝 `dist` → `resources/web`，并在 CI 做 `--frozen-lockfile`）。
- **验收标准**：
  - 10 个页面全部可用且与后端真实数据联动；空态、错误态、加载态明确；刷新页面（在 `#/` 路由下）不 404。
  - Playwright 主流程与“未登录直接访问 `#/providers` 显示失效提示”用例通过；构建产物体积记录在案（gzip 后 JS 目标 ≤ 400 KB，按实际组件库调整）。
  - 断网/杀掉 SSE：5 秒内界面显示“实时连接断开，轮询中”，恢复后自动切回 SSE。
- **风险**：后端 `/ui/state` 字段多且 Gson 序列化形态与仓库 1 前端隐式耦合（如字段名大小写、`ok:false` 语义），需要先写一份 `docs/API.md` 契约再写页面；组件库引入会增加包体；WebView2 中 `EventSource` 与 Cookie 同源可用，但需验证 SameSite=Strict 在 `http://127.0.0.1` 下的行为（同源 fetch 不受影响）。

### 5.4 P3 · 桌面壳与服务监督（6–10 人日）

- **目标**：用 Tauri 2 壳取代 C#/Swing 壳，完成启动、握手、托盘、单实例、自启、关闭到托盘、崩溃/重启与错误页。
- **主要任务**：
  1. `shell/src-tauri` 工程：`Cargo.toml`（tauri 2 + tray-icon + single-instance + serde + sha2 + semver + dirs/winreg/ed25519-dalek 等，锁定 `Cargo.lock`）、`tauri.conf.json`（NSIS、资源映射、窗口创建由 Rust 控制）。
  2. `config.rs`/`paths.rs`：读写 `config.json`（原子写、损坏备份、默认值）；解析数据目录（兼容 `--data-dir`、便携模式）（Rust 侧只处理壳配置，不解析加密存储）。
  3. `service.rs`：启动 `resources/runtime/bin/javaw.exe -cp "resources/app/*" dev.aigw.server.MainKt --handshake --data <dataDir> --gateway-port <p> --ui-port <p>`；stdout 线程读握手/错误协议并校验 pid；stderr 线程写 `server.log`；超时 30 秒；退出时先发关闭指令（stdin `shutdown\n` 或 `POST /ui/quit`），5 秒后强杀并 wait。
  4. `bootstrap.rs`：用握手里的 `managementUrl` 创建主窗口并加载；窗口导航锁定为 `http://127.0.0.1:<uiPort>` 前缀；外链用系统浏览器打开（白名单 http/https）。
  5. 托盘与窗口：`TrayIconBuilder` 菜单（打开管理台、启动/停止网关、复制接入地址、开机自启勾选、打开日志目录、重启后端、退出）；`CloseRequested` 拦截隐藏；`show_existing` 单实例唤起并调用后端 `createManagementBootstrap` 等价物刷新登录链接（由壳调用 `POST /ui/bootstrap/rotate` 仅限回环+壳内令牌，或重启窗口加载新握手地址）。
  6. 自启 `autostart.rs`：HKCU Run 写入/删除、查询自检；`--minimized` 启动时不显示窗口只驻留托盘；便携模式禁用。
  7. 监督循环：健康检查（子进程存活 + `/healthz` 3 秒超时）；异常退出按 1s/2s/4s 退避重启，最多 3 次；UI 错误页（`error.html`）展示错误码、日志路径、“重试 / 打开日志 / 更换数据目录”。
  8. 前端加载页 `splash.html` 与错误页；窗口尺寸/位置记忆写入 `config.json`（新增 `window` 字段）；DPI 与 Windows 缩放测试。
- **主要改动/新增文件**：`shell/src-tauri/{Cargo.toml, tauri.conf.json, src/*.rs, capabilities/*, icons/*}`、`shell/ui/{splash.html, error.html}`、`scripts/prepare-desktop.ps1`。
- **验收标准**：
  - 冷启动 `< 5 秒` 到管理台可交互（本机实测记录）；首次启动生成 `config.json`、`data/`、`logs/`。
  - 双击 exe 两次只留一个实例且聚焦已有窗口；关闭窗口后进程仍在托盘；托盘“退出”后 `javaw.exe` 在 5 秒内退出且无残留锁文件。
  - 任务管理器结束 `javaw.exe` → 壳在 1 秒/2 秒/4 秒内尝试拉起（日志记录）；连续失败 3 次后进入错误页；点击“重试”可恢复。
  - 开启开机自启 → 注册表值存在 → 重启后托盘出现、按 `gateway.autoStart` 启动监听；关闭后值删除。
  - 将程序安装/解压到 `D:\测试 目录\AIGW 网关\`（含中文和空格）所有流程通过；数据目录/日志目录路径正确。
- **风险**：Tauri 2 首次构建需下载 NSIS 与 WebView2 组件，离线构建机要预热缓存；Rust 侧异步与子进程管道处理需避免死锁（stdout/stderr 必须各自独立线程消费）；`javaw.exe` 无控制台时 stdout 管道在某些 JDK 版本需确认（若不可靠，改用 `java.exe` 配 `CREATE_NO_WINDOW` 或命名管道/临时 `.ready` 文件 + 一次性 nonce，仍要校验 pid）；Windows 上 `SameSite=Strict` Cookie 与本机 `http://127.0.0.1` 行为需实测。

### 5.5 P4 · 打包、安装与更新（4–7 人日）

- **目标**：产出可分发的签名安装包、便携包与可校验的更新通道。
- **主要任务**：
  1. `build-runtime.ps1`：`jdeps` 计算模块（从 `java.base、java.logging、jdk.crypto.ec` 起，按实际 `jdeps --print-module-deps app/*.jar` 结果增删；若移除签到后不再用 Swing Timer，评估去掉 `java.desktop`）→ `jlink --strip-debug --no-header-files --no-man-pages --compress=2`；保留 `legal/` 目录；输出到 `resources/runtime`。
  2. `prepare-desktop.ps1`：校验每个资源存在且非空（runtime java.exe、app/*.jar、web/index.html、THIRD_PARTY_NOTICES.txt、legal/），复制并写 `build-manifest.json`（版本、时间、各文件 sha256）；版本号从唯一来源 `version.properties` 注入 Gradle、Tauri、安装器与更新清单。
  3. NSIS 安装器：`installMode: currentUser` 为默认；另出 `perMachine` 构建用于需要全局安装的场景；安装/卸载钩子只清理快捷方式与自启项，不杀进程、不删 `%APPDATA%\AIGW-Desktop`；保留 `THIRD_PARTY_NOTICES.txt` 与 JRE `legal/`；安装器语言简体中文。
  4. 便携包：`AIGW-Desktop-<ver>-portable-x64.zip`，包含 `AIGW Desktop.exe`、Tauri 资源目录、`portable.flag`、`README.txt`（说明数据在同级 `data\`、DPAPI 限制、如何迁移）。
  5. 更新：`UpdateManifest.kt` + 壳 `update.rs` 实现“检查 → 验签 → 下载到 `updates\installer-<sha256>.exe` → 校验哈希/路径 → 用户确认 → 启动安装器 `/S /R /UPDATE` 并退出自身 → 失败回滚提示”；内置公钥可经编译期注入；不实现强制停服门禁。发布端提供 `scripts/release.ps1` 生成并签名清单。
  6. CI/CD：GitHub Actions/内部流水线四段：`test`（Gradle + 前端 lint/unit/e2e）→ `build`（Windows runner：runtime、server、web、Tauri）→ `package`（NSIS + zip + 生成清单 + 签名）→ `publish`（上传 artifacts + 校验和）；缓存 pnpm/Cargo/NSIS。
- **主要改动/新增文件**：`scripts/{build-runtime.ps1, prepare-desktop.ps1, package.ps1, sign.ps1, release.ps1, verify-artifacts.ps1}`、`shell/src-tauri/nsis/*`、`shell/src-tauri/src/update.rs`、`server/.../UpdateManifest.kt`、`version.properties`、`.github/workflows/release.yml`、`packaging/licenses/*`。
- **验收标准**：
  - 干净 Win11 虚拟机（无 JDK、无 Node、无 Rust、系统有 WebView2）：安装 → 首次启动 → 托盘 → 管理台 → 发一次真实/假上游请求 → 卸载；全程通过（记录步骤与结果）。
  - 安装到非默认目录（含空格/中文）成功；便携包在另一台虚拟机解压即用，数据落在同级 `data\`。
  - 构造被篡改的更新清单/安装包：验签失败或哈希不符时拒绝并删除临时文件；合法更新从 1.0.0 升到 1.1.0 成功且数据保留；`version` 不大于当前时忽略；安装包路径越出更新目录时拒绝。
  - 安装包清单检查：包含 `THIRD_PARTY_NOTICES.txt`、JRE `legal/`，不含 `LICENSES` 缺失问题；`signtool verify /pa` 通过。
- **风险**：`jdeps` 可能因反射/服务加载漏模块（启动报 `NoClassDefFoundError`/`InaccessibleObjectException`，需在干净环境逐项验证）；NSIS 与 Tauri 版本升级带来的模板变化；jlink 裁剪后 `legal/` 目录必须在安装包中保留；杀软对未知自解压/NSIS 的误报（代码签名与稳定发布可缓解）；更新通道私钥保管（放 CI Secret/HSM，绝不入库）。

### 5.6 P5 · 稳定性、安全加固与发布（5–8 人日）

- **目标**：达到可公开发布的稳定性与安全基线。
- **主要任务**：
  1. 压力与并发：`wrk`/`hey` 或自写脚本对 `/v1/chat/completions` 假上游（SSE）做 50–100 并发，验证 `ConcurrencyGate`、`BoundedAsyncRunner`、无泄漏线程/连接、`/ui/state` 在负载下 < 200 ms。
  2. 协议健壮性：异常 JSON、超大 body（> 8 MB → 413）、分块传输、BOM、超长 model 名、缺失字段、重复 header；对 `UiApiServer` 增加请求体上限（当前 `readBody` 有上限）与头大小限制。
  3. 安全清单：`/ui/*` 鉴权矩阵逐条测试；CSRF（`Origin`/`SameSite`）；Host header 注入；静态目录穿越（`..`、`%2e%2e`、反斜杠、ADS `file.txt::$DATA`）；XSS（错误消息中的上游 body 转义、前端不使用 `dangerouslySetInnerHTML`）；日志注入（换行转义）；备份文件口令强度提示；导出内容脱敏；剪贴板内容不写日志。
  4. 依赖与供应链：`gradle dependencies` 锁定与核对、`cargo audit`/`pnpm audit`、生成 SBOM（CycloneDX）、许可证清单复核、Tauri/NSIS 下载物校验。
  5. 兼容性与迁移：从仓库 1 数据目录迁移测试（账号、客户端密钥、设置、调用记录）；Windows 10 1903+/11、125%/150%/200% 缩放、多显示器；长时间运行（24 小时）内存/句柄观察。
  6. 文档与发布：`README`（安装、首次配置、接入示例、常见问题）、`docs/SECURITY.md`（威胁模型与默认安全边界）、`RELEASE_CHECKLIST.md`、`CHANGELOG.md`；发布候选版本签名并完成候选验收。
- **主要改动/新增文件**：`tests/load/*`、`tests/security/*`、`docs/SECURITY.md`、`docs/RELEASE_CHECKLIST.md`、`README.md`、`scripts/sbom.*`；针对发现问题的 `core/`、`server/`、`web/` 修复。
- **验收标准**：
  - 安全矩阵全部通过并归档输出；无高危/中危未修复项（或明确接受理由）。
  - 100 并发 SSE 压测 10 分钟无错误堆积、无活跃请求泄漏、内存曲线平稳（记录基线）。
  - SBOM 与许可证清单生成成功；CI 全绿；发布清单与安装包哈希、签名核对一致。
- **风险**：NanoHTTPD 2.3.1 较老，需确认社区安全公告（对比 2.3.1 与最新版；如需要评估替换为自写最小 HTTP server 或升级 fork）；压力下 `/ui` 与 `/v1` 共享 NanoHTTPD 线程模型可能互相影响（必要时分端口/独立 executor，仓库 1 已是两个 server 实例但同 JVM）；杀软/企业策略拦截本地监听端口。

### 5.7 P6 · 可选增强（按需排期，不计入 MVP 工期）

| 项 | 依赖 | 预估 |
| --- | --- | --- |
| 局域网推理：独立监听器 + 独立 LAN Key + 只读转发白名单（参考仓库 3 B7/B8） | P5 | 3–4 人日 |
| Anthropic `/v1/messages` 入站、`/v1/images/generations`、`/v1/audio/transcriptions` | P5，需补测试与 UI 开关 | 3–5 人日 |
| 应用内一键更新（下载→验签→静默安装→重启） | P4 | 2–3 人日 |
| 智能路由/自动链（`AutoRouteManager` + 模型目录流式刷新，参考仓库 2 A4） | P2 | 4–6 人日 |
| 官方 API 供应商插件（仅限官方公开 API，使用官方 Key；需 ToS 复核） | P1 的 Provider/UI 元数据稳定后 | 每个 1–2 人日 |
| 英文界面（文案抽 key） | P2 | 1–2 人日 |
| macOS/Linux 壳（core 为纯 JVM，主要工作是壳与打包） | P3/P4 模板 | 4–8 人日 |

---

## 6. 合规与风险

### 6.1 三个仓库的许可证现状（事实 + 结论）

| 仓库 | 实际许可证状态（证据） | 对二创的含义 |
| --- | --- | --- |
| 仓库 1 `AI-Gateway` | **无 LICENSE 文件**：根目录只有 `README.md`、构建脚本和源码/资源目录；GitHub API `license: None`。`shell/setup-aigw.iss` 注释写明安装包不带 LicenseFile；`build-installer.ps1` 主动删除 `licenses`、`runtime\legal` 等声明。`core/` 来自仓库 2（`sync-core.ps1`），因此还叠加仓库 2 的使用声明。 | 无许可证 = 默认保留所有权利。**未经作者书面许可，不得复制、修改、分发仓库 1 的代码或衍生作品**。在获得许可前只能参考其架构思想/接口规格并独立实现（路径 II）。`core/` 的双重来源意味着即使仓库 1 作者授权，商用仍需处理仓库 2 的使用声明限制。 |
| 仓库 2 `Android-AI-gateway` | `LICENSE` 开头为标准 MIT（`Copyright (c) 2026 夕白`），第 25 行起附有**“使用声明（Usage Notice）”**，明确“在 MIT 之上追加限制”：仅供个人学习与研究/自用，禁止商业用途、二次分发牟利、批量账号运营、绕过上游计费/额度等；第 55–63 行定义“商业用途”包括以本项目或其衍生版本直接获取经济收益（打包售卖、付费分发、作为付费服务/产品组件），“二次分发牟利”指以本项目为卖点收费；非营利分享与个人自用允许。GitHub API 标为 `Other/NOASSERTION`。 | **不是纯 MIT**；不能标注 SPDX `MIT` 后就当作无限制使用。任何商业/收费分发需另行取得 夕白 的授权；必须保留 MIT 版权与使用声明原文。且其内置 Provider 依赖非官方登录态（README 自述“非官方客户端复用登录状态可能违反上游条款”），该风险不因代码许可而消失。 |
| 仓库 3 `dsh-our-free-model` | 根 `LICENSE`：MIT（`Copyright (c) 2026 Ebony-Vinyl`），覆盖 OFM 自写代码；`LICENSES/` 另列：AGPL-3.0-only（free-claude-code，历史供应商/本地应答来源）、GPL-3.0（opencode2api，历史免费车道请求整形来源）、Apache-2.0（rtk 参考，engine 为 BUSL-1.1）、models.dev MIT、dsh-providers-hub MIT（`vendor/channel-pack/`，含 `qoder-auth-wasm.wasm` 分发依据“未决”）、Magpie MIT + Go 依赖条款单列、sst/opencode MIT、dsh-std MIT；仓库自带预构建 `magpie-win32-x64.exe`（约 44 MB 压缩）与 `src/engine-parts/*.part`。`LICENSES/README.md` 与 `PROVENANCE.md` 自承历史版本（v2.8.5 及更早）的完整对应源码/条款随附情况仍需逐项核对。 | 根 MIT 不能推广到全部文件。二创只借鉴**无版权性的模式/接口/流程**或根 MIT 且无争议的少量代码，并保留出处；**不要**复制 `src/o2a`、`src/local-optimize.js`、`src/token-saver/compact/`、`vendor/channel-pack/`、`magpie` 二进制、`worker/` 或 `client.js`（体积与来源复杂）。若确需使用 GPL/AGPL 相关目录或渠道包，必须做单独法律评估（GPL/AGPL 传染性与 Corresponding Source 义务）。 |

### 6.2 二创前的合规动作清单

1. **取得授权（路径 I）**：联系仓库 1 作者（GitHub `Squemadylan`）与仓库 2 作者（`xibai6668`/夕白），明确：是否允许修改与分发、是否允许商业使用、是否允许闭源分发衍生版本、署名方式、授权范围（仓库 1 及其 `core` 派生部分）。把书面许可（邮件/Issue 回复）存档在 `docs/legal/`。
2. **清理仓库 1 自带的合规缺陷**：
   - 恢复并随包分发所有第三方许可证与声明：Gson（Apache-2.0）、NanoHTTPD（BSD-3-Clause，按 POM 复核）、Kotlin（Apache-2.0）、OpenJDK（GPLv2 with Classpath Exception，保留 `legal/`）、WebView2（微软条款）、Tauri/Rust crates、React 等前端依赖；**移除** `build-installer.ps1` 中删除 `licenses`/`runtime\legal` 的步骤。
   - 移除 `RequestSanitizer` 零宽字符“反审核”与 `PromptRiskRewriter`；不把上游内容审核规避作为卖点或功能。
   - 移除自动签到/积分领取/非官方登录态复用；在 README 明示“仅支持用户自有 API Key 的官方兼容接口”。
   - 删除写死的作者更新源（`AI-Gateway-updata`）与夸克网盘链接、强制更新门禁。
3. **净室要求（路径 II）**：若未获授权，参与实现的成员不得阅读/复制仓库 1 源码；以本报告 §2–§4 的接口与数据流规格为输入独立编写；保留设计文档与代码评审记录以证明独立完成。
4. **上游 ToS 复核**：即使用官方 API Key，也要遵守各上游的服务条款（转售、共享 Key、多租户、速率限制）；产品定位为“用户在本机使用自己的 Key”，不提供任何绕过计费/审核/封禁的能力。

### 6.3 不可直接复制的内容（清单）

| 来源 | 不可直接复制的内容 | 原因 |
| --- | --- | --- |
| 仓库 1 | 全部源码、`web/dist` 前端、`shell/` C# 壳、`design/`、`tools/`、`trae-login.bat`/`workbuddy-login.bat` | 无许可证；除非取得授权 |
| 仓库 1 | 内置 Provider 的登录/协议代码（`core/.../provider/{trae,codebuddy,antigravity,chatgpt,loomy,raccoon}`）、`RequestSanitizer`、`AutoCheckin`、`UpdateChecker` 硬编码源 | ToS/内容审核规避/供应链风险；即使有授权也应移除 |
| 仓库 1 | `build-installer.ps1` 的“删除许可证/声明”逻辑与 `setup-aigw.iss` 的“无 LicenseFile”做法 | 违反第三方许可的声明保留义务 |
| 仓库 2 | `app/` 的 Compose UI、Miuix/Haze 主题、Android 资源；`core/` 全部代码（商用场景） | MIT + 使用声明限制商业用途/牟利分发；需授权或替换 |
| 仓库 2 | 内置 Provider 的登录与凭据复用代码、`ARCHITECTURE.md` 中的内部端点与规避风控经验 | 非官方客户端复用登录态风险；上游条款风险 |
| 仓库 3 | `vendor/channel-pack/`（含 `qoder-auth-wasm.wasm`）、`vendor/magpie/` 二进制与 `src/engine-parts/*.part`、`vendor/ofm-native/` | 第三方许可/来源未决 + 预编译二进制不可假定可再分发 |
| 仓库 3 | `src/o2a/**`、`src/o2a.js`、`src/local-optimize.js`、`src/token-saver/compact/**`、`src/providers/registry.json` | 与 AGPL-3.0/GPL-3.0/Apache-2.0/历史来源相关；`PROVENANCE.md` 明示仍需独立核对 |
| 仓库 3 | `worker/`（Cloudflare/GitHub OAuth 服务）、`market/`、`feed/`、`server/feedback/`、`client.js`、名称/图标/README 文案/QQ 群与赞助信息 | 依赖作者自有服务与品牌；商标与文案不随代码许可授权 |
| 通用 | 任何上游服务的 Logo、商标、私钥、Cookie、API Key、`update.json` 私钥 | 不随仓库分发；不得复用 |

### 6.4 第三方依赖及许可证风险（二创目标栈）

| 依赖 | 版本（仓库现状/目标） | 许可证（需以随包 POM/声明为准） | 风险与动作 |
| --- | --- | --- | --- |
| Gson | 2.11.0（仓库 1）/ 2.15.0（仓库 2） | Apache-2.0 | 统一升级到较新版本并保留 NOTICE；仓库 1 的 2.11.0 存在已知 CVE 的可能，需跑依赖扫描 |
| NanoHTTPD | 2.3.1 | BSD-3-Clause（按 POM 复核） | 版本老、维护弱；核对安全公告，评估替换或自写 HTTP 层；保留版权声明 |
| Kotlin stdlib / Gradle 插件 | Kotlin 2.1.0 / Gradle 8.11.1 | Apache-2.0 | 构建期依赖；锁 wrapper 校验和（`distributionSha256Sum`） |
| OpenJDK（jlink 运行时） | 构建机 JDK 17/21 | GPLv2 + Classpath Exception | 随包保留 `legal/` 与 `release` 文件；不要用未经授权的 Oracle JDK 商业特性；建议用 Eclipse Temurin 等可再分发构建 |
| JNA（新增，DPAPI） | 5.x | LGPL-2.1-or-later 或 Apache-2.0（双许可，选 Apache-2.0 条款使用更简单） | 若选用需保留许可并在 NOTICE 注明；验证其 native stub 释放行为 |
| WebView2 Runtime / SDK | 系统 Runtime；Tauri 使用系统 WebView2 | 微软专有许可（可再分发条款） | 不要打包未经许可的固定版本 Runtime 文件；使用 Evergreen Bootstrapper 或 Tauri 引导；旧 C# 壳中 `shell/lib` 的预编译 DLL 来源需替换为官方 NuGet 包锁定版本 |
| Tauri 2 / Rust crates | 2.x / `Cargo.lock` | MIT/Apache-2.0（各 crate 不同） | 提交 `Cargo.lock`；运行 `cargo deny`/`cargo audit`；NSIS 下载组件做哈希固定 |
| NSIS / Inno Setup | 若用 | NSIS（zlib/libpng 类许可）/ Inno Setup 许可 | 允许商业分发但需保留其声明；以实际版本文本为准 |
| React / Vite / 前端依赖 | React 19、Vite 7（参考仓库 3 standalone） | MIT 等 | `pnpm-lock.yaml` 锁定；`pnpm audit`；避免引入来源不明的 UI 资源 |
| 假上游/测试夹具 | 自写 | 自有 | 不得把真实上游响应/账号 Cookie 写入测试夹具 |

### 6.5 上游服务条款与功能风险

- **非官方登录态与私有协议**：仓库 1 的内置 Provider 通过网页回调/设备码/短信/OAuth 回环获取并复用第三方客户端登录态，并带设备指纹（Trae `deviceId` 可重新生成/手动设置，见仓库 2 `ProviderUiActions.onRegenerateDeviceId/onSetDeviceId`）、客户端版本伪装等。这些行为违反多数上游的服务条款（账号共享、非官方客户端、反自动化），可能导致用户账号被限流、风控或封禁；二创不得包含。
- **反审核/内容过滤规避**：`RequestSanitizer` 零宽字符注入 system 消息属于规避上游内容审核（仓库 2 的 `PromptRiskRewriter` 类同）；不仅违反上游条款，也可能使部署者承担内容责任。必须删除，不应以任何“中间件”形式保留。
- **自动签到/积分/批量账号操作**：属于自动化滥用上游激励与批量账号运营；仓库 2 的使用声明也明确禁止“批量账号运营、绕过计费与额度”。
- **“免费模型”叙事**：仓库 3 的匿名免费通道、EAC 协付、账号渠道池等依赖作者与第三方服务的持续存在，二创不能假定其可用或可转授；宣传“免费无限量”可能构成误导。
- **更新与分发**：仓库 1 的强制更新门禁与作者仓库 `update.json` 意味着作者可在远端控制所有安装实例的启停；二创绝不能保留此信任链；更新必须由自己的签名清单驱动，默认仅提示不强制。

### 6.6 技术与供应链风险登记（摘要）

| 风险 | 影响 | 缓解 |
| --- | --- | --- |
| 无许可证/授权失败 | 无法合法分发 | P0 先解决；路径 II 净室或换栈；不把仓库 1 代码带入新仓 |
| 本地管理面无鉴权（仓库 1 现状） | 本机任意进程/跨站页面可改配置、导出账号 | P1 的 `UiAuth` + 同源校验 + 二次校验；默认关闭远程访问 |
| 默认 `allowNoKey=true` + CORS `*` | 浏览器网页盗用本机额度 | 默认 `allowNoKey=false`、CORS 默认不发送头；仅无 Origin 的 loopback 可免 Key |
| 主密钥明文文件 | 数据目录被复制即凭证泄露 | DPAPI + ACL；导出备份口令加密；文档明确便携模式换机限制 |
| NanoHTTPD 旧版与线程模型 | DoS/线程耗尽/已知漏洞 | 限流、有界线程池、请求体上限；评估升级/替换；压测 |
| 预编译二进制/修改版组件 | 供应链投毒 | 不引入仓库 3 预编译 `magpie`；所有二进制从官方源重建并校验哈希；SBOM |
| 梯度依赖漂移 | 供应链/构建不可复现 | Gradle wrapper checksum、`Cargo.lock`、`pnpm-lock.yaml`、依赖扫描、签名发布 |
| 杀软/企业策略误报 | 安装失败或进程被隔离 | 代码签名、稳定发布渠道、安装包与便携包均提供；不加壳/不混淆壳程序 |
| 数据损坏与迁移 | 用户丢失账号与用量 | 原子写 + 迁移前备份 `legacy-backup/` + 备份 zip 两阶段恢复 + 损坏 JSON 备份 |

---

## 7. 假设、缺口与未验证项

### 7.1 本轮明确未执行的事项

- **未执行**任何 Gradle 构建/测试（`gradlew.bat :core:test`、`:server:test`、`:desktop:installDist`、`:cli:installDist`、`:server:installDist`）。
- **未执行** `build-release.bat`、`build-web.ps1`、`build-installer.ps1`、`shell/build-shell.bat`、Inno `ISCC.exe` 或 jlink/jpackage 打包。
- **未执行**仓库 2 的 Android 构建与 `:core:test`，未运行 `.github/workflows/android-release.yml`。
- **未执行**仓库 3 的 `npm ci`、`scripts/build-standalone-ui.mjs`、`scripts/desktop-test.mjs`、`test-all.mjs`、`cargo test` 或任何 Tauri 构建；仓库 3 的运行时行为（握手、管理登录、更新器）均来自源码阅读与自带测试代码，未实测。
- **未实测** WebView2 与 `SameSite=Strict` 在 `http://127.0.0.1` 下的 Cookie 行为、`javaw.exe` 的 stdout 管道行为、DPAPI/JNA 在只读目录的行为——均列为 P1/P3 的验证项。
- **未逐行通读**：仓库 1 `web/dist/app.js`（5476 行）与 `desktop/Main.kt`（2765 行）、`shell/TitleBar.cs`/`WindowNative.cs`；仓库 2 的 30+ Compose 页面与全部 Provider 实现；仓库 3 的 `docs/`（245 个文件）、`scripts/`（345 个文件）、`vendor/channel-pack/pack.js`（大型 bundle）、`src/plugin-platform/**`、`worker/**`、`packages/local-hub/**`。这些区域中可能还有可借鉴的设计，但不影响本报告的主要结论。

### 7.2 明确记录的不一致与信息缺口

| 项 | 观察 | 处理 |
| --- | --- | --- |
| README 自报数字 | 仓库 1 README 称“916 个核心测试”、Web UI 13 页；实际 `core/src/test` 有 110 个 `.kt` 测试文件，`web/dist/index.html` 导航有 12 个 `data-page`。仓库 3 README 称“零依赖/无构建步骤”，但 `package.json` 有 peer/dev 依赖，桌面/standalone 还随包 `node.exe` 与 44 MB 压缩的 Magpie 二进制。 | 不把自报数字当已验证事实；以实际构建与测试输出为准 |
| 仓库 1 许可证 | 仓库根无 LICENSE；`build-installer.ps1` 删除声明 | 已列为 P0 门禁 |
| 仓库 1 版本号 | `build-release.bat` 用 `VER=0.7.0`，`build-installer.ps1` 用 `$VER='1.0.2'`，`EngineHost.kt:624` 的 `APP_VERSION` 为 `1.0.2`，`UpdateChecker` 远端清单版本未知 | P0/P4 建立单点版本源 |
| 仓库 1 `BackupManager` 位置 | 位于 `server/src/main/kotlin/dev/aigw/server/BackupManager.kt`（不是 `desktop/`）；`BackupCodec.kt` 同目录；测试仅在 `server/src/test`（1 个文件） | 已按实际路径引用 |
| 仓库 3 `LICENSES/` 是否随包 | `LICENSES/README.md` 自承该目录不在 `package.json.files` 中，完整 GPL/AGPL 文本附在根 `LICENSE`，Apache-2.0 文本在 `vendor/magpie/NOTICE.md` | 二创不依赖仓库 3 的这些文本作为合规依据；若使用相关组件需独立核对 |
| 仓库 3 `worker/`、`vendor/ofm-native/` | 仅列出文件与 `vendor/magpie/engine.json` 等入口，未分析 Cloudflare Worker 脚本与 native bundle 内容 | 不纳入二创；列为未读区域 |
| 仓库 1 `/ui` 的跨站可利用性 | 确认无会话/Origin 校验；是否能被浏览器跨站页面直接利用取决于 NanoHTTPD 对 `Content-Type` 解析的宽松程度（未实测） | 无论是否可利用都按高危修复（P1） |
| 仓库 1 依赖许可证精确文本 | 仓库未附带依赖许可证文件；NanoHTTPD 的 BSD-3-Clause 等按公开信息判断，未从本地构建产物核对 POM | P0 用 `gradle dependencies` + 实际 jar 内 POM/NOTICE 复核，并生成清单 |

### 7.3 假设清单（用于估算与设计）

1. **人员与工期**：1 名全栈工程师（Kotlin/TS 熟练，Rust 仅使用/修改模板），每周 5 个工作日；工期不含等待授权、法务、设计与外部评审时间；P0–P5 合计 30–49 人日。
2. **平台**：Windows 10 1903+ / Windows 11 x64，系统具备或允许安装 WebView2 Runtime；目标机器为普通用户权限（按用户安装）；无 ARM64 目标。
3. **构建机**：JDK 17 或 21、Gradle wrapper 8.11.1（仓库自带）、Node 24（前端构建）、Rust MSVC 工具链（Tauri）、Inno Setup 6（仅方案 B 需要）、NSIS（Tauri 首次构建自动获取）；可联网下载依赖或有内部镜像。
4. **授权路径**：若 P0 判定路径 II（无授权），则不能复用仓库 1 源码，P1–P5 的重写工作量按 1.6–2.0 倍估算，或改用方案 C；报告中的接口/数据结构仍适用。
5. **上游形态**：MVP 目标上游均为 OpenAI 兼容的 `GET /v1/models` 与 `POST /v1/chat/completions`（含 SSE）；兼容 Anthropic 原生协议的上游需通过其 OpenAI 兼容端点接入，原生 `/v1/messages` 入站在 P6。
6. **体积**：裁剪 JRE 约 40–55 MB、安装包 55–70 MB 为估算，需 P4 实测；`java.desktop` 是否可移除以 `jdeps` 为准。
7. **数据兼容**：默认不自动接管 `%APPDATA%\AIGateway\data`；迁移作为显式用户动作；`secure/` 加密格式与仓库 1 保持兼容（仅主密钥外层从裸文件升级为 DPAPI 包裹）。

### 7.4 下一条可复现命令（未执行，供 P0 直接使用）

```powershell
# 仓库 1 基线（在 D:\工作\网关\_research\repos\AI-Gateway 下；未执行）
.\gradlew.bat :core:test :server:test --console=plain
.\build-release.bat
powershell -NoProfile -ExecutionPolicy Bypass -File .\build-web.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\build-installer.ps1

# 仓库 2 基线（未执行）
cd D:\工作\网关\_research\repos\Android-AI-gateway
.\gradlew.bat :core:test --console=plain

# 仓库 3 文档给出的验证命令（未执行；见 PACKAGING.md「验证」）
cd D:\工作\网关\_research\repos\dsh-our-free-model
node scripts/build-standalone-ui.mjs --check
node scripts/desktop-test.mjs
cargo test --manifest-path packages/desktop/src-tauri/Cargo.toml

# 许可证快速盘点（已核对的事实来源命令，可重复执行）
cd D:\工作\网关\_research\repos
Get-ChildItem AI-Gateway -File | Where-Object { $_.Name -match 'LICEN[CS]E' }
Get-ChildItem Android-AI-gateway, dsh-our-free-model -Recurse -Depth 2 -File -Include 'LICENSE*','NOTICE*' | Select-Object FullName

# 二创基线冒烟（交付后）
curl.exe -s http://127.0.0.1:8790/healthz
curl.exe -s -H "Authorization: Bearer <CLIENT_KEY>" http://127.0.0.1:8790/v1/models
curl.exe -s -N -H "Authorization: Bearer <CLIENT_KEY>" -H "Content-Type: application/json" `
  -d '{"model":"auto","stream":true,"messages":[{"role":"user","content":"ping"}]}' `
  http://127.0.0.1:8790/v1/chat/completions
curl.exe -s -i http://127.0.0.1:8792/ui/state   # 期望 401（无会话）
```

---

## 附录 A · 主要引用文件索引（便于复核）

**仓库 1 `AI-Gateway`**
- `README.md:1-58`（产品定位、端口、包体、数据目录）
- `settings.gradle.kts:16-22`、`core/build.gradle.kts:18-24`、`server/build.gradle.kts:19-39`、`desktop/build.gradle.kts:17-28`、`cli/build.gradle.kts`
- `server/src/main/kotlin/dev/aigw/server/Main.kt:37-145,176-194,239-269,296-339,357-387,389-396,405-429`
- `server/.../InstanceScope.kt:12-31,114-154`；`server/.../EngineHost.kt:31-60,127-129,624`
- `server/.../UiApiServer.kt`、`server/.../UiRoutes.kt:25-31,43-203`、`server/.../BackupManager.kt`、`server/.../UpdateChecker.kt:21-35`
- `core/.../provider/Provider.kt:6-224`、`ProviderRegistry.kt:9-30`、`ProviderBootstrap.kt:18-76`、`custom/CustomProvider.kt:40-71,151-172,380-381,531-532`
- `core/.../gateway/GatewayEngine.kt:181-346,720-778,832-846,1907-1997,2069-2090,2152+`
- `core/.../gateway/GatewayHttpServer.kt:65-102,108-143,368-1012,1993-2004,2019-2022,2034-2076`
- `core/.../gateway/GatewaySettings.kt:11-50,68-75,90-108`、`OpenAiApi.kt:8-67`、`GatewayErrorMapping.kt:15-68`、`RoutingGroups.kt`、`ClientKeys.kt`
- `core/.../usage/CallLogStore.kt`、`core/.../store/BatchedKeyValueStore.kt`
- `desktop/.../EncryptedKeyValueStore.kt:193-231`、`desktop/.../Startup.kt:9-53`、`desktop/.../Main.kt:2477-2529`、`desktop/.../AutoRouteManager.kt`、`desktop/.../SelfCheck.kt`
- `shell/Program.cs:95,106-127,216-248`、`shell/ShellArgs.cs`、`shell/ServerLauncher.cs:62`、`shell/ShellWindow.cs:174-191,237-265`、`shell/setup-aigw.iss:10-57,59-114`、`shell/build-shell.bat`
- `build-release.bat`、`build-web.ps1`、`build-web.bat`、`build-installer.ps1`、`sync-core.ps1:32-60`、`upstream.ref`
- `web/dist/index.html`、`web/dist/app.js:2,2073,4301,5382-5414`

**仓库 2 `Android-AI-gateway`**
- `LICENSE:1,3,25-63`、`README.md`（模块、数据存储、端点、许可）、`ARCHITECTURE.md:125-195,200-245`
- `app/build.gradle.kts`、`core/build.gradle.kts`、`settings.gradle.kts`、`.github/workflows/android-release.yml`
- `app/.../AiGatewayApp.kt:24-127`、`app/.../data/{EncryptedKeyValueStore,KeepAlive,CrashReporter,LanAddresses}.kt`
- `app/.../service/GatewayService.kt`、`app/.../ui/AppViewModel.kt:284-388,546-624`、`app/.../ui/MainActivity.kt:131,142,666-680`、`app/.../ui/ApiSettingsScreen.kt:32-210`
- `app/.../ui/providers/ProviderUi.kt`、`ProviderUiRegistry.kt`

**仓库 3 `dsh-our-free-model`**
- `LICENSE`、`LICENSES/README.md`、`LICENSES/PROVENANCE.md`、`PACKAGING.md`、`package.json`、`cordis.patch.yml`
- `catalog/{dsh-plugin.json,integrity.json,provenance.json}`、`feed/manifest.json`、`market/index.json`
- `index.js:87,105,107,152,180,609-666,1679-1686,2086,3208`
- `src/adapter.js:1-25,41-56`、`src/forward.js:48,103-136,294-440,440-643,704-811`、`src/store.js:25-31,185-260`
- `adapter/kernel.js`、`docs/architecture.md:1-52,110-128`
- `packages/standalone/{cli.mjs,service.mjs:42,48-123,133-146,606-625,management.mjs:250-330,502-590,1120-1128}`
- `packages/desktop/{package.json,src-tauri/tauri.conf.json,src-tauri/Cargo.toml,src-tauri/src/{service.rs:21-37,66-123,270-375; lib.rs:68,102,164,222,276-335; update.rs:25-221}}`
- `scripts/prepare-desktop.mjs:58-91`、`vendor/magpie/{engine.json,NOTICE.md}`、`vendor/dsh-std/{REVISION,LICENSE}`

---

*报告完。*



