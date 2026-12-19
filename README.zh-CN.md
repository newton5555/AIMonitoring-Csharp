# STELLAR · AI 用量星图

[English](README.md) · [简体中文](README.zh-CN.md)

**让 AI 工具的本机活动与可用额度，成为桌面上的动态星图。** STELLAR 是一款 Wallpaper Engine 动态壁纸，可展示 Codex、Claude Code、Antigravity 和 Qoder 的本地活动与可用额度。

![STELLAR 桌面动态预览](wallpaper/stellar/preview.gif)

*6 秒桌面动态预览，960 × 540；为保护本机数据，公开画面已遮挡用量面板。*

- **动态壁纸：**[订阅 Steam 创意工坊](https://steamcommunity.com/sharedfiles/filedetails/?id=3849464598)
- **Windows Host 与后续更新：**[下载最新版 STELLAR](https://github.com/newton5555/AIMonitoring-Csharp/releases/latest) · [安装与版本说明](docs/RELEASE-0.0.3.md)

创意工坊提供动态壁纸；GitHub 项目提供可选的 Windows Host、安装说明、版本更新和源代码。先订阅壁纸，再从 GitHub 下载 Host，即可让两者在本机连接；只订阅壁纸也能直接体验带明确标记的动态演示。

## 快速开始

1. 在 [Steam 创意工坊订阅 STELLAR](https://steamcommunity.com/sharedfiles/filedetails/?id=3849464598)，并在 Wallpaper Engine 中应用。
2. 如需显示实时本机数据，从 [GitHub 最新版本页](https://github.com/newton5555/AIMonitoring-Csharp/releases/latest)下载并解压 Windows Host。
3. 按[安装与版本说明](docs/RELEASE-0.0.3.md)安装所需的 .NET 10 Desktop Runtime 与 ASP.NET Core Runtime，然后运行 `Start-STELLAR.cmd`。
4. 按 Host 的本机配对提示连接壁纸。服务仅监听 `127.0.0.1` 回环地址。

Host 未运行时，壁纸仍会播放带“离线演示”标记的示例画面。实时额度取决于本机已安装并支持的数据来源；缺失、过期或读取失败的数据会显示为未知。Antigravity 保留的历史额度会标明采集时间，不会伪装成实时额度。

## 0.0.3 监控设置

打开托盘的「Agent 监控设置」，可以诊断 Claude Code 状态栏、查询 AGY 额度，或选择 Qoder 国内版和国际版。AGY 自动查询默认关闭。本机用量与订阅额度独立采集，具体排查方法见[升级与使用说明](docs/RELEASE-0.0.3.md)。

要直接体验本版星图，请导入 Windows 包里的 `Wallpaper/index.html` 或独立壁纸包里的 `index.html`。Steam 创意工坊单独更新。

## 为什么同时有创意工坊和 GitHub？

- **Steam 创意工坊**负责订阅、安装和接收 STELLAR 壁纸更新。
- **GitHub**提供可选 Windows Host、版本下载、安装文档和完整源代码。
- 两者通过本机回环连接；Host 不会把提供商凭据打进壁纸包，也不会将其发送到 STELLAR 的远端服务。

新上传或更新的 Web 壁纸可能在 Steam 反垃圾审核期间暂时被隐藏并标记为不兼容。这种临时状态本身不表示项目包已损坏；请等待审核完成，不要删除后重复上传。详见 [Wallpaper Engine 官方说明](https://help.wallpaperengine.io/en/interface/exclude.html)。

## 支持与隐私

0.0.3 更新星团布局、轨道与详情面板，改进 Antigravity、Claude 和 Qoder 的状态与额度提示。没有可靠数据时显示未知，不把历史值当实时值。详见[版本说明](docs/RELEASE-0.0.3.md)和 [Qoder 监控文档](docs/QODER_MONITORING.md)。

STELLAR 是独立社区项目，未获 Codex、Claude Code、Antigravity、Qoder 或 Steam 背书。相关名称与商标归各自权利人所有，仅用于说明支持的集成。

## 仓库还包含什么？

本仓库还提供与 UI 无关的 .NET SDK 和本地运行时，用于采集与查询 AI 活动、Token 消耗和订阅额度数据。可从[架构与路线图](docs/architecture.md)开始了解。

```sh
dotnet test AIMonitoring.slnx -c Release
dotnet run --project src/AIMonitoring.Cli -- watch
```

命令行工具支持用户主动启用的 Codex 与 Claude Code 本地会话监控、持久化消耗记录和 Codex 额度监控。AgentIsland-Csharp 是下游使用者，不是本项目的依赖。
