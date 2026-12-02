# P0 交接：托盘控制壁纸设置卡片与 CEF 崩溃

## 修复候选验证

- 控件隔离复测使用同一套引擎卡片，分别单独恢复原生下拉框、滑块、复选框。原生 `select` 单独显示即可复现白屏。原生滑块和复选框分别显示正常，最终版同时保留两者，并用普通按钮绘制槽位菜单。最终版已在引擎窗口点选 Antigravity、调整缩放和关闭监控摘要，渲染继续运行。日志未给出 CEF 内部故障栈。
- 后续实测发现，直接显示含浏览器原生表单控件的完整卡片会再次触发引擎白屏。现共用一套设置卡布局，Wallpaper Engine 用普通按钮替换原生下拉框、滑块和复选框。引擎弹出窗口已验证完整卡片展开、滚动、缩放和槽位切换，画面持续渲染。
- 普通浏览器和 Wallpaper Engine 读取同一个已授权的内存显隐状态。浏览器仅在状态变化时应用，保留本地显隐操作和独立视觉偏好。
- 左上角的 Wallpaper Engine 设置卡显示后台状态和配对入口。星体槽位、画质和交互由 Wallpaper Engine 原生属性调整；普通浏览器的左上角卡保留完整预览控件。
- 实际引擎弹出运行窗口已验证展开、关闭，画面持续渲染。普通浏览器已跨同一服务开关验证展开、关闭。真实桌面点击链路和原完整卡片的崩溃根因仍待确认。
- 本地便携包位于 `artifacts/STELLAR-0.1.0-alpha.2-win-x64-fdd-left-settings`，包含校验文件。

> 2026-12-02，Lemon-PC，D:\Projects\AIMonitoring-Csharp。用户要求先交接问题，不继续修改实现。本页是当前优先排查入口；覆盖 ADR-014 中尚未验收的实现结论。

## 1. 用户需求与当前问题

- WinForms 托盘提供「显示壁纸设置／隐藏壁纸设置」，控制的是 Web 前端已有的设置抽屉（`#drawer`），不是监控摘要、品牌图标、星体详情或整个壁纸。
- 显隐为临时运行时状态，默认隐藏，服务重启恢复隐藏；不写配置文件、不持久化显隐，不因操作而改变 WE 原生属性、授权或采集设置。
- 用户报告：在真实 Wallpaper Engine 桌面点击入口后出现白屏 Aw, Snap!，错误码 `Crashpad_NotConnectedToHandler`。重启以及切到另一壁纸再切回来仍能复现。之前版本没有在 WE 中打开卡片的入口，不能证明旧卡片渲染正常。
- 用户另报告：普通浏览器前端也不受 WinForms 控制。这个现象与当前代码中的显式排除逻辑一致，不是已证明的网络故障。下一位应按同一控制入口覆盖已连接的普通浏览器和 WE 两类前端的方向处理；若需保留浏览器独立本地打开方式，需定义冲突优先级，不能再以“浏览器独立配置”作为排除显隐控制的理由。
- 永久视觉设置归 WE 原生属性；浏览器独立视觉偏好可保留，但必须与临时卡片显隐分离。此前实现将 WE 卡片内调整视作临时预览，关闭恢复原生值，是否全部符合用户期待仍需实机验证。

## 2. 已存在的代码链路

| 层 | 文件/接口 | 当前行为 |
|---|---|---|
| Tray | src/AIMonitoring.Tray/Program.cs：ToggleSettingsPanelAsync、RefreshSettingsPanelAsync；TrayPopupForm.cs：SetSettingsPanelState | Native Bearer POST toggle，GET 刷新状态，动态显示菜单文字；约 3 秒刷新 |
| Host | src/AIMonitoring.Service/WallpaperRuntimeUiState.cs | 线程安全内存 bool，默认 false，不持久化 |
| Host | Program.cs：GET /api/v1/wallpaper/settings-panel；POST /api/v1/wallpaper/settings-panel/toggle | 由主 API Bearer 中间件保护；拒绝 Origin 和查询字符串 |
| Host | WallpaperEndpoint.cs：GET /wallpaper/ui-state | 同源、X-Stellar-Client: 1、有效壁纸会话或已有免配对授权；返回 JSON bool；只读 |
| Web | wallpaper/stellar/connection.js：pollPanel（约第 79 行） | 1.2 秒轮询；`if (!managed()) ... return` 排除普通浏览器；禁用连接/失败时关闭 native drawer |
| Web | wallpaper/stellar/renderer.js：managedWallpaper、STELLAR_BRIDGE.applySettingsPanel（约第 210 行）、setDrawer（约第 1048 行） | 仅 file:、#we=1 或 WE 属性回调识别为 managed；`if (managedWallpaper)` 再次排除普通浏览器；展开捕获 baseline，关闭恢复 |
| Web | index.html、style.css | #drawer 含三个 select、range、分段按钮、复选框、滚动区等；原生 CSS display:none / .open display:flex |
| WE | wallpaper/stellar/workshop-entry.html、tools/Build-StellarWorkshop.ps1 | 诊断期间新增轻量跳转入口，源码收集属性后以 URL fragment 进入 hosted page；正式发行入口仍未验收 |

