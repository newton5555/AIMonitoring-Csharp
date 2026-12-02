# STELLAR Web 前端 UI 审核与交接文档

> 审核基线：`e87c4ea`（`main`，含 `b65bf53` `Release STELLAR 0.0.1` 对前端及交接文档的更新）。
>
> 相关文档：[WALLPAPER_UI_HANDOFF.md](WALLPAPER_UI_HANDOFF.md) · [DECISIONS.md](DECISIONS.md) · [CURRENT_STATUS.md](CURRENT_STATUS.md)

## 1. 验证范围与证据边界

1. **JS 单元测试（在当前 `e87c4ea` / `ui-review` 分支执行）**：
   - `node --test .\wallpaper\stellar\telemetry-adapter.test.cjs .\wallpaper\stellar\connection.test.cjs`：**25/25 通过**（适配层 20 项 + 连接/UI 状态逻辑 5 项）。
2. **Chrome 实机渲染与交互检查**：
   - 在 `0.0.1` 提交前的同源前端基线完成了 Chrome 实机渲染与交互检查（覆盖 `1440×900`、`1280×720`、`600×700`、`480×750`、`2560×1440`、`setup.html` `390×844` 及 `file://` 模式；该次因 `evaluate_script` 权限提示超时未直接触发 `#popGrid` hover 高亮与 `applyUserProperties({ showhoststatus })` JS 调用，但 `#hostStatusPanel` 已通过 `#host-status` hash 同路径实机验证）。
   - 在切到 `e87c4ea` 后再次尝试连接 Chrome DevTools 时，Chrome 远程调试未开启（缺少 `DevToolsActivePort`），因此 `0.0.1` 新增改动（`#drawer` 左置、`ADR-013` 删除纯艺术模式、`ADR-014` `ui-state` 联动、`engineSlotMenus` 自绘槽位菜单、`startOfflineDemo`）以 **源码逐行核对 + 25/25 Node 测试** 为准；共用的 WebGL2 着色器、摘要/详情弹窗、配对页和连接轮询行为沿用上述 Chrome 实机实证。

---

## 2. 相比初版的已改进项（`0.0.1` 已处理）

- **桌面端右侧三面板碰撞已缓解**：`#drawer` 已从右侧改为 `position: fixed; top: 20px; left: 24px; z-index: 36`（`wallpaper/stellar/style.css:197-205`），并为 `>= 2400px` HiDPI `zoom` 规则补齐了 `.drawer`（`style.css:302-311`），同时添加 `body.settings-open #hostStatusPanel { display: none; }`（`style.css:319`），桌面宽屏不再出现 `#drawer` 压住右上摘要与右下详情的问题。
- **抽屉暗色滚动条修复**：`#drawer` 添加了 `color-scheme: dark; scrollbar-width: thin; scrollbar-color: #465670 #0b1220;`（`style.css:204`）。
- **纯艺术模式与 `Ctrl+C` 误触移除**：按 `ADR-013` 删除了 `pureart` 属性、`H` 快捷键、`#btnPureArt`、`#restoreBtn` 及原先未过滤 `Ctrl` 键的 `C` 快捷键。
- **WE 槽位原生 `<select>` 替换**：`prepareEngineControls()`（`wallpaper/stellar/renderer.js:1035-1080`）在 `managedWallpaper` 模式下将三个槽位 `<select>` 替换为 `.engine-slot` 普通按钮菜单，规避 CEF 下拉崩溃路径。

---

## 3. 遗留问题与代码差距（按优先级）

### P0 / P1 — 阻塞与功能/布局缺陷

1. **ADR-014“关闭设置抽屉恢复 WE 原生属性”在 `main` 源码中缺失**
   - **依据**：[DECISIONS.md](DECISIONS.md) ADR-014 约定“抽屉可临时预览，关闭即恢复原生值”；[WALLPAPER_UI_HANDOFF.md](WALLPAPER_UI_HANDOFF.md) 第 20 行亦记录“此前实现将 WE 卡片内调整视作临时预览，关闭恢复原生值”。
   - **现状**：`wallpaper/stellar/renderer.js:171-190` 仅用 `rememberNative(props)` 缓存 `nativeProps`（用于 `wallpaperFragment()` 跨页面传参），`setDrawer(open)`（`renderer.js:1081-1089`）在打开/关闭时均未记录基线或恢复 `nativeProps`。用户在 WE 抽屉中临时改动槽位、缩放、偏移、画质或交互模式后，托盘关闭抽屉时画面不会恢复原生值，只能等页面重载。
