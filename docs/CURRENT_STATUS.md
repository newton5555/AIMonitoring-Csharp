# STELLAR 当前开发进度

## 2026-12-31 · 0.0.4 本地候选

[安装说明](RELEASE-0.0.4.md) · [统一构建](RELEASING.md)。分支 `fix/backend-quota-freshness`，基线 `b19bc81`。未合并、未发布。

- 本机 Windows x64，隔离临时数据库和合成配置。沿用本机已启用的本地壁纸访问选项，未更改授权设置。本轮未复验首次手输配对。
- Wallpaper Engine 2.9.0.50 的候选版支持本机加密推送。隐藏独立预览已确认真实数据回执，测试使用模拟选择配置和独立窗口路由。实际订阅与多屏路由待验。手动“从 URL 打开”已收到候选 Host 的首个授权遥测响应。原桌面选择已恢复。
- Lively 2.2.1.0 使用解压到临时图库目录的 ZIP，通过 setwp 应用。WebView2 请求匹配标记、首页、脚本、状态和连续遥测，诊断时返回 200。重启 Host 后恢复，最终包复测收到匹配标记及授权遥测。原布局已恢复。内置截图两次超时，未验收视觉细节、拖放导入或所有属性交互。
- 三个 ZIP 校验通过。分别修改两份测试副本的 renderer.js，均被拒绝。Release 测试 215 项，JS 测试 90 项。本地构建不代表远端 Actions 已执行。

## 候选分支 · 近 15 天本机用量

在动画候选 `ed63f90` 上增加按需展开的逐日用量。见[交互、数据边界和本机验收](STELLAR-RECENT-USAGE-PLAN.zh-CN.md)。尚未合并或发布。

## 2026-12-19 · STELLAR 0.0.3

- [安装与升级](RELEASE-0.0.3.md)涵盖 Windows x64 便携包、单独的 Wallpaper Engine 工程和托盘操作。[发布流程](RELEASING.md)以 GitHub 标签和附件校验为准。
- 已合并四槽星图、分离的 5h 与周轨道、用量与额度分行显示及 Qoder 套餐到期提示。[近 15 天用量面板](STELLAR-RECENT-USAGE-PLAN.zh-CN.md)留待后续版本。
- [后台实测记录](BACKEND-ACCOUNT-PLAN.zh-CN.md)涵盖 Codex、Claude、AGY 与 Qoder。上次 Windows 回归通过 203 项 .NET 测试和 77 项 JS 测试。Claude 真实额度、AGY 账号验证后的自动刷新、Qoder 国内版真实账号和 Wallpaper Engine 长时间运行仍待验证。
- 本次发布目标是 GitHub Release。Steam 条目需单独授权更新。

## 2026-12-03：0.0.2 发布候选

