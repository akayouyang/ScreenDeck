# M1 实机记录 · 2026-12-25

## 最终结果

LG ULTRAGEAR 保持主屏 (0,0)，2560×1440、164958/1000 Hz。ParsecVDA 独立扩展到 (2560,0)，2560×1440、60/1 Hz。笔记本内屏在插入设备时可能短暂加入复制组，应用扩展后及结束时均恢复未启用状态。终态只有原 LG 活动，Parsec 监视器数 0，pending.json 不存在，未留下测试进程。sunshine.conf、apps.json 的 SHA-256 测试前后一致。

| 阶段 | 结果 | 本地证据（artifacts/） |
| --- | --- | --- |
| 虚拟模式路径校验 | 16 条 Parsec 候选，校验通过 | m1-aware.log |
| 正常退出 | 退出码 0，约 1.59 秒确认恢复 | m1-ExtendSettled.log |
| 提前退出 | 工作进程在扩展成功后以 73 退出，约 2.90 秒确认恢复 | m1-CrashSettled.log |
| 守护超时 | 25 秒工作进程期限到达，守护进程终止自己的子进程，约 2.90 秒确认恢复 | m1-TimeoutSettled.log |
| DXGI 可见性 | 前一轮通过的超时试验中，Sunshine 的 dxgi-info 在 RTX 4070 Laptop 下列出两个已连接桌面的 2560×1440 输出 | m1-dxgi.log、m1-TimeoutDebounce.log |

时长取自本机 Agent 日志 EXIT 到 RESTORED，包含稳定采样。25 秒从启动工作进程计时，包含热插拔和配置时间。每轮均用同一份原始备份再次独立 verify，日志中 matches=True、pending=False。13 次热插拔均有对应的 .restored.json。applied=False 表示守护进程核对时 Windows 已随设备移除恢复，没有额外回写。真实故障下 Windows 不能自行恢复时的强制回放仍只通过隔离测试。

## 排错与边界

四次校验中前两次未找到独立候选，保留复制源并为物理组重选源的方案通过校验，最终选择保留原物理源的虚拟感知方案。普通 CCD 查询只展示了合成后的复制源。[QueryDisplayConfig](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-querydisplayconfig) 开启 QDC_VIRTUAL_MODE_AWARE 后能看到独立的 Parsec 适配器。必须同时比较适配器与源编号。提交时转换虚拟索引并使用 [SDC_VIRTUAL_MODE_AWARE](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setdisplayconfig)。本机没有依赖固定 DISPLAY 序号。

九次实际扩展试验中六次成功。两次早期超时试验在扩展复核环节提前退出，一次正常复测在应用后发现 Parsec 在场数为零。记录见 m1-Timeout.log、m1-TimeoutAware.log、m1-ExtendFinal.log。三次均先恢复并复核后才重试。修订后等待 3.5 秒再做稳定采样，校验与应用后使用同一虚拟感知视图，记录心跳与设备状态。最终三次试验连续通过，三次 UUID 预测均匹配当前 output_name 且显示源独立。不能据此确定先前掉屏根因或推断长期稳定性。最终正常轮曾测到相邻心跳完成间隔约 1031 ms，另两轮为 297 ms，仍需跟踪驱动 I/O 等待和调度。

Release x64 编译通过，25 项 xUnit 测试通过。未执行 Moonlight 实际视频捕获、延迟测试、主屏切换、用户自选分辨率或刷新率、睡眠唤醒和长时间压力测试。此阶段使用限时 M1 测试入口。后续常驻版本与 vivo 竖屏实测见[更新记录](RESIDENT.md)。原始日志含设备标识，仅保留在本机。