2. **WE CEF 原生表单控件替换未全量落地（仅替换了 `<select>`）**
   - **依据**：[WALLPAPER_UI_HANDOFF.md](WALLPAPER_UI_HANDOFF.md) 第 6 行明确记录“直接显示含浏览器原生表单控件的完整卡片会再次触发引擎白屏。现共用一套设置卡布局，Wallpaper Engine 用普通按钮替换原生下拉框、滑块和复选框”，并指向便携包候选 `artifacts/STELLAR-0.1.0-alpha.2-win-x64-fdd-left-settings`。
   - **现状**：`main`（`e87c4ea`）的 `index.html:45-89` 与 `renderer.js:1035-1080` 仅替换了 `.agent-slots select`，抽屉内 5 个 `<input type="range">` 滑块与 2 个 `<input type="checkbox">` 仍是原生表单控件；且 `.engine-slot-choices` 弹出菜单缺少点击抽屉空白区域关闭的处理（仅点击选项、点击触发器或按 `Esc` 可关闭）。需先将已验证不崩溃的纯按钮版设置控件合入或核对 `fdd-left-settings` 差异。
3. **普通浏览器无独立开关，且与 WE 共用全局显隐状态**
   - **位置**：`wallpaper/stellar/connection.js:79-98`、`renderer.js:1125-1156`、`index.html:33`、`style.css:320`。
   - **现状**：移除 `.top-right` 按钮与 `C` 键后，普通浏览器用户无法在页面内自主打开 `#drawer`，只能靠托盘切换 `/wallpaper/ui-state` 联动打开/关闭。在 `managedWallpaper === true` 的 WE 环境中，`#drawer` 顶部仍只写“壁纸设置”，缺少“临时预览、不会写入 Wallpaper Engine 原生属性”的提示。
4. **窄屏（`<= 600px`）下 `#drawer` 与摘要面板、详情弹窗仍会重叠**
   - **位置**：`wallpaper/stellar/style.css:240, 245, 295-298`。
   - **现状**：`<= 600px` 时 `.drawer` 在 `left: 12px; top: 12px`、宽 `min(352px, calc(100vw - 36px))`，而 `.top-left` 在 `right: 12px; top: 12px`、宽 `min(324px, calc(100vw - 24px))`。在 480px 宽度下两者在中间 `x=144..364` 区域横向重度交叠；同时 `#drawer` 最大高度 `calc(100vh - 72px)` 在竖屏下也会与右下 `#starPopover` 相撞。
5. **`setup.css` 窄屏宽度溢出与横向裁切（Chrome 实测确认）**
   - **位置**：`wallpaper/stellar/setup.css:1`。
   - **现状**：`main { width: min(440px, 85vw); padding: 32px; }` 未设置 `box-sizing: border-box;`。实测 `390×844` 视口下 `<main>` 占宽 `397.5px > 390px`，右侧边框被裁切并出现横向滚动条。

### P2 — 视觉渲染、状态映射与交互缺陷

6. **WebGL2 暗部 `RGBA8` 量化同心色带（Chrome 实测确认）**
   - **位置**：`wallpaper/stellar/renderer.js:859-862`（`createFBO` 中 `gl.RGBA8`）与 `renderer.js:787`（`COMPOSITE_FS` 中 `pow(..., 1.0 / 2.2)`）。
   - **现状**：`fboScene` 采用 8-bit 整数纹理，极暗区域 `1/255` 台阶经 Gamma 提亮后被放大为约 `0.08` 亮度跳变，实机画面中三颗星体外晕出现明显同心圆色阶环，0 星纯背景中央也会显现一块圆形量化灰斑。
   - **建议**：探测 `gl.getExtension('EXT_color_buffer_float')`，支持时将 `fboScene` 内部格式升级为 `gl.RGBA16F`（类型 `gl.HALF_FLOAT`），不支持时保留 `RGBA8` 回退。
7. **`Unknown` 未知态亮度高于 `5h = 0%` 休眠态，且百分比四舍五入与 0 阈值冲突（Chrome 实测确认）**
   - **位置**：`wallpaper/stellar/renderer.js:950-951, 983-984, 1331-1341`。
   - **现状**：`isUnknown` 时 `curFiveH` 插值到 `0.46`（`lum ≈ 0.58`、`uFlowSpeed = 0.48`、仅混入 30%–35% 灰调），视觉上比真实 `5h = 0%` 休眠态（`lum = 0.22`、`uFlowSpeed = 0.20`）更亮、流动更活跃；此外 `Math.round()` 会将 `(0, 0.5%)` 显示为 `0%`，与 `=== 0` 触发休眠/坍缩文案的逻辑不一致（建议 `< 1 && > 0` 显示 `<1%` 或一位小数）。
