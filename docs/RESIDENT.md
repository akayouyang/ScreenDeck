# M1 · 常驻扩展与 vivo Pad5 Pro 竖屏

[设备参数](https://www.vivo.com.cn/vivo/param/vivopad5pro) 为 3096×2064，3:2，最高 144 Hz。vivo 预设按竖屏请求 **2064×3096 @ 144 Hz**。直接申请竖屏桌面，不旋转横屏画面。本机已有这个 Parsec 驱动模式。其他机器没有对应模式时，Windows 可能拒绝请求或实际模式不符，Agent 会退出并复核原布局。不会写入驱动自定义模式或静默改用横屏。

## 命令

从项目根目录运行。开始前先保存工作，确认没有其他 Parsec 管理器、活跃串流或待恢复事务。手动启动命令没有检查 Sunshine 日志。屏幕可能闪烁，原先未启用的面板可能短暂跟随热插拔进入复制组。

~~~powershell
$agent = './src/ScreenDeck.Agent/bin/Release/net8.0-windows/ScreenDeck.Agent.exe'
& $agent profile
& $agent status
~~~

以下命令会临时改变当前桌面。start 在独立扩展通过复核后返回，后台继续维持心跳。stop 请求退出并等待恢复结果。也可以使用 hold vivo --temporary 在前台运行，用 Ctrl+C 停止。

~~~powershell
& $agent start vivo --temporary
& $agent status
& $agent stop
~~~

profile vivo 将默认值保存到 %LOCALAPPDATA%/ScreenDeck/display.json。可用 profile standard 选择 2560×1440@60。自定义示例为 profile 2064x3096@144。仅保存应用偏好，不改变活动屏幕。省略显式预设时，start --temporary 或 hold --temporary 读取偏好。数值校验仅用于过滤错误输入，能否实际使用取决于驱动和系统校验。切换前请先 stop。

## 保护与验证

- 进入常驻前先运行与 [M1](M1.md) 相同的备份和校验。启动期限为 25 秒，进入常驻后改为每约 3 秒报告心跳进度。连续 12 秒未能报告时守护进程中止工作进程并尝试恢复。
- status 读取实时拓扑。运行时 ready=True、pending=True、present=1 表示独立显示已就绪且回滚记录仍受保护。结束后应为 False、False、0。若记录仍在，按 M1 的 verify 和 recover 流程处理。
- 命令作用于当前交互会话。没有注册服务或开机启动。会话注销、守护进程本身终止、休眠后驱动重建等情况仍需额外验证。
- scripts/m1.ps1 的 PortraitCheck 临时热插拔后只校验竖屏模式。PortraitRun 调用 start，约 60 秒内分五次核对实时状态，随后 stop。沿用 M1 的 -AllowHotplug、-SunshineLog 和 -ReferenceId。PortraitRun 还需 -AllowTemporaryLayout。每轮独立执行并核对原始布局。

## 2026-12-25 实机记录

运行 PortraitCheck 后验证原布局恢复。两次早期 PortraitRun 在 PowerShell 管道中未能及时返回，后台竖屏仍运行约一分钟，分别从另一命令主动停止并核对基线。将后台启动改为 CreateProcessW 并禁用句柄继承，解决采样阻塞。

最终 PortraitRun 的 192、15162、30142、45139、60140 ms 五次采样均为独立的 2064×3096、144 Hz 桌面，位置 (2560,0)，无附加旋转。LG 保持 2560×1440、164.958 Hz。五次预测 UUID 与当前 output_name 相符。dxgi-info 在 RTX 4070 Laptop 下报告第二个 2064×3096 输出。最后一条健康记录显示累计 2043 次心跳，最长完成间隔 344 ms，早期一次记录达到 984 ms。仍需长时和睡眠唤醒测试。

自动 stop 后工作进程正常退出，约 1.59 秒确认 Windows 已恢复基线，无待恢复事务和残留 Agent。Sunshine 配置及应用文件哈希、Parsec 自定义模式前后一致。仅保存 ScreenDeck 的 vivo 竖屏偏好。未验证 Moonlight 实际帧率或延迟。

本地证据文件为 artifacts/m1-PortraitCheck.log、artifacts/m1-PortraitVerified.log、artifacts/portrait-dxgi.log 和 artifacts/portrait-results.csv。使用 scripts/check-portrait.ps1 -Evidence artifacts/m1-PortraitVerified.log -Config $conf 可重算五个采样点，$conf 为当前 sunshine.conf 的路径。
