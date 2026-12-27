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
        using var process=Process.Start(info) ?? throw new IOException("无法启动 Agent");
        var output=process.StandardOutput.ReadToEndAsync();
        var error=process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var result=(await output).Trim();
        if(process.ExitCode!=0) throw new IOException($"Agent 返回 {process.ExitCode}    {(await error).Trim()}\n{result}");
        return result;
    }

    public static async Task<State> Read()
    {
        var sample=HostStatus.Read(await Run("status-json"));
        var screens=sample.Screens;
        var (ready,pending,present,managed)=sample.Session;
        string config="",integration;
        try
        {
            var sun=SunshineFiles.Detect();
            config=sun.Root;
            var bytes=File.ReadAllBytes(sun.Apps);
            integration=bytes.SequenceEqual(AppCatalog.Edit(bytes,Agent,"install")) ? "已安装" : "未安装";
            _=sun.Output();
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
            processes.Length>0,integration,config,screens,Gpu()){Scales=screens.DistinctBy(s=>s.Path).ToDictionary(s=>s.Path,TabletScale.EffectivePercent)};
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

    public static SessionTrace Recent()
    {
        try{
            var files=Directory.GetFiles(Root,"agent-*.log").OrderDescending().Take(2).Reverse();
            return SessionTrace.Parse(files.SelectMany(path=>{
                using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                stream.Position=Math.Max(0,stream.Length-262144);
                using var reader=new StreamReader(stream,Encoding.UTF8);
                return reader.ReadToEnd().Split('\n');
            }));
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return SessionTrace.Empty;}
    }

    public static string Tail(bool sunshine)
    {
        var path=sunshine ? SunshineFiles.Detect().Log : Directory.GetFiles(Root,"agent-*.log").OrderDescending().First();
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        stream.Position=Math.Max(0,stream.Length-65536);
        using var reader=new StreamReader(stream,Encoding.UTF8);
        return string.Join("\n",reader.ReadToEnd().Split('\n').TakeLast(70));
    }
}