8. **每秒无条件整块重建 `#agentSummaryRows.innerHTML`（Chrome 实测确认）**
   - **位置**：`wallpaper/stellar/renderer.js:945-963, 1244-1257`。
   - **现状**：`setInterval(..., 1000)` 每秒重写 `#agentSummaryRows.innerHTML` 并重绑点击事件，即使数据未变也会每秒销毁 `<button class="agent-line">`，打断键盘 Tab 焦点并破坏无障碍树节点稳定性。建议仅在可见内容变化时更新，或复用既有按钮节点更新文本与 class。
9. **`connection.js` 合成点击副作用与 `demo-badge` / 断线细节**
   - **位置**：`wallpaper/stellar/connection.js:10-21, 30-33`，`wallpaper/stellar/index.html:8`，`wallpaper/stellar/style.css:271`。
   - **现状**：
     - 无 `mousedown` 的 `mouseup` 补发 `click` 逻辑在 Chrome 窗口尺寸变化或外部拖入松手时也可能触发 `canvas` 误点击聚焦星体；且 `closest('button, a.chip-btn, canvas')` 未覆盖 `#hostStatusPanel` 内无 `.chip-btn` 的配对 `<a>` 链接。
     - `<p class="demo-badge" hidden>` 通过 CSS `body[data-demo="true"] .demo-badge { display: block; }` 强行覆盖 `[hidden]`，语义上 `el.hidden` 仍为 `true`，建议改由 JS 显式控制 `hidden` 属性。
     - `file://` 跳转至 `http://127.0.0.1:18765/wallpaper/#we=1&props=...` 仅携带首轮属性快照；若跳转到 hosted page 后用户在 WE 内继续修改原生属性，需在 P0 实机验证 CEF 是否仍回调 `wallpaperPropertyListener`。
10. **`setup.html` / `setup.js` 表单提交锁与状态反馈（Chrome 实测确认）**
    - **位置**：`wallpaper/stellar/setup.html:33-34`、`wallpaper/stellar/setup.js:23-43`。
    - **现状**：提交时在请求完成前就清空了 `#code` 且未禁用提交按钮，连击会浪费仅 5 次的配对尝试额度，服务未就绪时用户也需重输 8 位码；未区分 `HTTP 429` 会话上限；底部裸 `<a>` 链接与 `#disconnect` 按钮视觉样式不对齐。

### P3 — 无障碍、控制台噪音与代码清理

11. **无障碍与 `/favicon.ico` 404（Chrome 实测确认）**
    - `index.html:20-28`：`#popGrid` 用 7 个 `<label>` 包裹静态文本而非表单控件，Chrome DevTools 报 `No label associated with a form field (count: 7)`。
    - `style.css:166-174`：`#starPopover` 关闭时仅用 `opacity: 0; pointer-events: none` 隐藏，未加 `inert`/`hidden`，内部文案和 `×` 按钮始终留在 Tab 链路与无障碍树中。
    - `index.html` 与 `setup.html` 均未提供 `<link rel="icon">`，HTTP 访问固定出现 `/favicon.ico` 404 报错（可使用内联 `data:image/svg+xml` icon，兼容 `WallpaperEndpoint.cs:38` 的 `img-src 'self' data:` CSP）。
12. **内联 CSS 体积与遗留死代码**
    - `style.css:57-298` 仍保留约百行旧版 Launch Dock（`.dock-zone` / `.launch-dock` / `.dock-item`）、`#eventToast`、`.brand-row` 及被后文覆盖的旧 `.top-left` / `.drawer` / `.star-popover` 规则；而 `Build-StellarWorkshop.ps1` 与 `WallpaperEndpoint.cs` 会将整份 `style.css` 内联进 `index.html`。
    - `renderer.js:63` 等处的 `igniteTimer`、`rebirthTimer` 与 `'burst'` 分支目前无生产触发路径。

---

## 4. 建议交接执行顺序

1. **先完成 P0 控件与回滚对齐**：核对 `artifacts/STELLAR-0.1.0-alpha.2-win-x64-fdd-left-settings` 中“滑块 + 复选框 + 下拉均以普通按钮替代”的实现并合入源码；按 ADR-014 补齐 `setDrawer(false)` 恢复 `nativeProps` 的临时预览回滚逻辑；在真实 WE CEF 验证原生表单替代与跳转后属性回调。
2. **修复明确低风险缺陷**：`setup.css` 加 `box-sizing: border-box`、`setup.js` 加提交防重入锁、窄屏 `#drawer`/`.top-left` 避让、`index.html` 替换 7 个误用 `<label>` 与补充内联 SVG favicon、清理 `style.css` 死样式。
3. **优化渲染与长驻体验**：为 `fboScene` 引入 `RGBA16F`（带 `RGBA8` 回退）消除暗部同心色阶；拉开 `Unknown` 与 `5h = 0%` 的亮度/流速区分度；将 `#agentSummaryRows` 改为差量/就地更新。
