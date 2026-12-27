namespace ScreenDeck.Core;

public enum HealthCode {
    Recovery,Transition,Manual,Foreign,Driver,Server,Entry,Mode,MissingOutput,
    Mismatch,DpiUnknown,DpiMismatch,Available,Running
}

// Advisory only. Operations must still check live session ownership.
public sealed record ConnectionCheck(bool Ready,bool Pending,int Present,bool Managed,
    bool DriverOk,bool Server,bool Integrated,bool ModeKnown,DisplayProfile Preset,
    DisplayProfile? Actual=null,int? Scale=null)
{
    public double? MeasuredHz {get;init;}
    public HealthCode Code(){
        if(!Ready && Pending)return Present==0?HealthCode.Recovery:HealthCode.Transition;
        if(Ready && (!Pending || Present!=1))return HealthCode.Transition;
        if(Ready && !Managed)return HealthCode.Manual;
        if(!Ready && (Present!=0 || Actual!=null))return HealthCode.Foreign;
        if(!Ready && !DriverOk)return HealthCode.Driver;
        if(!Server)return HealthCode.Server;
        if(!Integrated)return HealthCode.Entry;
        if(!Ready)return ModeKnown?HealthCode.Available:HealthCode.Mode;
        if(Actual==null)return HealthCode.MissingOutput;
        if(Actual!=Preset || (MeasuredHz is double hz && !RefreshRate.Matches(hz,Preset.Hz)))return HealthCode.Mismatch;
        int? goal=Preset.IsHd?200:Preset==DisplayProfile.Seamless?125:null;
        if(goal.HasValue && !Scale.HasValue)return HealthCode.DpiUnknown;
        if(goal.HasValue && Scale!=goal)return HealthCode.DpiMismatch;
        return HealthCode.Running;
    }

    public string Advice=>Code() switch {
        HealthCode.Recovery=>"检测到待恢复记录。先核对会话和实体屏，再从总览恢复布局。",
        HealthCode.Transition=>"屏幕正在切换或会话状态不一致。稍后刷新，避免重复创建。",
        HealthCode.Manual=>"手动屏正在使用。先退出 Desktop 并释放手动屏，再从原入口连接。",
        HealthCode.Foreign=>"虚拟屏已存在且未确认归属。请检查占用它的程序。",
        HealthCode.Driver=>"请核对 Parsec 虚拟显示驱动是否安装并可用。",
        HealthCode.Server=>"Sunshine 未运行，请先核对服务状态。",
        HealthCode.Entry=>"请从 Sunshine 集成页核对入口与输出屏。",
        HealthCode.Mode=>"未找到目标分辨率和刷新率，请选择驱动已配置的模式。",
        HealthCode.MissingOutput=>"暂时无法确认独立虚拟屏的输出，请刷新显示器状态。",
        HealthCode.Mismatch when Actual!=null && MeasuredHz is double measured=>
            $"实际 {Actual.Width}×{Actual.Height} @ {measured:0.###} Hz，预设 {Preset}。请核对可用模式后再切换。",
        HealthCode.Mismatch=>"当前输出与下次串流预设不同，请核对分辨率和刷新率。",
        HealthCode.DpiUnknown=>"实际缩放未知，请在 Windows 显示设置中只读核对。",
        HealthCode.DpiMismatch=>"虚拟屏缩放与目标不符，请检查当前分辨率允许的缩放范围。",
        HealthCode.Available=>"启动条件初检通过。请直接从 Moonlight 的 ScreenDeck 入口连接。",
        _=>"主机输出与预设一致。客户端画面请以实际显示为准。"
    };
}
