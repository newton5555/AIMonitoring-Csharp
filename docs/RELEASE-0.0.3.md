# STELLAR 0.0.3

## What changed

- Orbital Atlas supports up to four active provider slots, slower idle motion, focus transitions and a right-side data panel.
- The 5-hour and weekly reset tracks are separated by a fixed angle. Their markers show elapsed time in each reset window, not remaining quota.
- Provider-specific diagnostics distinguish Qoder, Antigravity and Claude failures. Stale quota observations are not presented as fresh values.
- Qoder reports Credits separately from Tokens. The focus card shows time to plan expiry only when a valid current CLI snapshot supplies it. The subscription clock is demo-only until reliable period start and end times are available.

## Install

Download and extract the complete `STELLAR-0.0.3-Windows-x64.zip` folder. Install the Windows x64 .NET 10 Desktop Runtime and ASP.NET Core Runtime, then run `Start-STELLAR.cmd`. Use the tray menu to open the live wallpaper or complete local pairing. The Host keeps telemetry on loopback and does not need to run for the demo.

`STELLAR-0.0.3-Workshop.zip` contains the standalone Wallpaper Engine project. Extract it to a separate folder and import its `project.json` or `index.html` in the editor. It does not contain the Windows Host. Use `SHA256SUMS.txt` to verify both downloads.

## 中文说明

- 星盘改版：四个可选槽位、慢速待机动效、聚焦过渡和右侧数据板。
- 5 小时与周重置轨保持夹角，光点表示重置周期的时间进度，不是额度百分比。
- Qoder 积分与 Token 分开。可信的 CLI 套餐到期日可显示剩余时间；没有真实起止日期时，月轨仅用于演示。
- Windows 包解压后运行 `Start-STELLAR.cmd`，需安装 .NET 10 Desktop Runtime 和 ASP.NET Core Runtime。壁纸离线可演示，实时数据需要本机 Host 和配对。
