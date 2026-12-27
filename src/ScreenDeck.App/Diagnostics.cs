using ScreenDeck.Core;
using ScreenDeck.Display;
using System.Text;
using System.IO;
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
            catalog.Known(streamMode),streamMode,actual,v==null?null:current.Scales.GetValueOrDefault(v.Path)){
                MeasuredHz=v==null || v.Denominator==0?null:(double)v.Numerator/v.Denominator
            };
    }

    string ConnectionAdvice(State snapshot)
    {
        string advice=choice.Warning??CheckConnection(snapshot).Advice;
        if(!snapshot.Ready || !snapshot.Managed)return advice;
        return snapshot.CaptureMatches==false?snapshot.CaptureNote:snapshot.CaptureNote+"\n"+advice;
    }

    string Readiness(State snapshot)
    {
        var lines=new List<string>{
            $".NET {Environment.Version}  ·  {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}",
            $"Parsec VDD    {snapshot.Driver}"+(snapshot.Driver=="需检查"?"，请检查设备管理器中的驱动状态":""),
            snapshot.Server?"Sunshine    已检测到进程":"Sunshine    未检测到进程，请核对服务是否启动",
            $"自动入口    {snapshot.Integration}"+(snapshot.Integration=="已安装"?"":"，请在 Sunshine 集成页核对入口与输出设置")
        };
        if(snapshot.Pending!=null && !snapshot.Ready)
            lines.Add("上次布局尚待核对，暂勿重复创建。");
        if(!choice.Valid)lines.Add("串流预设不可用，请在总览核对修复选项。");
        if(slotWarning!=null)lines.Add("未完整读取驱动槽位，未列出的模式可能仍可用。");
        foreach(var mode in docks){
            string source=catalog.WindowsListed(mode)?"Windows 已列出":catalog.Known(mode)?
                "仅检测到驱动配置":"未确认";
            lines.Add((choice.Valid && mode==streamMode?"下次  ":"        ")+mode+"    "+source);
        }
        lines.Add("驱动配置不能保证成功扩展。首次连接请从 Moonlight 的 ScreenDeck 入口启动。");
        return string.Join("\n",lines);
    }

    string StatusReport(State snapshot)
    {
        // Include only generated labels and numeric measurements. Avoid all raw
        // monitor paths, names, server logs, device identifiers and GPU strings.
        var result=new StringBuilder();
        result.AppendLine($"ScreenDeck {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}");
        var check=CheckConnection(snapshot);
        result.AppendLine($"报告生成时间 {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        result.AppendLine(ConnectionAdvice(snapshot));
        result.AppendLine("会话状态    "+(snapshot.Ready?(snapshot.Managed?"自动串流":"手动显示"):
            snapshot.Pending.HasValue?"待核对":snapshot.Present>0?"存在未确认归属的虚拟屏":"空闲"));
        result.AppendLine($"虚拟屏数量 {snapshot.Present}    待恢复记录 {(snapshot.Pending.HasValue?"有":"无")}");
        result.AppendLine($"驱动 {snapshot.Driver}    Sunshine {(snapshot.Server?"运行中":"未运行")}    入口 {snapshot.Integration}");
        if(choice.Valid){
            result.AppendLine($"下次串流预设 {streamMode}    {streamMode.TabletLabel}");
            result.AppendLine($"模式来源    {catalog.Source(streamMode)}");
        }
        if(snapshot.Managed && snapshot.Ready){
            result.AppendLine(trace.Connection(snapshot.Pending,true));
            if(check.Actual is { } desktop && trace.VideoNote(snapshot.Pending,desktop) is string request)
                result.AppendLine(request);
        }
        foreach(var s in snapshot.Screens){
            string label=s.Parsec?"虚拟屏":s.X==0 && s.Y==0?"主屏":"扩展屏";
            string hz=s.Denominator==0?"未知":$"{(double)s.Numerator/s.Denominator:0.###} Hz";
            string scale=snapshot.Scales.GetValueOrDefault(s.Path) is int n?$"{n}%":"未知";
            result.AppendLine($"{label}    {s.Width} × {s.Height}    {hz}    ({s.X}, {s.Y})    {scale}");
        }
        if(trace.Id!=null && snapshot.Pending!=null && trace.Id!=snapshot.Pending)
            result.AppendLine("下方是其他会话的历史记录，不能据此判断当前连接。");
        result.AppendLine("连接前检查");
        result.AppendLine(Readiness(snapshot));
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
    static async Task SaveReport(string file,string report,(long Size,DateTime Modified)? previous)
    {
        string target=Path.GetFullPath(file);
        if(!string.Equals(Path.GetExtension(target),".txt",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("报告仅支持 .txt 文本文件。");
        string temp=Path.Combine(Path.GetDirectoryName(target)!, $"ScreenDeck-{Guid.NewGuid():N}.tmp");
        bool created=false;
        try{
            await using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,
                4096,FileOptions.Asynchronous)){
                created=true;
                await stream.WriteAsync(Encoding.UTF8.GetBytes(report));
                await stream.FlushAsync();
            }
            if(previous is { } stamp){
                var current=new FileInfo(target);
                if(!current.Exists || current.Length!=stamp.Size || current.LastWriteTimeUtc!=stamp.Modified)
                    throw new InvalidDataException("目标文件在确认期间已变化，未替换，请重新导出。");
                File.Replace(temp,target,null);
            }else File.Move(temp,target,false);
            created=false;
        }finally{
            if(created){
                try{File.Delete(temp);}
                catch(IOException){}
                catch(UnauthorizedAccessException){}
            }
        }
    }

    string? previewReport;
}
