# STELLAR 星图候选验收记录

2026-12-27，基线 `4683dfd`。本轮改动限于 Web 壁纸、离线演示和测试。没有修改 Host、鉴权、采集来源、原生属性或已发布文件。

## 画面与含义

- Codex 用旋臂和暗尘带，Claude 用放射状气壳，Antigravity 用双翼，Qoder 用中空的青绿色星云。轮廓跟随提供商。位置与远近跟随可见槽位的顺序，空槽不占位置。
- 轨道只表示有重置时间的周期。内轨为 5 小时，外轨为周，两轨平面相差 14°。光点沿周期推进，标签给出剩余比例。无重置时间时隐藏相应轨道。Qoder 的星云没有周期光点，演示也只展示积分及其用量。
- 点击星团或名称进入详情，其余星团缩小并可直接点击切换。收起、空白处点击或 Esc 回到总览。聚焦时背景变暗，环境流动减慢。动作速度按时间累积，活动状态变化不会把之前的时间按新速度重算。

## 离线复测

在仓库根目录运行。需要预装 Microsoft Edge 和 Node 可解析的 Playwright，本机使用 Playwright 1.64.0。依赖可在仓库外安装，并通过 `NODE_PATH` 指向相应的 `node_modules`。每次打包使用新目录。

```powershell
$run = Join-Path 'artifacts' ('visual-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$pkg = Join-Path $run 'workshop'
./tools/Build-StellarWorkshop.ps1 -OutputDirectory $pkg
node tools/Preview-Stellar.cjs $pkg (Join-Path $run 'captures')
node --test wallpaper/stellar/*.test.cjs
dotnet test tests/AIMonitoring.Tests -c Release --no-restore
```

脚本读取打包目录的 `index.html`，在全新离线上下文拦截本机探测并返回无效尺寸的 SVG，其他 HTTP(S) 请求一律阻止并报错。预览图使用带标注的离线示例。最后独立注入两组协议帧检查单周期、零值和 Qoder 两个版别，不截取模拟在线画面。若要比较旧版，用另行从基线生成的 Workshop 文件夹运行同一个脚本，末尾加 `baseline` 跳过新版专属断言。输出文件夹内包含 PNG 和 `report.json`。

## 实测范围

Edge 159.0.4402.78，Intel Iris Xe，ANGLE D3D11。高画质、四槽、设备缩放 1。每组预热 1.75 秒，采样 8 秒，记录 WebGL 向默认帧缓冲提交最终合成的时间。两次运行顺序为旧版、新版。各组均采到 241 帧。

| 视口 | 旧版 FPS | 新版 FPS | 旧版 P95 帧间隔 | 新版 P95 帧间隔 |
| --- | ---: | ---: | ---: | ---: |
| 1366 × 768 | 30.00 | 30.00 | 34.3 ms | 34.0 ms |
| 1920 × 1080 | 30.00 | 30.00 | 34.2 ms | 33.8 ms |

短时提交频率基本持平。数据不代表显示器实际呈现帧率或 GPU 占用。另检查了 390 × 700、0 至 4 个槽位、面板停靠、低额与未知、聚焦与切换、暂停恢复和减少动态效果。未接入真实账户，未在运行中的 Wallpaper Engine CEF、4K、多屏或长时间场景验收。
