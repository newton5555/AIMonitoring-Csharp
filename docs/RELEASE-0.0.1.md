# STELLAR 0.0.1

STELLAR 首次发布。它是一款 Wallpaper Engine 动态壁纸，可在桌面展示 Codex、Claude Code 和 Antigravity 的本机用量与订阅额度。

## 本版内容

- 三个可独立配置的 Agent 槽位，支持悬停反馈、点击详情和 4K 面板缩放。
- 未启动本机 Host 时，星云随明确标记的示例数据实时渲染。启动 Host 并完成授权后，壁纸自动显示真实监控数据。
- Windows 托盘管理本机后台和壁纸授权，也可以展开左上角的设置卡。工坊预览使用实际壁纸录制的循环动图。

## 下载和使用

- **只用壁纸**：解压 `STELLAR-0.0.1-Workshop.zip`，再通过 Wallpaper Engine 编辑器导入其中的 `index.html`。创意工坊订阅入口将在工坊版上线后提供。
- **开启实时监控**：Windows x64 用户安装 **.NET 10 Desktop Runtime** 和 **ASP.NET Core Runtime 10** 的 x64 版本。完整解压 `STELLAR-0.0.1-Windows-x64.zip`，运行 `Start-STELLAR.cmd`。若尚未订阅壁纸，也可以导入便携包内的 `Wallpaper/index.html`。[Microsoft .NET 10 下载](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
- 首次配对时，在 Wallpaper Engine 的壁纸属性中启用「显示 | 后台连接状态」。在托盘打开「连接设置」并选择「获取配对码」，再从壁纸左上角打开本机配对页，输入一次性配对码。授权后可从托盘打开或收起壁纸设置。

## 数据说明

Host 监听本机 `127.0.0.1:18765`。监控配置、日志和授权状态保存在当前用户的 `%LOCALAPPDATA%\AIMonitoring`。订阅额度取决于当前电脑上已安装的 Agent、登录状态和可用数据源，缺失项显示「未知」。Claude Code 的订阅额度需要已配置的 Statusline 数据源。

发布附件的 SHA-256 校验值见 `SHA256SUMS.txt`。
