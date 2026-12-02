# STELLAR 架构与发行决策记录

> 2026-12-02。记录用户已确认的方向，以及执行中采用的实现选择。未决事项不作为已确认需求。进度见 [CURRENT_STATUS.md](CURRENT_STATUS.md)。

| ID | 状态 | 决策 |
| --- | --- | --- |
| ADR-001 | 已确认 | 同一产品、同一 AIMonitoring-Csharp 仓库，前后端分别发布：Wallpaper Engine 创意工坊提供 Web Wallpaper；C# Host 从 GitHub Releases 等独立渠道交付。 |
| ADR-002 | 已确认方向 | 不继续研究 Wallpaper Engine 原生插件、私有 DLL 接口或 Application Wallpaper 分发作为当前方案。无公开第三方插件接口的已知证据下，不依赖逆向或未支持接口；官方政策变动时再评估。 |
| ADR-003 | 已确认 | 后台采用轻量 C# WinForms NotifyIcon 托盘宿主管理，保持采集核心 UI-independent。不引入 Electron、WPF 或 WebView2，不需要完整主窗口。 |
| ADR-004 | 已确认 | 当前优先文件夹发布、框架依赖（FDD）win-x64，不要求 Inno Setup，不捆绑 .NET Runtime；需要 .NET 10 Desktop 与 ASP.NET Core Runtime x64。安装器、自包含分发保留为未来可选路径。 |
| ADR-005 | 实现选择 | Tray 与 Service 独立进程：监督 stdin EOF、超时清理所属子进程；Tray 管理单实例与可选登录启动。服务固定 loopback 127.0.0.1:18765。 |
| ADR-006 | 安全边界 | 默认要求配对；Bearer 主 API 与受限壁纸会话分开；不扩大 CORS、不开放远端监听、不向壁纸包暴露密钥或本地监控数据库。已有免配对 opt-in 是兼容配置，不得静默开启或修改。 |
| ADR-007 | 实现选择 | 便携包可分目录移动，用户状态仍在 LocalAppData；构建输出按新目录生成，SHA256 清单和许可证随包；artifacts 不进 Git。 |
| ADR-008 | 既有设计约束 | 周额度与 5h 额度、每日/七日 token、账号归属分开处理；周额度耗尽表现为坍缩，5h 耗尽为休眠；未知/失效不可伪造为零。保留三槽和纯艺术模式。 |
| ADR-009 | 发布门槛 | 实际 WE 授权、实时数据、恢复与性能验收后才发布；发布包只含静态资源，不含 EXE/账号/数据库/自动下载执行脚本。公开发布另需用户明确授权。 |
| ADR-010 | 素材方案（已接入，待验收） | 已准备恒星主图标与 online/starting/offline/error 四种状态素材。已由 C# 托盘状态映射动态切换；简洁中文菜单，跟随系统深浅色主题；正式使用前验收 16/24px 和深浅任务栏。 |

## 非当前目标

- 不申请独立 Steam 应用或 Steam Direct。
- 不把本地 Agent 凭据上传云端，不把数据采集逻辑移入网页。
- 不因便携发布而强制更改用户登录启动、配对或已安装服务。
- 不把打开 Release 页面称为自动更新；不把重启监控称为独立刷新。
- 不把候选包、单元测试、HTTP presence 成功等同于发行验收。

任何改变上述已确认决策的工作，应先说明原因、影响和替代方案，并更新本记录，而不是重复从旧交接文档推导。

### ADR-011（用户确认）：自定义托盘弹出面板

保持 NotifyIcon 与 C# WinForms，将 ContextMenuStrip 主交互改成独立无边框 TrayPopupForm；按用户原型实现品牌标题、状态行、三组操作、简洁中文、深浅色主题。保留后台、授权、发行架构；不新增第三方 UI 框架。实际多屏、高 DPI、焦点和交互验收仍待完成。
### ADR-012：连接模式显式管理

托盘以连接设置替代壁纸配对单一入口。默认安全配对，已存在的本地自动连接 opt-in 保持不变；用户确认后才开启免配对，保存后即时生效。自动连接模式禁止生成无用配对码，不误报配对失败。服务原有 loopback、Bearer、同源与会话边界不变。
