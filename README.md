# ScreenDeck

Windows 10/11 x64 · .NET 8 · C++ · MIT（第三方例外见 THIRD_PARTY_NOTICES.md）

ScreenDeck 是一个 Windows 虚拟显示器管理工具。使用 Sunshine 和 Moonlight 串流时，可以为平板创建独立扩展屏，在会话结束后核对并恢复原来的显示布局。

[最新版本 v0.4.2](https://github.com/akayouyang/ScreenDeck/releases/tag/v0.4.2) · [安装与升级指南](docs/USER-GUIDE.md) · [第三方许可](THIRD_PARTY_NOTICES.md)

[长期路线图与验收计划](docs/ROADMAP.md) · [离线布局体验](docs/LAYOUT-DEMO.md)

![ScreenDeck 总览（模拟数据）](docs/overview.png)

需要 .NET 8 桌面运行时和兼容的 Parsec VDD。安装包未签名，不含驱动、Sunshine 或 Moonlight。当前串流预设面向 vivo Pad5 Pro 竖屏，手动模式可另选分辨率及刷新率。

## 0.4.2 · 下载与更新

合并布局编辑器、连接诊断与会话记录改进。统一刷新率校验，保护手动预设，恢复前后复核同一事务的原始备份和待恢复记录。支持从已收录的 0.4.1 安装包升级。已验证从 0.3.0 就地升级及 vivo Pad5 Pro 竖屏串流与恢复。

[下载 Windows x64 安装包](https://github.com/akayouyang/ScreenDeck/releases/download/v0.4.2/ScreenDeck-0.4.2-win-x64.zip) · [下载独立布局体验版](https://github.com/akayouyang/ScreenDeck/releases/download/v0.4.2/ScreenDeck-LayoutDemo-0.4.2-win-x64.zip)

**安装兼容性提醒**　[GitHub Windows 运行器的隔离安装测试](https://github.com/akayouyang/ScreenDeck/actions/runs/52054198377)中，系统将“卸载 ScreenDeck.lnk”的中文转成问号，导致创建快捷方式失败。无法正确处理中文快捷方式名称的 Windows 环境可能安装失败，建议等待修复或先使用独立布局体验版。请勿删除原安装目录或备份。

部分带引号的会话编号可能导致诊断时间线漏显示连接、断开和启动请求。排查时请同时核对本机 Agent 和 Sunshine 日志。

## 0.4.1 · 本地候选版

管理界面读取带会话编号的结构化状态。手动释放前再次核对会话；断线监测会识别日志轮换、截断及未写完的重连记录。最近会话可显示客户端启动请求和主机就绪耗时。本轮仅离线测试，未部署、未发布。

## 0.4.0 · 本地候选版

新增布局校准、按主屏与预设记忆位置、实际缩放读数、会话时间线、尺寸建议和托盘预设。编辑器仅更新预览，保存后在下次自动连接或切换到相应预设时应用。当前支持一块实体屏和一块 vivo Pad5 Pro。参见[使用指南](docs/USER-GUIDE.md)。此版本只安排离线验证。

## 0.3.0 · 更新记录

总览支持高清与无缝一键切换。无缝竖屏采用 784×1176 @ 144 Hz 和 125% 缩放，高清模式采用 1248×1872 或 1872×1248 @ 144 Hz 和 200% 缩放。两种模式都在主屏左侧下沿对齐。沿用 Moonlight 原入口，按上次成功选择启动。

## 0.2.2 · 更新记录

总览支持切换串流方向以及原生、主屏匹配两组尺寸。保留现有 Moonlight 入口。虚拟屏仅改变坐标时跟随新位置，切换分辨率时尽量保持相邻边。详见[使用指南](docs/USER-GUIDE.md)。

## 0.2.1 · 更新记录（未发布）

- 本地包位于 `artifacts/release/ScreenDeck-0.2.1-win-x64.zip`。显示器管理可选择 vivo 横屏或竖屏，切换预设不会改写驱动。刷新时重新读取模式，Sunshine 入口保持竖屏。

- 排查 `3096×2064 @ 144 Hz` 创建失败：Agent 报 `No independent route accepted by Windows`，全部 16 条虚拟路由被 Windows 以 Win32 31 拒绝。原因是 Parsec VDD 未配置该模式。
- 本机已在 `HKLM\SOFTWARE\Parsec\vdd\3` 添加 `3096x2064@144` 槽位，`trial-validate` 与 `trial` 均通过，释放后无残留事务。此修复属于驱动模式配置，不随安装包分发。
- 安装器新增 0.2.0 升级清单，支持从 0.1.0 与 0.2.0 就地升级到 0.2.1。

## 0.2.0 · 升级与界面

阅读[安装、升级与卸载说明](docs/USER-GUIDE.md)。新版提供 0.1.0 原版及修复版的就地升级、异常回滚和新版总览。当前为本地未签名候选包。安装程序与当前使用的 0.1.0 相互独立。

打包时可用 `./scripts/release.ps1 -Offline -PreviousPayload @('第一份旧版 payload 目录','第二份旧版 payload 目录')` 加测旧版迁移。每个目录应直接包含 Application 与 runtime-m2-session。只使用旧发布构建输出。未指定旧版目录时仅运行常规打包和隔离验证。构建目录中的 .inventory 包含本版全部程序文件的哈希，供下一版本审核后使用。

## M4 · 0.1.0 历史记录

阅读[安装、使用与卸载说明](docs/USER-GUIDE.md)及[验收与交付记录](docs/M4.md)。当前为未签名的 Windows x64 候选包。修复版已在当前用户环境安装，记录了两次竖屏串流及恢复。连续稳定性验收未完成。

在 PowerShell 7 中运行 `./scripts/release.ps1 -Offline`，使用本地 NuGet 缓存、.NET 8 SDK、x64 C++ 工具链和 Windows .NET Framework 编译器。首次联网还原可省略 `-Offline`。通过测试后在 `artifacts/release/` 生成 ZIP 和 SHA-256 文件。只需分发此目录的两个文件。不要分发中间构建目录或本机测试日志。

GitHub Actions 在拉取请求、手动触发和 v 开头的标签上构建并上传工作流产物，不自动创建公开 Release。

[M3 界面预览](docs/M3.md) 已完成手动扩展及同一虚拟屏内动态切换实测，支持独立选择分辨率和刷新率、核对 DXGI 捕获显卡及唤醒后复核布局。启动 artifacts/ScreenDeck-Preview/ScreenDeck.App.exe，进入「显示器管理」。[M2 Sunshine 集成与实测](docs/M2.md) 已接入本机。已使用 vivo Pad5 Pro 验证独立竖屏捕获、同一会话 6.817 秒重连、最后断开 17.742 秒后确认恢复。已为启动早期掉屏增加受保护的一次补建。会话版状态查询使用 ./scripts/sunshine.ps1 status -SessionVersion。详见 [布局备份、恢复与扩展试验](docs/M1.md)。常驻进程管理一块 Parsec VDD，不处理视频、网络或编码。Sunshine 通过独立应用接入，已提供 WPF 开发预览，另提供当前用户安装包。实测驱动能创建、释放设备并在失去心跳后回收。M1 已实测完成 2560×1440、60 Hz 独立扩展及三种退出复核。见 [实测记录与限制](docs/M1-RESULTS.md)。运行 ./scripts/m1.ps1 默认为只读演练。

## 构建与只读检查

需要 .NET 8 SDK、PowerShell、x64 MinGW-w64（含 dlltool）或 x64 MSVC 开发命令行。本次使用 MinGW-w64。脚本也会读取本机忽略目录中的 .work/dotnet 和 .work/compiler.txt，无须更改系统 PATH。

~~~powershell
./scripts/build.ps1
# 也可用 ./scripts/build.ps1 -CompilerBin '你的 MinGW-w64 bin 目录'
$agent = './src/ScreenDeck.Agent/bin/Release/net8.0-windows/ScreenDeck.Agent.exe'
& $agent probe
~~~

build 运行锁定还原、Release 编译及离线 xUnit 测试，不触碰显示器。probe 查询 PnP、活动 DisplayConfig 路径、预测 UUID 和驱动版本。日志在 %LOCALAPPDATA%/ScreenDeck，含本机设备标识，分享前请脱敏。

## M1 常驻竖屏

[常驻 Agent 使用说明与恢复流程](docs/RESIDENT.md)。vivo Pad5 Pro 竖屏预设为 2064×3096 @ 144 Hz。请仅在允许临时更改显示布局且无活跃串流时启动。首次运行前确认本机驱动支持该模式。

~~~powershell
& $agent start vivo --temporary
& $agent status
# 使用结束后
& $agent stop
~~~

## M0 的原始实机测试（不含 M1 保护）

仅在本地交互桌面、已安装 Parsec VDD、无活动串流、其他虚拟屏管理程序已退出且允许临时热插拔时运行。Windows 可能闪屏、激活内屏、移动窗口。保存工作后再运行。脚本对 Sunshine 日志做初步检查，无法排除并发接入。请用实际路径赋值给 $configDir。

~~~powershell
./scripts/hardware.ps1 -AllowHotplug -SunshineLog "$configDir/sunshine.log" | Tee-Object artifacts/hardware.log
./scripts/check-output.ps1 -Config "$configDir/sunshine.conf" -Evidence artifacts/hardware.log
~~~

测试分别启动两个正常周期、一个停止心跳周期和一个被强制终止的子进程。仅终止自己启动的测试子进程。READY 的 present 表示设备存在，extended 才表示独立扩展。断开后核对原活动路径与 PnP，异常时停止。M0 不调用 SetDisplayConfig，依靠移除设备与驱动超时回收，无法强制修复 Windows 未自行复原的布局。异常时请停止测试，检查 Windows 显示设置和日志。

前台模式已改为 `& $agent hold vivo --temporary`，由 M1 守护进程保护，Ctrl+C 退出。请勿把 hold 直接填入 Sunshine Prep，它会阻塞启动。

- [本机测试记录](docs/M0.md)
- [Sunshine 调用链与集成实验](docs/SUNSHINE.md)
- [许可说明](THIRD_PARTY_NOTICES.md)
