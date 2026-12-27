namespace ScreenDeck.Core;

public static class LogAdvice
{
    public static string? StartupIssue(string code)=>code switch{
        "count"=>"未找到唯一的虚拟屏，请检查残留设备和待恢复记录。",
        "clone"=>"虚拟屏与其他输出共享显示源，请核对扩展模式。",
        "size"=>"实际分辨率与预设不同，请分别核对横竖屏驱动模式。",
        "rate"=>"刷新率未匹配，请核对驱动和 Windows 可用刷新率。",
        "target"=>"Sunshine 输出标识不匹配，请核对目标屏。",
        "config"=>"启动期间 Sunshine 输出设置变化，请刷新后重新核对。",
        "server"=>"原 Sunshine 进程已退出或变化，请等待服务恢复。",
        "agent"=>"虚拟屏会话未保持就绪，请核对 Agent 与待恢复记录。",
        _=>null
    };

    public static string Explain(string text)
    {
        foreach(var line in text.Split('\n').Reverse())
        {
            string? help=line switch
            {
                _ when line.Contains("Recovery snapshot conflict") || line.Contains("Snapshot checksum mismatch") || line.Contains("Unsupported snapshot")=>
                    "布局备份校验失败或版本不兼容。请保留原记录，核对管理器与 Agent 版本，勿手动删除待恢复文件。",
                _ when line.Contains("Inventory or layout changed") || line.Contains("Baseline changed after backup")=>
                    "备份后屏幕或布局发生变化。请接回原有屏幕，等待 Windows 识别稳定后刷新。",
                _ when line.Contains("Stale recovery request") || line.Contains("Recovery owner changed")=>
                    "待恢复记录已变化。请刷新总览，重新核对当前事务，不要重复提交旧请求。",
                _ when line.Contains("PLACEMENT fallback")=>"布局档案不可用，本次使用默认位置。请在布局校准中核对主屏和偏移量。",
                _ when line.Contains("Tablet scale") || line.Contains("虚拟屏缩放未生效") || line.Contains("DPI range")=>
                    "未确认虚拟屏缩放。请对照总览中的实际缩放和目标值，核对当前分辨率允许的缩放范围。",
                _ when line.Contains("A pre-existing session cannot be taken over")=>
                    "ScreenDeck 入口无法接管已有会话。请先在 Moonlight 退出 Desktop，再释放手动虚拟屏。若没有手动屏，请核对待恢复布局和其他虚拟屏。确认虚拟屏为零后直接启动 ScreenDeck 入口。",
                _ when line.Contains("No independent route accepted by Windows")=>"Windows 未接受独立扩展布局。请核对 Parsec 的宽、高和刷新率是否与所选模式一致，横竖屏需分别配置。确认布局恢复后再刷新模式。",
                _ when line.Contains("EARLY-LOSS baseline verified")=>"启动时虚拟屏消失。已核对原布局并准备补建，请查看后续是否出现 EXTENDED。",
                _ when line.Contains("Display state not confirmed")=>"显示状态未稳定。刷新总览，确认原布局已恢复、虚拟屏数量为零后再试。",
                _ when line.Contains("Sunshine capture target mismatch: ")=>
                    StartupIssue(line.Trim().Split(' ')[^1])??"请核对 Sunshine 捕获目标和虚拟屏状态。",
                _ when line.Contains("Sunshine capture target mismatch")=>"捕获目标与独立竖屏不一致。请核对 Sunshine 的输出标识与虚拟屏模式。",
                _ when line.Contains("Cannot determine disconnect")=>"未能确认断开状态。请在 Moonlight 选择退出应用，随后复核显示器状态。",
                _ when line.Contains("App exited with code [-1073741510]")=>"退出码 0xC000013A 表示进程受到中断。请检查是否在使用无窗口会话版。",
                _ when line.Contains("VDD update failed")=>"驱动心跳失败。等待守护进程恢复布局后，再检查驱动状态。",
                _=>null
            };
            if(help!=null)return "近期记录提示（可能已恢复） · "+help;
        }
        return "所选日志片段未匹配已知故障。";
    }
}
