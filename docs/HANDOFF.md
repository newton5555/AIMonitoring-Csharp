# STELLAR → Work/Codex 交接与 Wallpaper Engine 发行门槛

> **当前版本为 0.0.3。** 参阅[安装与升级说明](RELEASE-0.0.3.md)、[当前进度](CURRENT_STATUS.md)和[发布流程](RELEASING.md)。[壁纸设置与 CEF 排查](WALLPAPER_UI_HANDOFF.md)保留历史复测证据。GitHub 发布与 Steam 创意工坊更新分别执行。

> **2026-12-02 更新入口：** 当前进度与实测证据见 [CURRENT_STATUS.md](CURRENT_STATUS.md)，已确认决策见 [DECISIONS.md](DECISIONS.md)。本文件保留 2026-12-01 历史交接；如与更新文档冲突，以后者为准。当前优先 FDD 文件夹发布，不再以安装器为前置。



> 交接日期：2026-12-01。仓库：`F:\Projects\AIMonitoring-Csharp` / `https://github.com/newton5555/AIMonitoring-Csharp`。本次交接基线为 `main` 的 `ece1e551c32e51e0dc4bee7bbfad707ca4fe4a79`；以下“已验证”只指此前记录或该基线的现状，不代表创意工坊发行验收。

## 目标与边界

把 `wallpaper/stellar` 的 **STELLAR Web Wallpaper** 作为 **Steam Wallpaper Engine 创意工坊壁纸**发布。Windows 本机 Host 负责读取本地数据并在 loopback 提供已授权的网页；创意工坊包只含可分发的壁纸资源。此目标不需要独立 Steam 应用、Steam Direct、WPF、WebView2 或 Electron。Work/Codex 接管后按下列门槛推进；正式公开发布前须取得用户批准，本交接不授权上传。

## 当前事实与证据

- `wallpaper/stellar/project.json` 已存在，`type: web`、`file: index.html`，含三个 Agent 槽位和视觉属性；它是待验证的工程配置，不能当作已成功导入或已发布的证据。
- `wallpaper/stellar/connection.js` 只在 `http://127.0.0.1:18765` 且路径以 `/wallpaper/` 开头时连接；请求 `/wallpaper/telemetry`，使用同源会话、无凭据缓存和 `X-Stellar-Client`。直接导入或打开 `index.html` 仅能离线展示。实际 Wallpaper Engine CEF 的导航、cookie/授权、嵌入浏览器上下文与重连行为尚未验证。
- Service 固定监听 `127.0.0.1:18765`；`/wallpaper/setup` 建立受限 HttpOnly 会话。前端文件、浏览器存储与 URL 不保存 API key；主 API 仍用 Bearer。无任意 CORS、远端监听或未经授权的写接口。见 [壁纸说明](../wallpaper/stellar/README.md) 和 [P8 服务说明](p8-service.md)。
- 本次接管时记录的既有回归基线是 **137 个 C# 测试、20 个 JS 测试**；本交接提交是文档变更，不将这些数字冒充本次重新执行的测试结果。较早阶段的验证范围见 [acceptance](acceptance.md)、[architecture](architecture.md) 和 [P8](p8-service.md)；旧文档中的阶段性“待验”不自动代表当前代码仍缺功能。
- AGY / Gemini 当前默认通过官方 CLI 只读 `agy --print /usage --output-format json`，每 **180 秒**刷新，仅取 `gemini-5h` 与 `gemini-weekly` 池；可选 Statusline、Island 最近缓存作为备用，不能与有效 CLI 结果拼接。AGY session 状态尚未接入。此前 AGY **1.5.20** headless `/usage` 实测 **0 turn、0 token**；当次样本周余量 **74.9095%**、5h 余量 **100%**，仅用于说明观测能力，绝不是实时值、默认值或发行截图数据。
- 另一台 Windows 电脑上的新版完整流程未验收。Claude 曾有部分文件扫描失败，真实订阅额度联调仍未完成；无数据、过期或失败应显示未知，不能显示伪造的零值。5h 余量从 0 到 100 时的视觉状态差异仍需优化。上述项目均不能据“已有代码”直接宣称通过。
- 本地 token 消耗、订阅配额与账号归属是不同数据域；AGY 当前 CLI 配额未绑定账号历史。本地七日星尘与订阅周额度也不是同一指标。保留 V7 GLSL 视觉与三槽配置，不把新视觉方案当成发行前置重写。

## 执行顺序与逐项验收

### P0 — 真实 Wallpaper Engine 最小 PoC（发行阻塞）

内嵌浏览器从本地项目跳转时发送 `Sec-Fetch-Site: cross-site`、`Sec-Fetch-Mode: navigate`、`Sec-Fetch-Dest: document`。Host 对壁纸和配对 HTML 的顶层跳转作了限定放行，并内联两页的样式。两页已在编辑器中渲染。跨站请求遥测和配对接口仍返回 403，同源未配对遥测返回 401。配对页改为手输 Windows Host 启动窗口显示的 8 位一次性码，有效期两分钟，最多试错五次。已有的普通浏览器自动配对继续使用独立的启动码。8 位码的编辑器内实测和授权后的重连仍待验证。

