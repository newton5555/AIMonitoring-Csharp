# STELLAR 0.0.3

## What changed

- Orbital Atlas supports up to four active provider slots, slower idle motion, focus transitions and a right-side data panel.
- The 5-hour and weekly reset tracks are separated by a fixed angle. Moving markers show elapsed time. Read the remaining percentages on the star labels.
- Provider-specific diagnostics distinguish Qoder, Antigravity and Claude failures. Stale quota observations are not presented as fresh values.
- Qoder reports Credits separately from Tokens. The focus card shows time to plan expiry only when a valid current CLI snapshot supplies it. The subscription clock is demo-only until reliable period start and end times are available.

## Install or upgrade

1. For live data on Windows x64, install both [.NET 10 Desktop Runtime and ASP.NET Core Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). Download `STELLAR-0.0.3-Windows-x64.zip` and extract the entire folder.
2. If upgrading, exit the previous tray app first. If startup at sign-in is enabled, turn it off before moving the folder and enable it again from the new tray. Keep your existing `%LOCALAPPDATA%\AIMonitoring` directory.
3. Run `Start-STELLAR.cmd`. Use the tray connection settings to pair the wallpaper if prompted. The Host listens on loopback only. Provider clients may contact their own services.
4. For the exact 0.0.3 wallpaper, import the extracted `Wallpaper/index.html` in Wallpaper Engine. The separate `STELLAR-0.0.3-Workshop.zip` contains only the wallpaper. It runs a labeled demo without the Host. Steam Workshop updates are separate.

Compare the SHA-256 hash of each ZIP with its entry in `SHA256SUMS.txt`. GitHub’s automatic source archives are for developers.

## Quota availability

Open **Agent 监控设置** in the Windows tray. Local usage and subscription quotas update independently.

- **Codex** keeps the existing local app-server integration.
- **Claude Code** can be signed in while quota is unavailable. Use **诊断** to check the status line. After installing or repairing the capture script, restart Claude Code. The client must report `rate_limits` during normal use. Existing custom status lines are preserved.
- **Antigravity** supports manual queries and optional three-minute polling with the standard AGY CLI installation (1.5.22+). Polling defaults to off. If verification is required, run `agy usage`, follow Google’s instructions, then retry manually in the tray.
- **Qoder** monitors one edition at a time. Select Global or CN and save. If the standalone CLI is unavailable, open the matching desktop app’s usage panel to refresh its data. Desktop observations expire after ten minutes. Incomplete local usage remains unknown.

## 中文说明

### 更新内容

- 星图支持四个槽位、聚焦过渡和右侧数据面板。内轨显示 5 小时周期，外轨显示周周期。光点表示时间进度，标签分别显示今日用量与剩余额度。
- 托盘新增账号诊断与额度查询。保留 Codex 本地服务查询，Claude、AGY 和 Qoder 分别显示等待上报、验证要求和快照过期等状态。
- Qoder 分开展示套餐、附加和可用组织积分。仅在同版 CLI 返回有效的当前套餐到期日时显示剩余天数。月订阅轨道仅用于演示。

### 安装与升级

1. Windows x64 请安装 [.NET 10 Desktop Runtime 和 ASP.NET Core Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)，下载并完整解压 `STELLAR-0.0.3-Windows-x64.zip`。可用 `SHA256SUMS.txt` 核对 ZIP 校验值。
2. 升级前先退出旧托盘。启用了开机启动的用户请在移动目录前关闭该选项，启动新版后重新启用。保留 `%LOCALAPPDATA%\AIMonitoring` 内的配置和历史记录。
3. 运行 `Start-STELLAR.cmd`，需要配对时从托盘连接设置获取配对码。Host 仅监听本机回环地址，官方客户端可能访问各自的服务。
4. 要使用本版壁纸，可在 Wallpaper Engine 编辑器中导入解压后的 `Wallpaper/index.html`。只需要壁纸时下载 `STELLAR-0.0.3-Workshop.zip`。未启动 Host 时可体验带标记的演示。Steam 创意工坊单独更新。

### 从托盘打开「Agent 监控设置」

- **Claude** 已登录仍无额度时，点「诊断」。安装或修复脚本后重启 Claude Code，等待正常会话上报 `rate_limits`。已有自定义状态栏会保留。
- **AGY** 默认手动查询。标准目录安装的 1.5.22 及以上版本可选每三分钟自动查询。若提示账号验证，在终端运行 `agy usage`，按 Google 提示完成验证后手动查询一次。
- **Qoder** 选择国内版或国际版并保存，同一时间监控一个版本。未安装独立 CLI 时可打开对应桌面端的「我的用量」刷新。桌面快照十分钟后过期，本机积分采集不完整时不会显示为零。
