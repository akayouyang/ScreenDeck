using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ScreenDeck.Display;
using ScreenDeck.Core;
using ScreenDeck.Sunshine;

namespace ScreenDeck.App;

internal record State(bool Ready, Guid? Pending, int Present, bool Managed, string Driver,
    bool Server, string Integration, string Config, MonitorPath[] Screens, string Gpu)
{
    public bool? CaptureMatches {get;init;}
    public string CaptureNote=>CaptureMatches switch{
        true=>"Sunshine 输出设置与虚拟屏预测标识一致，实际画面请在客户端核对。",
        false=>"Sunshine 输出设置与虚拟屏不符。请先退出串流，在 Sunshine 核对输出屏幕后重连。",
        _=>"无法核对 Sunshine 输出目标，请检查输出设置及设备识别状态。"
    };
    public IReadOnlyDictionary<string,int?> Scales {get;init;}=new Dictionary<string,int?>();
    public string Actual(MonitorPath s)=>Describe(s)+"    "+
        (Scales.GetValueOrDefault(s.Path) is int scale?$"{scale}%":"缩放未知");
    public bool Allows(string action)=>action switch
    {
        "start"=>Driver=="就绪" && Pending==null && Present==0 && !Ready,
        "backup"=>Pending==null && Present==0 && !Ready,
        "stop" or "switch"=>Ready && Pending!=null && !Managed && Present==1,
        "recover"=>!Ready && Pending!=null && Present==0,
        _=>false
    };
    public string Summary => $"驱动 {Driver}    虚拟屏 {Present}    待恢复记录 {(Pending.HasValue?"有":"无")}\n"+
        $"Sunshine {(Server?"运行中":"未运行")}    入口 {Integration}\n{Gpu}\n"+
        string.Join("\n",Screens.Select(Actual));
    public static string Describe(MonitorPath s) =>
        $"{s.Name}    {s.Width} × {s.Height}    {(s.Denominator==0?"未知":((double)s.Numerator/s.Denominator).ToString("0.###"))} Hz    ({s.X}, {s.Y})";
}

internal static class Backend
{
    public static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ScreenDeck");
    static readonly string Agent=Path.Combine(Root,"runtime-m2-session","ScreenDeck.Agent.exe");

