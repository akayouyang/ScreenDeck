using System.Globalization;

namespace ScreenDeck.Core;

// Keep only fixed event descriptions. Raw paths, command lines and identifiers
// must not appear in status exports. A truncated session is never proof of success.
public sealed record SessionTrace(Guid? Id,int? Clients,bool Restored,string[] Events)
{
    public StreamRequest? Request {get;init;}
    public string? VideoNote(Guid? owner,DisplayProfile desktop)
    {
        if(Request==null || owner!=Id || owner==null || Restored)return null;
        return Request.Describe(desktop);
    }
    public static readonly SessionTrace Empty=new(null,null,false,[]);
    public string Summary=>Events.Length==0?"暂无完整的最近会话记录。":
        "最近会话    ·    本机日志\n"+string.Join("\n",Events);
    public string Connection(Guid? active,bool managed)
    {
        if(!managed || !active.HasValue)return "";
        if(active!=Id || Restored || Clients==null)return "客户端连接状态未知";
        return Clients==0?"最后记录    客户端已断开":$"最后记录    已连接 {Clients} 个客户端";
    }
    public static SessionTrace Parse(IEnumerable<string> lines)
    {
        Guid? id=null;
        int? clients=null;
        StreamRequest? request=null;
        bool restored=false;
        var events=new List<string>();
        int firstIssue=-1;
        foreach(var line in lines){
            int level=line.IndexOf("] ",StringComparison.Ordinal);
            if(level<20 || !DateTime.TryParseExact(line[..19],"yyyy-MM-dd HH:mm:ss",
               CultureInfo.InvariantCulture,DateTimeStyles.None,out var time))continue;
            string msg=line[(level+2)..].Trim();
            if(msg.StartsWith("SESSION ",StringComparison.Ordinal)){
                var parts=msg.Split(' ');
                if(parts.Length!=4 || !Guid.TryParse(parts[1],out var token))continue;
                if(token==id)continue;
                id=token;clients=null;restored=false;request=null;events.Clear();firstIssue=-1;
            }
            if(id==null || restored)continue;
            void Add(string label){
                var text=$"{time:HH:mm:ss}     {label}";
                if(events.LastOrDefault()!=text)events.Add(text);
            }
            void Issue(string label){
                Add(label);
                if(firstIssue<0)firstIssue=events.Count-1;
            }
            if(msg.StartsWith("SESSION "))Add(msg.Contains(" managed ")?"收到 Moonlight 入口请求":"本地显示会话开始");
            else if(msg.StartsWith("PREP_FAILURE ",StringComparison.Ordinal)){
                var fields=msg.Split(' ');
                if(fields.Length==3 && Guid.TryParse(fields[1],out var who) && who==id &&
                   LogAdvice.StartupIssue(fields[2]) is string reason)Issue(reason);
            }
            else if(msg.StartsWith("STREAM_REQUEST ")){
                var fields=msg.Split(' ');
                if(fields.Length!=6 || !Guid.TryParse(fields[1],out var who) || who!=id ||
                   !int.TryParse(fields[2],out int w) || w is <1 or >16384 ||
                   !int.TryParse(fields[3],out int h) || h is <1 or >16384 ||
                   !int.TryParse(fields[4],out int fps) || fps is <1 or >1000 ||
                   !int.TryParse(fields[5],out int ms) || ms is <0 or >300000)continue;
                request=new(w,h,fps,ms);
                Add($"启动请求 {w} × {h} @ {fps} fps，主机就绪 {ms/1000d:F2} 秒");
            }
            else if(msg.StartsWith("CLIENTS ")){
                var fields=msg.Split(' ');
                if(fields.Length!=3 || !Guid.TryParse(fields[1],out var who) || who!=id ||
                    !int.TryParse(fields[2],out int count) || count<0)continue;
                clients=count;
                Add(count==0?"客户端已断开":$"客户端连接数 {count}");
            }
            else if(msg.StartsWith("RESTORED ") && msg.EndsWith("id="+id)){
                if(msg.Contains("manual=True"))Add("手动恢复已完成");
                Add("已核对原布局");restored=true;clients=null;
            }
            else if(msg.StartsWith("Cannot determine disconnect")){clients=null;Issue("无法确认客户端状态");}
            else if(msg.StartsWith("EARLY-LOSS"))Issue("虚拟屏提前消失，复核后重试");
            else if(msg.StartsWith("PLACEMENT fallback"))Issue("布局档案不可用，已回到默认位置");
            else if(msg.StartsWith("SCALE verified"))Add("已核对虚拟屏缩放");
            else if(msg=="EXTENDED")Add("独立显示已就绪");
            else if(msg.StartsWith("MODE id="+id+" ")){
                if(msg.Contains("applied=True"))Add("切换成功");
                else Issue("切换未生效");
            }
            else if(msg.StartsWith("MOVED virtual"))Add("已跟随虚拟屏移动");
            else if(msg.StartsWith("Sunshine Do ready "+id))Add("捕获目标检查通过");
            else if(msg.StartsWith("Last client disconnected") && msg.EndsWith(id.ToString()!))Add("重连等待已结束");
            else if(msg=="SERVER_GONE "+id)Issue("原 Sunshine 进程已退出，正在结束本次会话");
            else if(msg=="RESTORE_UNCONFIRMED "+id){
                clients=null;
                Issue("未确认恢复成功，请刷新总览核对待恢复记录");
            }
            else if(msg.StartsWith("STOP worker="))Issue(msg.Contains("timeout=True")?
                "工作进程响应超时，守护进程已请求中止":"守护进程已请求中止工作进程");
            else if(msg.StartsWith("EXIT ") && int.TryParse(msg.AsSpan(5),out int exit) && exit!=0)
                Issue("工作进程异常退出");
            else if(msg.Contains("No independent route accepted"))Issue("Windows 拒绝扩展模式");
            else if(msg.Contains("Sunshine capture target mismatch"))Issue("捕获目标不符");
        }
        if(events.Count>10){
            // Reserve a slot for the earliest issue if the tail would hide it.
            if(firstIssue>0 && firstIssue<events.Count-8)
                events=[events[0],"首次异常  "+events[firstIssue],"…",..events.TakeLast(7)];
            else events=[events[0],"…",..events.TakeLast(8)];
        }
        return new(id,clients,restored,events.ToArray()){Request=request};
    }
}

public sealed record StreamRequest(int Width,int Height,int Fps,int HostReadyMs)
{
    public bool MatchesAspect(DisplayProfile desktop)
    {
        double ratio=(double)Width*desktop.Height/(Height*(double)desktop.Width);
        return Math.Abs(ratio-1)<=.01;
    }
    public string Describe(DisplayProfile desktop)
    {
        var info=$"客户端启动请求 {Width} × {Height} · {Fps} fps";
        return MatchesAspect(desktop)?info:
            info+"。与桌面比例不同，若有黑边请调整 Moonlight 分辨率并重连。";
    }
}
