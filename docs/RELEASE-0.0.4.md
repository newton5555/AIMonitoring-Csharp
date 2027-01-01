# STELLAR 0.0.4

Windows Host、Wallpaper Engine 工程和 Lively 工程使用同一版本。下载后对照 `SHA256SUMS.txt` 校验所需 ZIP。两个壁纸包都能独立演示，演示数据不代表实际额度。

## 实时监控

1. 安装 Windows x64 的 [.NET 10 Desktop Runtime 和 ASP.NET Core Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)。升级时先退出旧托盘，保留本机数据目录。若使用开机启动，迁移之前先关闭，迁移后按需重新开启。
2. 完整解压 `STELLAR-0.0.4-Windows-x64.zip`，运行 `Start-STELLAR.cmd`。如提示配对，在托盘连接设置中获取配对码。Host 只监听本机回环地址。
3. **Wallpaper Engine 2.9** 应用本包工程，并在壁纸和托盘中允许本机自动连接。Host 识别到匹配的工程后会推送加密数据。严格配对模式或识别失败时，在“打开壁纸”中选择“从 URL 打开”，填入 `http://127.0.0.1:18765/wallpaper/#we=1`。保存为本地壁纸。请先启动 Host，如果先打开了空白页，在 Host 就绪后重新应用该 URL。此模式直接使用 Host 页面，工坊工程属性不会自动迁移。
4. **Lively** 在桌面版中导入 `STELLAR-0.0.4-Lively.zip`，应用壁纸并开启自动连接。若停留在离线演示，检查 Host 与壁纸版本相同，在 Host 启动后重新应用。

## 离线工程

解压 `STELLAR-0.0.4-Workshop.zip`，通过 Wallpaper Engine 导入 `index.html`。Windows 便携包里的 `Wallpaper` 目录也含该工程。[Wallpaper Engine 2.9 更新说明](https://store.steampowered.com/news/app/431960/view/686398872497422522)明确禁止工坊网页跳转。本机推送不依赖网页跳转。停推约一分钟后恢复演示。

额度窗口重置、Qoder 日志异常恢复和 AGY 取消处理已改进。Claude 需要有效的 Statusline 额度上报，AGY 可能要求先完成账号验证。
