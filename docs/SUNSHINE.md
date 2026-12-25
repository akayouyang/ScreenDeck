# Sunshine 输出选择与验证方案

依据本机启动日志对应的 Sunshine 2026.922.203725，提交 f21d344，及其子模块 libdisplaydevice 6e9722f。其他版本需重新核对。未编辑服务配置。

## 时间顺序

1. [首次启动](https://github.com/LizardByte/Sunshine/blob/f21d344cd4f6c54b95296374cbe692b410068a47/src/nvhttp.cpp#L1385-L1443) 在没有现存串流时先调用 configure_display 和 probe_encoders。探测失败会提前返回。随后有 appid 的请求执行 proc.execute，完成后才发布 RTSP launch session。探测阶段已可能 [打开捕获设备](https://github.com/LizardByte/Sunshine/blob/f21d344cd4f6c54b95296374cbe692b410068a47/src/video.cpp#L3069-L3090)。因此 Do 早于该次正式流的创建，却晚于首轮显示配置和探测。
2. [应用准备](https://github.com/LizardByte/Sunshine/blob/f21d344cd4f6c54b95296374cbe692b410068a47/src/process.cpp#L184-L266) 设置 SUNSHINE_CLIENT_WIDTH、SUNSHINE_CLIENT_HEIGHT、SUNSHINE_CLIENT_FPS 和 SUNSHINE_CLIENT_HDR（true/false），另有 NAME。Do 同步等待子进程，非零退出中止启动。应由短命令通过受限本地 IPC 请求常驻 Agent 持有设备，等待准备完成后返回。失败要自行释放资源，不能依赖失败项收到 Undo。
3. [正式捕获](https://github.com/LizardByte/Sunshine/blob/f21d344cd4f6c54b95296374cbe692b410068a47/src/video.cpp#L1505-L1551) 重新把内存中配置的 output_name 映射成当前显示源，枚举平台可捕获输出。首次未匹配时索引默认为 0，重建时先尝试上一次显示源。见 [异步](https://github.com/LizardByte/Sunshine/blob/f21d344cd4f6c54b95296374cbe692b410068a47/src/video.cpp#L1591-L1595) 和 [同步](https://github.com/LizardByte/Sunshine/blob/f21d344cd4f6c54b95296374cbe692b410068a47/src/video.cpp#L2708-L2716) 两条路径。不能把修改磁盘配置当成当前进程已经重载。
4. [Resume](https://github.com/LizardByte/Sunshine/blob/f21d344cd4f6c54b95296374cbe692b410068a47/src/nvhttp.cpp#L1500-L1544) 不重复 proc.execute。[最后一个客户端离开](https://github.com/LizardByte/Sunshine/blob/f21d344cd4f6c54b95296374cbe692b410068a47/src/stream.cpp#L2238-L2256) 可能保留运行应用，内置显示恢复与应用 Undo 分开。[Undo](https://github.com/LizardByte/Sunshine/blob/f21d344cd4f6c54b95296374cbe692b410068a47/src/process.cpp#L342-L389) 在应用 terminate 中逆序运行。[Cancel](https://github.com/LizardByte/Sunshine/blob/f21d344cd4f6c54b95296374cbe692b410068a47/src/nvhttp.cpp#L1567-L1576) 可触发 terminate。普通断网不保证执行 Undo。

## 为什么 UUID 命中仍然不够

[映射入口](https://github.com/LizardByte/Sunshine/blob/f21d344cd4f6c54b95296374cbe692b410068a47/src/display_device.cpp#L824-L841) 通过 [活动路径](https://github.com/LizardByte/libdisplaydevice/blob/6e9722f89103320c948dc1199066c9e17a69e88a/src/windows/win_display_device_general.cpp#L83-L105) 找到 GDI 源。未激活时可能得到空串，复制模式下多个目标可共用同一个源。不能用 DISPLAY 序号永久绑定。

[标识数据](https://github.com/LizardByte/libdisplaydevice/blob/6e9722f89103320c948dc1199066c9e17a69e88a/src/windows/win_api_layer.cpp#L405-L430) 组合 EDID 与去掉第二、第三个 & 之间计数段的实例 ID（含宽字符终止符）。失败时使用设备路径。[UUID](https://github.com/LizardByte/libdisplaydevice/blob/6e9722f89103320c948dc1199066c9e17a69e88a/src/windows/win_api_layer.cpp#L565-L601) 采用空命名空间的 UUID v5。测试中两块物理屏预测值与 Sunshine 启动日志一致，四次虚拟屏预测值与已有 output_name 一致。由于只有同一槽位样本，还不能保证跨槽位、重装、重启或 EDID 改变后仍匹配。预测器不替代 Sunshine 实际枚举。

## M1 后的验证顺序

1. 先实现带落盘恢复记录的扩展事务。保持物理屏和主屏不变，要求 Parsec 独立源、目标模式稳定、驱动心跳健康。与 Sunshine 安装目录的 tools/dxgi-info.exe 核对源、GPU 和可见性。仅 DXGI 可见仍不足以证明可捕获。
2. 首选预创建对照组。用户开启串流准备模式后，在启动 Moonlight 之前持有独立屏。保留当前匹配的 output_name。实测 Sunshine 探测日志与捕获输出，在虚拟屏和物理屏显示不同测试标记，客户端只应看到虚拟标记。无匹配时禁止盲选首屏。若确需改配置，先获准、完整备份并验证可回滚，单独验证重载边界。
3. 比较仅 Do 创建的冷启动组。经确认后仅新增独立测试应用，保留原应用、端口和配对。按客户端请求校验模式，记录探测、Do、设备就绪和首帧顺序。若 Do 前失败或捕获错误则退回预创建组，禁止宣称全自动。
4. 分别验证退出应用、暂停、断网重连、多客户端、Sunshine 崩溃和 Agent 重启。准备模式先按应用生命期保留屏幕。若要最后一条连接断开即回收，还需验证可靠的会话计数与 Resume 前重新准备机制。日志关键字只作诊断。若现有版本缺少可用事件，可评估上游增加探测前和会话结束钩子。不能让断开清理破坏 Resume。
5. 退出后复核拓扑、配置哈希与无残留设备。记录端到端延迟基线和变更后分布。上述串流实验均未执行。
