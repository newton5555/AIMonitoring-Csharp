# STELLAR 近 15 天本机用量

候选分支 `ui/stellar-recent-usage-20261228` 从动画提交 `ed63f90` 建立。功能仅涉及壁纸前端，未合入主线，未更新 0.0.3 或创意工坊。

## 怎么看

连接本机 Host 并收到有效遥测后，点选星团，在观测数据中展开「近 15 天用量」。默认读今天，日期旁标明「截至目前」。合计只包括已知天数。悬停可预读，移开回到固定日期。点击柱子、下方左右按钮或用方向键逐日切换，Home 和 End 跳到首尾。第一次 Escape 收起图表，再按退出聚焦。标题旁的「收起」直接退出聚焦。

- 每天等宽，高度相对这 15 天的最大值线性缩放。正数最少显示 3 像素。白色短线表示已知的 0，空心短框表示未知。15 天全部未知时合计也为未知。
- Codex、Claude Code、Antigravity 统计本机记录的 Token。Codex 今天可能取账号摘要，星体、详情和跟随数据面板会标明「账号」。图表仍只读本机历史，因此两处读数可能不同。
- Qoder 按国内版或国际版显示本机计费积分，排除非计费积分。图表不计入其他版别，不与 Token 相加，也不推算订阅额度。历史和今日详情保留收到的小数，星图缩略标签维持短格式。
- 宽屏沿用聚焦详情列。窗口宽度不超过 900px 或高度不超过 710px 时，入口提前到标题下，展开后暂时收起额度明细，点「返回详情」恢复。320×640 合成场景下原始明细仍有 41px 纵向滚动，入口与展开后的图表均可直接操作。

## 数据与失效规则

1. 仅 Host 同源页注册读取器。用户展开或主动重试才 GET `/wallpaper/consumption/recent/{provider}`，只接受 codex、claude、antigravity、qoder。保留同源会话和 `X-Stellar-Client: 1`，不缓存、不重定向、不带查询参数，不启动新轮询。离线演示和手动设置隐藏入口。
2. 以有效遥测的 `timeZoneId` 和 `localDate` 为准。只对日期标签做 UTC 日历加减，避免浏览器时区、DST、跨年影响。要求升序连续 15 行、末日与 Host 对齐。缺行、重复、单位不符或非法数值拒收整份响应；某天数值为 null 时单独标未知。跨日后等待下一份有效遥测。若其他同区统计已跨日，Qoder 旧日扫描不会继续展示。
3. Qoder 要求遥测显式给出 global 或 cn，完整的 creditUsage 与之匹配，并逐行校验 edition 和 totalCredits。其余来源只接受 totalTokens。合计按解析后的十进制数位求和，避免逐日舍入和浮点累加误差。服务返回 JSON 数字，超出浏览器数字精度的原始 decimal 无法保证无损。Token 拒绝非安全整数。
4. 请求与当前聚焦、日期、时区、版别绑定。切换、收起、隐藏、暂停、失联、手动模式或遥测失效时取消并清空，过期响应无法回写。恢复后重新展开。正常遥测与每秒更新保留原有柱节点、选中日和滚动位置。5 秒超时，快照展示满 5 分钟后提示主动重读。历史没有独立 asOf 或逐日覆盖率，合计代表已记录值。
5. 401 提示重新授权，403 提示本机校验失败，404 提示来源未启用或后台不支持，429 等待 3 秒后可手动重试，503 表示暂不可用。图表失败不清除仍有效的当前额度，也不触发 AGY 刷新。

## 本机验收

使用 Edge 159.0.4402.78、Intel Iris Xe、WebGL2。Playwright 在导航前禁用网络、禁用 Service Worker 并拦截 HTTP 请求，从新打包目录提供页面与资源，按 Host 的 CSP 和同源路径模拟遥测和历史。日期用中国时区日历，浏览器设为洛杉矶。下表中的路径相对本地 `artifacts/recent-verify/`，产物不进入发行包。

| 证据 | 核验结果 |
| --- | --- |
| `interactive/index.html` | 可直接打开的四槽合成预览，默认国内版，地址末加 #global 再刷新可看国际版。预览副本替换了整个连接脚本，不探测本机服务 |
| `codex-closed.png`、`codex.png` | 1366×768，展开前历史请求为 0。展开后跨年读数、账号与本机区分、悬停恢复、键盘和两级 Escape 均通过 |
| `global.png`、`cn.png`、`narrow.png` | 1920×1080 国际版、1366×768 国内版及 390×844 窄屏。延迟解析时切换版别，旧响应未覆盖新图。单行版别错误也被拒绝 |
| `agy.png`、`dock.png`、`claude.png`、`unavailable.png` | AGY 低额与刷新按钮、双面板、手动切换、Claude 失败与恢复 |
| `small-closed.png`、`unknown.png` | 320×640，减少动态、全部未知、入口可见、无横向溢出 |
| `report.json`、`workshop/report.json` | 普通遥测后原柱节点与选择保留，WebGL 继续绘制。模拟可见性变化、暂停、超时、隐藏槽、断连、401/403/404/429/503 通过。无脚本异常或未预期请求。独立 file 入口的原有 presence 探测已拦截 |

前端 84 项、隔离副本 .NET 203 项通过。Workshop 目录与 Lively ZIP 均通过包校验。另核对 Service 程序集中的 index.html、style.css、connection.js、renderer.js、stellar-data-panel.js、telemetry-adapter.js，六项哈希均与候选源码匹配。

## 复验命令

在仓库根目录使用 PowerShell，Node 需能解析现有 Playwright，浏览器使用已安装的 Edge。使用新的输出目录。

```powershell
node --test wallpaper/stellar/*.test.cjs
$id = [guid]::NewGuid().ToString('N')
$pack = "artifacts/pack-$id"
$out = "artifacts/review-$id"
./tools/Build-StellarWorkshop.ps1 -OutputDirectory $pack
./tools/Build-StellarLively.ps1 -OutputPath "artifacts/lively-$id.zip"
node tools/Preview-StellarRecent.cjs $pack $out
node tools/Preview-Stellar.cjs $pack "$out/workshop" quick
```

未连接真实账号、生产 Host 或在用壁纸，未在 Wallpaper Engine CEF 内验证输入、会话与后台恢复。没有并行跑重负载帧率基准。正式使用须重新构建包含这些内嵌资源的 Host，单独替换工坊包不会更新已连接的 Host 页面。