浏览器普通地址 http://127.0.0.1:18765/wallpaper/ 或 #preview 不带 #we=1、也没有 WE 属性回调，因上述两处守卫不轮询/不应用远程控制。#we=1 是诊断入口，不能要求普通浏览器伪装成 WE，也不能为修复显隐而改变其持久视觉设置规则。现有 connection.test.cjs 测试明确断言 browser preview does not follow native UI state，该旧预期需要随新需求更新。

## 3. 现场证据与临时处理

- 2026-12-02 11:13:54、11:25:46、11:28:58（开发机日志时间）在 WE bin/debug.log 出现 crashpad_client_win.cc:867 not connected；这是崩溃报告器错误，未提供导致崩溃的 JS/CEF/GPU 堆栈，不足以确定根因。
- 后台和托盘进程在排查时仍运行，服务数据正常。11:29 附近 GET /api/v1/wallpaper/settings-panel 返回 true。最后一次操作已将其置为 false，hosted page HTTP 200。是否恢复实际桌面画面尚无用户确认。
- 第一轮将完整文件 HTML 改成带属性收集的轻量跳转入口，用户确认重启、切换壁纸仍失败；不能认为文件源初始化 WebGL 已被证明是根因。
- 第二轮只改 WE 已安装项目 index.html 为最简跳转 http://127.0.0.1:18765/wallpaper/#we=1，同时关闭内存开关。该临时入口不传初始属性，不能当作最终方案，也与源码 workshop-entry.html 不一致。后续必须验证原生属性回调在跳转后是否仍有效。
- 真实项目目录：D:\Program Files (x86)\Steam\steamapps\common\wallpaper_engine\projects\myprojects\index。
- 当前运行包（最近核查）：artifacts/STELLAR-0.1.0-alpha.2-win-x64-fdd-settings-panel；当时 Tray PID 24528、Service PID 18500。该包创建早于两次入口 hotfix，不能用旧包中的 Wallpaper 覆盖现场而不检查。
- 诊断资源：artifacts/STELLAR-workshop-cef-hotfix；原项目完整备份 artifacts/we-project-backup-20261202-110806；两次入口备份 artifacts/we-entry-pre-hotfix-20261202-111651.html、artifacts/we-entry-before-second-isolation.html。
- 上一可用监控候选 artifacts/STELLAR-0.1.0-alpha.2-win-x64-fdd-connection-fix；其 WE 卡片展开未验证，仅可作为基础渲染对照。
- 日志位置：WE bin/debug.log、bin/wallpaperuilog.txt；Host %LOCALAPPDATA%\AIMonitoring\logs\host.log。不要记录 API key、配对码、账号或原始会话数据。
- 已执行 C# 140/140、JS 25/25、真实 HTTP GET/POST 开关 true/false、未授权 401、非法查询/跨域 403、只读路径 POST 405、telemetry 200。上述测试早于入口 hotfix，且不覆盖真实 CEF DOM/GPU 或浏览器控制。不要把它们当作问题修复证据。

## 4. 后续 P0 排查建议（未执行）

1. 保持当前鉴权、Host 内存开关、已有图标和 14 项中文原生属性。首先记录普通浏览器与 WE 的实际 URL、页面版本、WebGL context 状态、drawer class、ui-state HTTP 返回以及真实事件序列。先确认开关关闭时壁纸能否渲染，再在同一次加载中切换，避免同时改变多个变量。
2. 把远程显隐订阅与 managedWallpaper（视觉配置归属）解耦。普通浏览器和 WE 都可读同一个已授权 ui-state；对于浏览器本地按钮，明确其与远程状态的优先级（例如远程状态变更时应用，不在每次相同轮询强制覆盖）。保持失败/断线关闭、重启隐藏且不保存显隐。不要把 Bearer 放进浏览器或扩大 CORS。
3. 在普通浏览器完成开关端到端验证。再在 WE 逐项测试：空的简单文字卡片 → CSS 布局与滚动 → slider → checkbox/button → select 下拉及其原生弹出层 → 完整卡片。先用简单不透明容器，无 GPU 特效、滤镜、额外动画，逐个恢复。分别记录打开与关闭是否崩溃、是否发生 WebGL context lost、是否有额外 resize、输入焦点及实际 shader/画布表现。上述控件均为待验证假设，不能预先认定根因。
4. 验证原生属性回调在 hosted navigation 后仍生效；测试 FPS、三个槽位、画质、显示开关、临时预览恢复、关闭连接停止读取、断线重连。不依赖固定延时猜测回调完成。若入口方案需改，单独记录对照及安全影响。
5. 回归覆盖：浏览器与 WE 均跟随托盘开关；重复切换、多个实例、后台重启复位、无授权拒绝、无持久化显隐、普通浏览器视觉偏好不被 WE 覆盖；增加真实 DOM 浏览器自动化和实际 WE 实机验收，更新旧 JS 测试预期。
6. 修复验证后再统一源码、Workshop 包、FDD 包及实际安装项目；使用新工件目录并记录哈希和回退方式。用户手动验收通过后才提交/推送或申请发布。

## 5. 当前 Git 状态

main 本地最后提交 cb181c4（feat: add STELLAR tray companion and portable wallpaper release），领先 origin/main 1；设置显隐、中文化、预览图、测试及 CEF hotfix 仍为工作区未提交修改。不要 reset/checkout 覆盖。此次仅写交接文档，不改源码、不替换运行进程、不提交或发布。