    public static async Task<string> Run(params string[] args)
    {
        var info=new ProcessStartInfo(Agent){UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in args) info.ArgumentList.Add(arg);
        Process Launch()
        {
            try{return Process.Start(info) ?? throw new IOException("无法启动 Agent");}
            catch(System.ComponentModel.Win32Exception ex) when(ex.NativeErrorCode is 2 or 3){
                throw new IOException("找不到 ScreenDeck.Agent.exe。请核对本机安装目录和版本。",ex);
            }
            catch(System.ComponentModel.Win32Exception ex) when(ex.NativeErrorCode==5){
                throw new IOException("当前账户不能启动 Agent。请检查安装目录的访问权限。",ex);
            }
        }
        using var process=Launch();
        var output=process.StandardOutput.ReadToEndAsync();
        var error=process.StandardError.ReadToEndAsync();
        Task finished=Task.WhenAll(process.WaitForExitAsync(),output,error);
        if(args is ["status-json"] or ["probe"]){
            try{await finished.WaitAsync(TimeSpan.FromSeconds(15));}
            catch(TimeoutException ex){
                // Stop waiting, never terminate an Agent or any child here.
                _=finished.ContinueWith(t=>{_=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
                throw new IOException("等待 Agent 状态超时。请检查驱动和 Agent 日志，稍后再刷新。",ex);
            }
        }else await finished;
        var result=(await output).Trim();
        if(process.ExitCode!=0){
            string details=(await error).Trim()+"\n"+result;
            string hint=LogAdvice.Explain(details);
            string label=hint.StartsWith("近期记录提示",StringComparison.Ordinal)?hint:
                details.Contains("Session or rollback already active")?"已有活动会话或待恢复记录，请核对总览。":
                details.Contains("Stop incomplete") || details.Contains("No confirmed shutdown")?
                    "未确认会话退出，请核对待恢复记录和虚拟屏数量。":
                details.Contains("Agent running")?"守护进程仍在运行，请稍后刷新。":
                details.Contains("Duplicate, renamed or unowned app")?"Sunshine 入口重复或归属不明，请保留原配置并检查应用清单。":
                details.Contains("Managed entry changed")?"入口内容已变动，请在集成页预览修复差异。":
                $"Agent 返回 {process.ExitCode}，请在诊断中心查看 Agent 日志。";
            throw new IOException(label+"\n"+details);
        }
        return result;
    }

    public static async Task<State> Read()
    {
        var sample=HostStatus.Read(await Run("status-json"));
        var screens=sample.Screens;
        var (ready,pending,present,managed)=sample.Session;
        string config="",integration;
        bool? matches=null;
        try
        {
            var sun=SunshineFiles.Detect();
            config=sun.Root;
            var bytes=File.ReadAllBytes(sun.Apps);
            integration=bytes.SequenceEqual(AppCatalog.Edit(bytes,Agent,"install")) ? "已安装" : "未安装";
            var target=sun.Output();
            if(ready && managed){
                var output=screens.Single(s=>s.Parsec);
                try{matches=OutputIdentity.Predict(output.Path)==target;}
                catch(Exception err) when(err is IOException or UnauthorizedAccessException or
                    ArgumentException or System.Security.SecurityException){matches=null;}
            }
        }
        catch(Exception ex) {integration="需检查"; config+="\n"+ex.Message;}
        var processes=Process.GetProcessesByName("sunshine");
        foreach(var p in processes) p.Dispose();
        string driver="未检测";
        if(!pending.HasValue && present==0)
        {
            try { driver=(await Run("probe")).Contains("Driver Ready")?"就绪":"需检查"; }
            catch(IOException) { driver="需检查"; }
        }
        else if (ready) driver="使用中";
        return new(ready,pending,present,managed,driver,
            processes.Length>0,integration,config,screens,Gpu()){CaptureMatches=matches,Scales=screens.DistinctBy(s=>s.Path).ToDictionary(s=>s.Path,TabletScale.EffectivePercent)};
    }

    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Device
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Description;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Key;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern bool EnumDisplayDevices(string? device,int index,ref Device data,int flags);
    static string Gpu()
    {
        var d=new Device{Size=Marshal.SizeOf<Device>()};
        for(int i=0;EnumDisplayDevices(null,i,ref d,0);i++)
            if((d.Flags&4)!=0) return d.Description;
        return "主屏显卡未知";
    }

    static string[] LogWindow(string path,int limit,bool completeOnly)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        int size=(int)Math.Min(stream.Length,limit);
        long start=stream.Length-size;
        stream.Position=start;
        var bytes=new byte[size];
        stream.ReadExactly(bytes);
        string text=Encoding.UTF8.GetString(bytes);
        if(start>0){
            int first=text.IndexOf('\n');
            if(first<0)return [];
            text=text[(first+1)..];
        }
        if(completeOnly)text=text[..(text.LastIndexOf('\n')+1)];
        return text.TrimEnd('\r','\n').Split('\n',StringSplitOptions.RemoveEmptyEntries);
    }

    public static SessionTrace Recent()
    {
        try{
            var files=Directory.GetFiles(Root,"agent-*.log").OrderDescending().Take(2).ToArray();
            if(files.Length==0)return SessionTrace.Empty;
            var latest=LogWindow(files[0],262144,true);
            if(files.Length==1)return SessionTrace.Parse(latest);
            string[] previous;
            try{previous=LogWindow(files[1],262144,true);}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){previous=[];}
            return SessionTrace.Parse(previous.Concat(latest));
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return SessionTrace.Empty;}
    }

    public static string Tail(bool sunshine)
    {
        var path=sunshine ? SunshineFiles.Detect().Log : Directory.GetFiles(Root,"agent-*.log").OrderDescending().FirstOrDefault();
        if(path==null)throw new FileNotFoundException();
        return string.Join("\n",LogWindow(path,65536,false).TakeLast(70).Select(line=>line.TrimEnd('\r')));
    }
}
