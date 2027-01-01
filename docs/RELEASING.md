# STELLAR 版本与发布流程

## 准备版本

1. 在 `Directory.Build.props` 更新 `Version`，采用 `主版本.次版本.修订版本`。Host、托盘和发布包从这里读取版本。创意工坊 `project.json` 的数字 `version` 属于 Wallpaper Engine 工程元数据。
2. 创建 `docs/RELEASE-<版本>.md`，记录本版变更、安装或升级步骤和已知限制。首发示例见 [0.0.1 发布说明](RELEASE-0.0.1.md)。
3. 将源码和版本说明提交到 `main`，等待 [GitHub Actions](https://github.com/newton5555/AIMonitoring-Csharp/actions) 上的 CI 和打包任务通过。

## GitHub Release

向已验收的提交推送与版本号完全一致的 `v<版本>` 标签。标签运行会在 Windows、Ubuntu 和 macOS 上完成 .NET SDK 10 和 11 的测试矩阵，并运行壁纸 JavaScript 测试。全部通过后，Windows 任务生成便携 ZIP、创意工坊 ZIP、Lively ZIP 和 `SHA256SUMS.txt`。

打包任务的 Actions 附件名为 `stellar-release`。`main` 推送产生同样的附件供验收。标签运行会创建 GitHub Release 草稿，上传并校验四个附件，然后公开发布。CI 或校验失败时修复后重新运行失败任务。已公开的同名 Release 会被保留，后续修复使用新版本和新标签。

本地复现构建时使用一个尚未存在的输出目录。

```powershell
./tools/Build-StellarRelease.ps1 -Portable -OutputDirectory ./artifacts/stellar-release
```

发布后核对 Release 标签对应的 Git 提交，以及页面上三个 ZIP 的 SHA-256 校验值。首个 [v0.0.1](https://github.com/newton5555/AIMonitoring-Csharp/releases/tag/v0.0.1) 早于本自动发布流程，由本地构建并上传。

## 双平台验收

使用 PowerShell 7 和 .NET 10。两个工程从 `tools/StellarWallpaperAssets.ps1` 读取同一份资源清单。构建时逐文件校验原始资源、带版本的入口与清单、工坊内联样式和 Host 内嵌资源。Lively ZIP 根目录必须有 `LivelyInfo.json`。本地构建不会触发远端发布。

先在两端检查离线状态，再使用配套 Host 验证连接。新包先探测原有 7×3 标记，再请求同一版本的静态标记。版本不同或第二次探测失败时继续离线并重试。旧包仍可使用原有标记。URL 直连由 Host 提供全部资源，不依赖本地工程版本。

## Steam 创意工坊

解压工坊 ZIP，在 Wallpaper Engine 编辑器里打开 `index.html`，使用随包的 `preview.gif`。[Wallpaper Engine 2.9](https://store.steampowered.com/news/app/431960/view/686398872497422522) 禁止工坊页面重定向。验证自动连接时需检查选中工程的资源一致性、真实数据回执、停推一分钟恢复演示和重连。独立预览无法验证工坊订阅路径与显示器路由。严格配对另用“从 URL 打开”加载 `http://127.0.0.1:18765/wallpaper/#we=1`，验证连接和配对。上传和公开条目均需用户明确批准。

新建或更新 Web 壁纸后，Steam 可能暂时隐藏条目并标记为“不兼容”，等待反垃圾审核通过即可。这并不单独说明包已损坏；不要为清除标记而删除并重新上传。参见 [Wallpaper Engine 官方排查说明](https://help.wallpaperengine.io/en/interface/exclude.html)。