实机记录（Windows，Wallpaper Engine 2.8.42，基线 `775d314`）：导入网页项目后，最小 HTML 与最小 WebGL2 清屏均通过，预览报告 `file:` 协议和 `file://` origin。STELLAR 带外链 CSS 时显示 “Aw, Snap!”，移除渲染脚本或给样式表换名仍复现。将原样式内联后，实际生成的候选入口在编辑器中显示三个星体并持续动画。用 `tools/Build-StellarWorkshop.ps1 -OutputDirectory <新目录>` 生成此本地联调候选，导入其中的 `index.html`。此验证覆盖编辑器离线预览，Host 授权、断线与重连仍待验证。

1. 在已安装的 Wallpaper Engine 编辑器中导入当前 `project.json`，记录其实际加载 URL/origin、CEF 网络与 cookie 行为；先用本机浏览器完成 `/wallpaper/setup` 配对，再验证 WE 自身是否有独立会话。不得仅凭普通浏览器成功推断 WE 成功。
2. 在真实 WE 环境中验证：可加载壁纸；授权后获取真实 `/wallpaper/telemetry`；关闭/重开 WE、重启 Host 后仍可恢复；无 Host 或授权失效时正确显示离线/未知；没有密钥进入工程文件、URL、日志或创意工坊包。
3. 根据实测选择并记录接入方案：若 WE 可安全导航到 Host 同源页，明确导入工程如何进入该页；若不能，先设计并验证受限本机配对/桥接方案。不得用 wildcard CORS、关认证、裸露密钥或直接从文件源跨域读取来绕过。PoC 证据包括 WE 版本、Windows 版本、步骤、截图/录屏、网络结果与失败复现；账号与密钥需脱敏。
4. **通过条件**：真实 WE CEF 内从冷启动到授权、实时数据、断线、重连均可重复，且安全边界不变；方案写入后续文档。未通过不得进入发布打包。

### P1 — 可安装的本机 Host

- 建议产出 Windows x64 自包含 Host，并通过 GitHub Releases 提供带版本号、校验值与清晰安装/更新步骤的工件；用户自行下载运行，不在壁纸中自动下载或执行 EXE。
- 验收单实例、端口占用、首次配对、正常退出、WE/Host 启动顺序、异常退出后恢复、配置与数据库迁移；可选开机启动必须显式选择并可撤销。新电脑验收需覆盖无开发工具环境，不将开发机的 CLI、账号或路径打进包。
- 不复制、导出或记录 Codex/Claude/AGY 凭据。服务继续限于 loopback 和受限配对。

### P2 — 视觉与性能

- 保留 V7 GLSL 主视觉、三个槽位和纯艺术模式。区分 **5h 用尽/休眠** 与 **周额度耗尽/坍缩** 的状态、文案和动画；修正 5h 0/100 状态视觉差异，避免把未知当成耗尽或满额。
- 在真实 WE 上检查 1080p/4K、多屏、窗口焦点与暂停/恢复，记录帧率、CPU/GPU/内存、交互响应和长时间运行；提供可调画质/FPS 默认值。阈值在实测后确定，不能把短时浏览器烟测当作 4K 多屏验收。
- 对 Codex、Claude、Gemini/AGY 的新鲜、过期、缺失、失败与恢复状态逐一核对，特别复查另一台电脑和 Claude 失败文件。

### P3 — 创意工坊交付

- 从 allowlist 打包 `wallpaper/stellar` 必需的静态资源、`project.json` 与预览资源；审查包内无本机路径、数据库、日志、账号信息、密钥、测试夹具、Host EXE 或自动执行下载脚本。核查根许可证及第三方字体/图片/代码许可。
- 准备预览图/视频、中英双语说明、安装 Host 与配对说明、离线模式和隐私说明；描述清楚壁纸依赖本机 Host，不承诺尚未验证的额度或会话能力。
- 先在私密/非公开范围按干净安装、配对、升级、卸载、断网、重启、双屏流程测试并修复；核对实际上传包与 allowlist 一致。**公开发布须再次获得用户明确批准**。

## 开发机启动与回归

在仓库根目录使用 PowerShell 7；以下命令不包含个人密钥。首次可直接启动自动配置模式，按生成的本机浏览器配对流程操作；若已有本机配置，使用第二条。不要提交 `monitoring.local.json`、数据库或 API key。

```powershell
dotnet run --project .\src\AIMonitoring.Service
dotnet run --project .\src\AIMonitoring.Service -- --auto "$PWD\monitoring.local.json"
```

在本机浏览器打开 `http://127.0.0.1:18765/wallpaper/setup` 完成配对，再打开 `http://127.0.0.1:18765/wallpaper/` 验证在线展示。直接打开 `wallpaper/stellar/index.html` 只能检查离线视觉，不能替代 P0。额外的 Claude Statusline 安装是可选、需在目标电脑明确执行的步骤；AGY 1.5.20 的默认额度读取不依赖安装该脚本。

```powershell
dotnet test .\AIMonitoring.slnx -c Release
node --test .\wallpaper\stellar\telemetry-adapter.test.cjs
git diff --check
```

回归记录应同时写明提交号、实际通过数量、目标机环境、失败/延迟文件数、WE 内连接与配对结果；不要只写“通过”。测试通过不替代真实账号额度、WE CEF 与多屏验收。

## 交接后的首个工作项

先完成 P0 的真实 WE 最小 PoC，并把“实际 origin/授权是否可用、采用的连接方案、复现步骤、剩余阻塞”提交为可审查证据。随后按 P1→P2→P3 推进。本文为交接与建议，不改写此前阶段性验收结论，也不构成公开发布授权。