- Qoder Global 与 CN 已合入 GitHub `main`（`231126e`）。本地工作区中的 AGY 最近有效额度快照归档、过期后历史展示及相关测试纳入 0.0.2 候选，避免历史值驱动实时能量状态。
- 用户确认：当前私有 Workshop 项目订阅后在 Wallpaper Engine 中可用，视为实际使用验证；0.0.2 宣传可介绍已实测能力。
- 0.0.2 候选包含 GitHub 首页 GIF 与订阅/下载入口、发布说明、Workshop 元数据及双向引导。Workshop 预览使用录制动态预览；工坊简介指向 GitHub v0.0.2 Release。
- 本轮验证：C# 186/186、壁纸 JS 42/42、Git 差异检查通过；Windows x64 ZIP 与 Workshop ZIP 已本地生成并检查清单。此处不代表已推送或公开发布。
- GitHub `v0.0.2` Release 已公开，Windows 与 Workshop ZIP、SHA256SUMS 均已上传；GitHub Actions 全矩阵与发布打包通过。
- 2026-12-03 Wallpaper Engine 编辑器已成功更新私有 Workshop 条目 `3849464598`：保留私有可见性与原属性，提交 0.0.2 资源和双语说明，并由 Steam 确认上传成功。动态 `preview.gif` 随壁纸包更新；编辑器发布表单的缩略图导入仅接受静态图片，保留原星图缩略图。
- 条目上传后 Steam 显示“隐藏/不兼容”。Wallpaper Engine 官方说明此状态是反垃圾审核队列提示；该条目为 Web 壁纸，开发者表示 Web 壁纸都会先进行可疑代码检查。等待自动审核通过，不删除或重复上传；[官方排查说明](https://help.wallpaperengine.io/en/interface/exclude.html)。

## 2026-12-03 AGY 额度回归

- 主分支 `ef730bc` 关闭了 Host 的 Antigravity CLI 自动查询，避免后台拉起登录。Token 用量仍从本地记录读取。
- 初次排查时，Host 只发现 AgentIsland 缓存，其最后一份额度快照是 2026-09-06，已超过 10 分钟有效期。运行中的 AGY 本地额度接口返回 HTTP 401。
- 本机已安装 AGY 状态栏采集并备份原配置，采集脚本已用隔离测试数据验证两种额度窗口。Antigravity 详情底部提供手动刷新，连通检测通过后运行一次 `/usage`，网页和壁纸从 Host 遥测读取同一个查询结果。失败后等待用户再次点击。新版已部署到本机，真实账号查询和断网行为仍待实机验证。

> 记录日期：2026-12-02。设备 Lemon-PC；工作目录 `D:\Projects\AIMonitoring-Csharp`。
> Git 基线：`main` / `775d314`（docs: hand off STELLAR Wallpaper Engine release）。本记录覆盖该基线上的未提交工作区；不是 GitHub 已发布版本。架构决策见 [DECISIONS.md](DECISIONS.md)。

## 0.0.1 首发候选

- 发布附件放在 `artifacts/STELLAR-0.0.1-release/`，含两个 ZIP 和 `SHA256SUMS.txt`。[发布与安装说明](RELEASE-0.0.1.md)可用于 GitHub Release。
- 复现构建：`./tools/Build-StellarRelease.ps1 -Portable -OutputDirectory ./artifacts/STELLAR-0.0.1-release`。输出目录须尚未存在。GitHub 标签使用 `v0.0.1`。
- 已核对两个 ZIP 的 SHA-256、便携包逐文件校验值、Host/Tray 二进制版本、工坊资源清单和动态预览。解包后的 Host 已通过临时配置初始化检查。
- 本机实测覆盖引擎窗口的演示到真实数据切换和自绘槽位菜单。另一台 Windows 上的首次配对、真实桌面长时间运行以及双屏行为尚待验证。
- 本机托盘和 Host 已从 0.0.1 便携包切换到 `artifacts/_runtime/STELLAR-0.0.1-Windows-x64/`。验证三条 Agent 遥测和设置接口后，旧联调归档与旧运行目录均移入回收站。

## 已实现

- C# 核心与 Agent 采集层保持独立；STELLAR Web Wallpaper 使用现有 GLSL/WebGL2 渲染、三个 Agent 槽位和离线艺术模式。
- 工作坊候选支持本地 Host 探测、同源页面导航、状态显示；Host 提供 loopback HTTP、受限配对及遥测。外部 CSS 导致 WE 2.8.42 预览崩溃的既有实测已通过样式内联绕开。仅证明候选编辑器预览，不代表完整发行验收。
- 新增 Windows 专用 `src/AIMonitoring.Tray`：.NET 10 WinForms NotifyIcon、无常驻窗口、单实例、子进程监督、状态检查、重启监控、一次性配对码、打开日志目录、可撤销的 HKCU Run 登录启动、退出时关闭子进程。
- 托盘通过 stdin EOF 请求 Service 优雅退出，超时后终止所属子进程；Service 支持 `--background --stop-on-stdin-close`。新增受 Bearer 保护的 POST `/api/v1/wallpaper/pairing-code`，拒绝带 Origin 或查询字符串的请求及免配对模式；配对码不写入托盘日志。
- 日志保存在 `%LOCALAPPDATA%\AIMonitoring\logs`，当前文件限制约 2 MiB，启动时轮换一份 previous。
- 新增 `tools/Build-StellarPortable.ps1`，框架依赖 win-x64 文件夹发布；Host、Tray、Wallpaper、启动 CMD、README、LICENSE、SHA256 清单。旧自包含/Inno Setup 路径保留，不作为当前优先交付。
- CI 增加 Windows Tray 编译步骤，未实际运行远端 CI；跨平台核心解决方案保持原结构。artifacts/ 已加入 .gitignore。
- `assets/icons/` 已存在 stellar、stellar-online、stellar-starting、stellar-offline、stellar-error 的 PNG 和 ICO 文件；已嵌入新版 EXE 与 NotifyIcon，见本文末尾 UI 更新记录。
- 检查更新目前只是打开 GitHub Releases；刷新数据目前通过重启监控，不是独立实时刷新接口。

## 已验证及证据边界

| 验证项 | 结果 |
| --- | --- |
| C# Release 回归 | 138/138，通过（托盘初版开发时） |
| JS telemetry adapter | 20/20，通过（同上） |
| Tray Release 编译 | 0 warning / 0 error |
| 最终 FDD Host/Tray publish | 成功，runtimeconfig 确认引用 .NET 10 / ASP.NET Core / Windows Desktop |
| Git diff --check | 通过；有 LF/CRLF 转换提示 |
| 本机启动 | 旧 stellar-hud PID 31900 停止；新 Tray PID 16788、Service PID 28004；127.0.0.1:18765 presence.svg HTTP 200 |
| 本次落盘前再次检查 | 未发现 Tray/Service 进程，18765 无监听；停止原因未知，不能宣称持续运行稳定 |
| 图标 | 5 组 PNG/ICO 存在并已集成；未验收实际小尺寸显示 |

测试数量为之前实际执行的结果，不冒充本次落盘重新执行。最后的监督模式日志调整发生在回归测试之后，已随 FDD publish 编译，但尚待完整回归与专项验收。未验证安装器、干净机器、托盘交互、真实额度或 WE 完整联调。没有提交、推送、上传 Workshop 或 GitHub Release。

## 本地候选产物

`artifacts/STELLAR-0.1.0-alpha.2-win-x64-fdd/`（39 文件，3,392,783 bytes，约 3.39 MB）

- `Start-STELLAR.cmd` 或 `Tray/AIMonitoring.Tray.exe`：入口。
- `Host/AIMonitoring.Service.exe`：由 Tray 启动，勿同时启动旧 Service。
- `Wallpaper/index.html`：导入 Wallpaper Engine 的静态候选。
- 依赖 .NET 10 Desktop Runtime x64 + ASP.NET Core Runtime x64；本机已有 10.0.15。
- 便携式指无需安装器，不代表数据随目录移动；数据、日志、授权状态仍使用当前 Windows 用户的 LocalAppData。发布脚本不改变已有免配对或开机启动设置。
- 构建后不自动启动、不上传。

```powershell
.\tools\Build-StellarPortable.ps1 -OutputDirectory .\artifacts\STELLAR-next
```

输出必须为新目录；替换/移动前退出 Tray，若启用了登录启动应先关闭，移动后再开启。

## 下一步（按优先级）

1. P0：排查本次复查进程已退出的原因；验证托盘启动、持续运行、单实例、重启、退出、端口占用时不误认其他 Host；确认应用日志不记录配对码或秘密。
2. P0：为受保护配对码接口、监督生命周期与授权模式补专项测试；验证在已有免配对标记下的明确提示和可撤销授权；不要默认放宽认证。
3. P0：在实际 Wallpaper Engine 中完整验证首次配对、cookie 持久化、真实遥测、Host/WE 任意启动顺序、断线与重连、属性同步。不得用 HTTP 200 presence 代替。
4. P0：真实 Codex / Claude / AGY 额度与账号绑定验证；未知和过期不伪装为 0；订阅额度规则变化仅以官方及实测证据更新。
5. P1：验收五组已接入图标的状态切换、深浅色、高 DPI、小尺寸显示及资源释放；保留已有艺术视觉。
6. P1：验证 4K、多屏、性能、登录启动可撤销、便携更新与干净 Windows 机器；提供明确的运行时安装提示。后续再讨论安装器、自动更新或打包优化。
7. P2：制作 Workshop 预览和中英说明，检查许可/隐私及静态资源 allowlist，私密测试通过后再申请用户明确公开发布授权。

既有历史交接及更细验收见 [HANDOFF.md](HANDOFF.md)、[acceptance.md](acceptance.md)、[architecture.md](architecture.md)；本页的日期更晚，冲突时以本页实际记录及 DECISIONS 为准。


## 2026-12-02：托盘 UI 与图标接入

- 已接入用户提供的五组 ICO：每组包含 16、20、24、32、48、64、128、256px；主图标嵌入 EXE，四个状态图标作为托盘程序集嵌入资源。无需发布素材目录。
- Tray 新增 StellarUi.cs：自定义深浅色菜单渲染，跟随 Windows 应用主题，高对比度时回退系统渲染；简洁中文文案与八位配对码对话框。状态图标区分启动、在线、离线、异常。
- 最新本地候选：artifacts/STELLAR-0.1.0-alpha.2-win-x64-fdd-ui/（39 文件，3,944,207 bytes）。保留旧候选。
- 本轮重新验证：Tray Release 0 warning / 0 error，FDD Host/Tray publish 成功，C# 138/138，JS 20/20，git diff --check 通过。
- 实际启动：Tray PID 36564，Service PID 17620，presence.svg HTTP 200。没有验证菜单截图、深浅色及高 DPI 实机显示、长期运行、真实额度及 WE 端到端授权。仍需完成上述 P0 验收。


## 2026-12-02：自定义托盘弹出面板

- 用户确认采用原型图中的品牌标题、状态、三组操作、深浅色卡片布局；NotifyIcon 点击后显示无边框 TrayPopupForm，替代 ContextMenuStrip 主交互。仍为纯 WinForms，不增加 UI 框架依赖。
- 基础尺寸 300x356，圆角、悬浮、键盘导航、ESC/失焦隐藏、按显示器工作区定位和 PerMonitorV2 DPI 缩放。原有命令、配对窗口及状态图标保留；开机启动勾选与实际注册表状态一致。
- 最新本地候选：artifacts/STELLAR-0.1.0-alpha.2-win-x64-fdd-popup/（39 文件，3,953,423 bytes）。Tray Release 0 警告/0 错误，Host/Tray FDD publish 成功，C# 138/138、JS 20/20、git diff --check 通过。
- 已用实际 WinForms 控件 DrawToBitmap 生成浅色绘制预览（artifacts/popup-preview-check/popup.png，300x356，状态和开机启动勾选使用测试样例，不是实际用户配置）。编译时遇到 WFO1000，已通过明确运行时属性不参与设计器序列化解决。
- 已切换运行：新 Tray PID 25496、Service PID 27736，presence.svg HTTP 200；旧 Service 随父进程关闭 stdin 后退出。未执行真实托盘鼠标/键盘全流程、深色和高 DPI 多屏实机验收，也未验证真实额度、长期运行及 WE 端到端连接。未修改用户主题、授权或开机启动设置；未提交或上传。

## 2026-12-02：连接设置 Bug 修复

- 根因：已有 allow-local-wallpaper 标记时 Service 按设计拒绝生成配对码；旧 Tray 未读取连接模式，错误显示无法配对。
- 托盘菜单改为连接设置；自动连接时不请求配对码，安全配对模式才允许获取配对码。设置变更需主动保存，开启免配对需确认；不修改现有模式或放宽服务权限。切换后由 Service 下一次请求读取标记，无需重启。
- 新增 ConnectionSettingsDialog.cs 与临时目录专项检查：默认安全模式、显式自动连接、幂等、恢复安全模式、两个模式的按钮状态、离线禁用配对等 11 项通过；检查使用隔离临时目录，不改变用户配置。WinForms 实际控件绘制预览已检查。
- 最新本地候选 artifacts/STELLAR-0.1.0-alpha.2-win-x64-fdd-connection-fix/；Tray Release 0 警告/0 错误，FDD 发布成功，diff check 通过。已切换运行，Tray PID 30744、Service PID 26616，presence 和免配对 telemetry 均 HTTP 200；原免配对标记保留。提交前完整回归已补跑：C# 138/138、JS 20/20、Tray Release 0 警告/0 错误。真实安全配对与用户点击验收仍待完成；未公开发布。

## 2026-12-02：删除纯艺术模式与属性中文化

用户确认取消纯艺术模式，删除原生属性、H 快捷键、恢复按钮、CSS 及渲染状态。保留独立摘要、详情和品牌图标显示开关。Wallpaper Engine 的剩余属性统一中文并按用途排序，属性 ID 与已有数值保持不变。JS 20/20、语法检查及 diff check 通过；FDD 候选 artifacts/STELLAR-0.1.0-alpha.2-win-x64-fdd-no-pure-art/ 已生成。尚未切换正在运行的后台、未执行 WE 实机验证；浏览器与 WE 配置隔离及项目预览图更新仍待完成。

## 2026-12-02：托盘临时壁纸设置与本地 WE 项目更新

- ADR-014：托盘新增「显示壁纸设置／隐藏壁纸设置」，服务单例内存状态默认 false，重启恢复隐藏，不写配置文件或浏览器存储。Bearer 原生接口负责切换；壁纸仅同源、已授权、带 X-Stellar-Client 的 GET 读取。服务断线、关闭连接或未授权时抽屉关闭。所有已连接 WE 实例共享临时开关。
- Wallpaper Engine 属性是持久视觉配置的来源；临时抽屉中的修改仅预览，关闭时恢复原生属性与原视角。浏览器预览保留独立本地视觉参数，不控制 WE。文件入口连接本地后台时保留原生上下文及安全的视觉属性片段，不携带凭据。
- 原生属性 14 项中文化、取消纯艺术模式；项目预览采用现有恒星品牌图标制作 512x512 preview.jpg，项目元数据及 Workshop 打包包含预览。
- 测试：C# 140/140、JS 25/25（5 个连接逻辑测试）、托盘 Release 编译 0 警告/0 错误、FDD 发布及 diff check 通过。HTTP 实测开关默认关闭、开、关、原生鉴权 401、非法查询及跨域 403、壁纸只读路径拒绝 POST 405、遥测 200；原免配对状态保留。
- 最新本地发布：artifacts/STELLAR-0.1.0-alpha.2-win-x64-fdd-settings-panel/；已启动 Tray PID 37592、Service PID 19884。临时开关测试结束恢复 false。
- 已更新现有 Wallpaper Engine 本地项目 D:\Program Files (x86)\Steam\steamapps\common\wallpaper_engine\projects\myprojects\index，保留项目身份和 12 项兼容属性值，静态资源 SHA256 与发布包一致。原目录备份 artifacts/we-project-backup-20261202-110806。未改变其他壁纸、未发布 Workshop。WE 实际 CEF 属性回调、抽屉互动和重载行为待用户手动验收。
- 目前源码尚未提交本轮修改；上一次本地提交 cb181c4 尚未推送。

## 2026-12-02：设置卡片控制 P0 阻塞（用户要求先交接）

用户实测 WE 打开卡片后 CEF 崩溃，重启/切换壁纸仍失败；旧版本无可用入口，不能断言旧卡片正常。普通浏览器不跟随 WinForms 是当前两处 managedWallpaper 守卫的预期代码行为，与最新用户反馈不符。两次入口隔离未确认修复；实际安装入口临时使用最简 #we=1 跳转，内存开关已恢复 false，Host HTTP 200，不代表桌面恢复。详见 [WALLPAPER_UI_HANDOFF.md](WALLPAPER_UI_HANDOFF.md)。该问题为 P0，当前暂停源码修改，不提交/发布。
