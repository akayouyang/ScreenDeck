using ScreenDeck.Core;
using ScreenDeck.Display;
using System.Text;
using System.Windows;

namespace ScreenDeck.App;

public partial class MainWindow
{
    ConnectionCheck CheckConnection(State current)
    {
        var outputs=current.Screens.Where(s=>s.Parsec).ToArray();
        var v=outputs.Length==1?outputs[0]:null;
        DisplayProfile? actual=v is null || v.Denominator==0 ? null :
            new(v.Width,v.Height,(uint)Math.Round((double)v.Numerator/v.Denominator));
        return new(current.Ready,current.Pending!=null,current.Present,current.Managed,
            current.Driver=="就绪",current.Server,current.Integration=="已安装",
            catalog.Known(streamMode),streamMode,actual,v==null?null:current.Scales.GetValueOrDefault(v.Path));
    }

    string StatusReport(State snapshot)
    {
        // Include only generated labels and numeric measurements. Avoid all raw
        // monitor paths, names, server logs, device identifiers and GPU strings.
        var result=new StringBuilder();
        result.AppendLine($"ScreenDeck {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}");
        result.AppendLine(choice.Warning??CheckConnection(snapshot).Advice);
        result.AppendLine($"虚拟屏数量 {snapshot.Present}    待恢复记录 {(snapshot.Pending.HasValue?"有":"无")}");
        result.AppendLine($"驱动 {snapshot.Driver}    Sunshine {(snapshot.Server?"运行中":"未运行")}    入口 {snapshot.Integration}");
        if(choice.Valid)result.AppendLine($"串流预设 {streamMode}    {streamMode.TabletLabel}");
        result.AppendLine($"模式来源    {catalog.Source(streamMode)}");
        foreach(var s in snapshot.Screens){
            string label=s.Parsec?"虚拟屏":s.X==0 && s.Y==0?"主屏":"扩展屏";
            string hz=s.Denominator==0?"未知":$"{(double)s.Numerator/s.Denominator:0.###} Hz";
            string scale=snapshot.Scales.GetValueOrDefault(s.Path) is int n?$"{n}%":"未知";
            result.AppendLine($"{label}    {s.Width} × {s.Height}    {hz}    ({s.X}, {s.Y})    {scale}");
        }
        result.AppendLine(trace.Summary);
        return result.ToString();
    }

    async void PreviewReport(object sender,RoutedEventArgs e)=>await Perform(async ()=>{
        await UpdateState();
        Logs.Text=StatusReport(state!);
        Logs.ScrollToHome();
        LogHint.Text="报告预览    ·    仅包含状态、尺寸和事件摘要，不含原始日志。";
        Notice.Text="报告仅保存在内存中。确认内容后可导出当前预览。";
        previewReport=Logs.Text;
    });
    string? previewReport;
}
