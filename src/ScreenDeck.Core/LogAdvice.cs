namespace ScreenDeck.Core;

public static class LogAdvice
{
    public static string Explain(string text)
    {
        foreach(var line in text.Split('\n').Reverse())
        {
            string? help=line switch
            {
                _ when line.Contains("PLACEMENT fallback")=>"布局档案不可用，本次使用默认位置。请在布局校准中核对主屏和偏移量。",
                _ when line.Contains("Tablet scale") || line.Contains("虚拟屏缩放未生效") || line.Contains("DPI range")=>
                    "未确认虚拟屏缩放。请对照总览中的实际缩放和目标值，核对当前分辨率允许的缩放范围。",
                _ when line.Contains("A pre-existing session cannot be taken over")=>
                    "ScreenDeck 入口无法接管已有会话。请先在 Moonlight 退出 Desktop，再释放手动虚拟屏。若没有手动屏，请核对待恢复布局和其他虚拟屏。确认虚拟屏为零后直接启动 ScreenDeck 入口。",
                _ when line.Contains("No independent route accepted by Windows")=>"Windows 未接受独立扩展布局。请核对 Parsec 的宽、高和刷新率是否与所选模式一致，横竖屏需分别配置。确认布局恢复后再刷新模式。",
                _ when line.Contains("EARLY-LOSS baseline verified")=>"启动时虚拟屏消失。已核对原布局并准备补建，请查看后续是否出现 EXTENDED。",
                _ when line.Contains("Display state not confirmed")=>"显示状态未稳定。刷新总览，确认原布局已恢复、虚拟屏数量为零后再试。",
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
