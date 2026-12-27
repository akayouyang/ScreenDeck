using ScreenDeck.Core;
using ScreenDeck.Display;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using ScreenDeck.Sunshine;

namespace ScreenDeck.App;

public partial class MainWindow
{
    ModeCatalog catalog=new();
    string? slotWarning;
    DisplayProfile saved=DisplayProfile.Pad5;
    bool editing;
    string? settingsWarning;
    static string SizeOf(DisplayProfile m)=>$"{m.Width} × {m.Height}";
    DisplayProfile? Selection=>ModeCatalog.TryRead(Resolution.Text,Rate.Text,out var value)?value:null;

    void SetupModes()
    {
        try {if(File.Exists(preference))saved=new ProfileStore(preference).Load();}
        catch(Exception){settingsWarning="上次预设无法读取，已临时使用 vivo 竖屏。";}
        SetMode(saved);
        var descriptor=DependencyPropertyDescriptor.FromProperty(ComboBox.TextProperty,typeof(ComboBox))!;
        descriptor.AddValueChanged(Resolution,(_,_)=>RefreshRates(true));
        descriptor.AddValueChanged(Rate,(_,_)=>ModeStatus());
    }

    void SetMode(DisplayProfile value)
    {
        editing=true;
        Resolution.ItemsSource=catalog.Modes.Append(saved).Append(value).Select(SizeOf).Distinct().ToArray();
        Resolution.Text=SizeOf(value);
        Rate.Text=value.Hz.ToString();
        editing=false;
        RefreshRates(false);
    }

    void RefreshRates(bool choose)
    {
        if(editing)return;
        if(ModeCatalog.TryRead(Resolution.Text,"60",out var shape))
        {
            editing=true;
            var rates=catalog.Rates(shape!.Width,shape.Height);
            string old=Rate.Text;
            Rate.ItemsSource=rates.Select(r=>r.ToString()).ToArray();
            Rate.Text=choose && rates.Length!=0 && (!uint.TryParse(old,out var f) || !rates.Contains(f))
                ? rates[0].ToString():old;
            editing=false;
        }
        ModeStatus();
    }

    Guid? switchOwner;
    async Task<bool> RequestMode(State before,DisplayProfile target)
    {
        if(before.Pending is not Guid id || !before.Ready || before.Present!=1)
            throw new IOException("未找到可切换的独立会话。");
        var prior=before.Screens.Single(p=>p.Parsec);
        switchOwner=id;
        SwitchOutcome.Visibility=Visibility.Visible;
        SwitchOutcome.Text=$"切换中    {prior.Width}×{prior.Height} → {target}";
        Notice.Text=SwitchOutcome.Text;
        bool accepted=false;
        string? error=null;
        try{accepted=await ModePipe.Request(id,target);}
        catch(Exception ex) when(ex is IOException or OperationCanceledException or TimeoutException or UnauthorizedAccessException){
            error=ex is TimeoutException or OperationCanceledException?"响应超时":"未收到有效回复";
        }
        SwitchOutcome.Text="正在重新读取实际输出…";
        await UpdateState();
        if(state is not {Ready:true,Present:1} current || current.Pending!=id || current.Managed!=before.Managed){
            SwitchOutcome.Visibility=Visibility.Collapsed;
            Notice.Text="会话已变化，无法归属切换结果，请核对当前屏幕。";
            return false;
        }
        var actual=current.Screens.Single(p=>p.Parsec);
        bool sameDevice=string.Equals(prior.Path,actual.Path,StringComparison.OrdinalIgnoreCase);
        var oldScale=before.Scales.GetValueOrDefault(prior.Path);
        var newScale=current.Scales.GetValueOrDefault(actual.Path);
        int? goal=!current.Managed?null:target.IsHd?200:target==DisplayProfile.Seamless?125:null;
        bool scaleConflict=goal.HasValue && newScale.HasValue && goal!=newScale;
        bool wrongOutput=current.Managed && current.CaptureMatches==false;
        bool success=accepted && sameDevice && IsCurrent(target) && !scaleConflict && !wrongOutput;
        bool unchanged=prior==actual && oldScale.HasValue && oldScale==newScale;
        string outcome=success?"输出模式已核对":!sameDevice?"虚拟屏已变化":
            wrongOutput?"捕获目标不符，未保存新预设":
            accepted && IsCurrent(target) && scaleConflict?$"目标缩放 {goal}% 未生效，未保存新预设":
            unchanged?"当前仍为切换前的输出及缩放":"未确认切换成功，请检查诊断记录";
        string hz=actual.Denominator>0?$"{(double)actual.Numerator/actual.Denominator:0.###} Hz":"刷新率未知";
        string scale=newScale.HasValue?$"{newScale}%":"缩放未知";
        SwitchOutcome.Text=$"上次请求 {target}    ·    读取到 {actual.Width}×{actual.Height} {hz} {scale}    ·    "+
            (error==null?"":error+"，")+outcome;
        Notice.Text=SwitchOutcome.Text;
        return success;
    }

    void ModeStatus()
    {
        if(editing)return;
        var value=Selection;
        bool allowed=value!=null && state?.Allows("start")==true;
        Start.IsEnabled=CreateDisplay.IsEnabled=allowed;
        var manual=state?.Allows("switch")==true;
        CreateDisplay.Visibility=manual?Visibility.Collapsed:Visibility.Visible;
        SwitchDisplay.Visibility=manual?Visibility.Visible:Visibility.Collapsed;
        bool listed=value!=null && liveModes.Contains(value);
        SwitchDisplay.IsEnabled=manual && listed && !IsCurrent(value!);
        Stop.IsEnabled=ReleaseDisplay.IsEnabled=state?.Allows("stop")==true;
        SaveMode.IsEnabled=value!=null;
        var active=state?.Screens.FirstOrDefault(s=>s.Parsec);
        SelectedMode.Text=(active!=null?$"当前输出    {active.Width} × {active.Height}   ·   "+(active.Denominator==0?"未知":$"{(double)active.Numerator/active.Denominator:0.##} Hz")+
            (state!.Scales.GetValueOrDefault(active.Path) is int dpi?$"   ·   {dpi}%":"   ·   缩放未知"):
            "手动模式    "+(value==null?"请检查显示器设置":$"{SizeOf(value)}   ·   {value.Hz} Hz"))+
            (choice.Valid?$"\n下次串流    {streamMode.TabletLabel}   ·   {SizeOf(streamMode)}   ·   {streamMode.Hz} Hz":
                "\n下次串流    "+choice.Warning);
        uint width=active?.Width??streamMode.Width,height=active?.Height??streamMode.Height;
        UpdateTabletButtons();
        DeviceBadge.Text=width>height?"横屏":width==height?"方形":"竖屏";
        DeviceFrame.Width=width>height?106:68;
        DeviceFrame.Height=width>=height?68:106;
        Canvas.SetLeft(DeviceFrame,width>height?85:123);
        Canvas.SetTop(DeviceFrame,width>=height?42:4);
        ModeHint.Text=value==null?"请输入 320–8192 的宽和高，以及 24–240 的整数刷新率。":
            $"{(value.Width<value.Height?"竖屏":value.Width==value.Height?"方形":"横屏")}   ·   {SizeOf(value)}   ·   {value.Hz} Hz   ·   {catalog.Source(value)}"+
            (saved==value?"":"   ·   未保存");
        ModeNote.Text=state?.Managed==true?"Sunshine 正在管理虚拟屏，请从 Moonlight 退出应用。":
            manual?(!listed?"仅可切换至 Windows 为当前虚拟屏列出的组合。":
                IsCurrent(value!)?"当前虚拟屏已使用此模式。":"将在原虚拟屏上切换，验证失败时尝试恢复。"):
            slotWarning ?? settingsWarning ?? (catalog.NeedsLandscapeCheck(value)?
            "未检测到 3096 × 2064 @ 144 Hz 横屏模式。竖屏配置不能替代横屏，创建可能失败。请核对驱动后刷新，或改选竖屏。":
            catalog.MissingTabletMode(value)?"未发现对应驱动模式。请核对 Parsec 配置，或选择原生分辨率。":
            "仅用于手动创建。自动连接使用总览中的串流预设。");
    }

    void Vivo(object sender,RoutedEventArgs e)=>SetMode(DisplayProfile.Pad5);
    void Landscape(object sender,RoutedEventArgs e)=>SetMode(DisplayProfile.Pad5Landscape);

    void SavePreset(object sender,RoutedEventArgs e)
    {
        if(Selection is not {} value)return;
        try
        {
            new ProfileStore(preference).Save(value);
            saved=value;
            settingsWarning=null;
            SetMode(value);
            Notice.Text="已保存手动预设，系统显示设置未改变。";
        }
        catch(Exception ex){Notice.Text=ex.Message;}
    }

    HashSet<DisplayProfile> liveModes=[];
    bool IsCurrent(DisplayProfile p)=>state?.Screens.Any(s=>s.Parsec && s.Width==p.Width && s.Height==p.Height &&
        s.Denominator!=0 && Math.Abs((double)s.Numerator/s.Denominator-p.Hz)<0.01)==true;

    async Task LoadInventory(State current)
    {
        var data=await Task.Run(()=>{
            var inactive=new DisplayConfig().Read().Paths.GroupBy(x=>x.Path,StringComparer.OrdinalIgnoreCase)
                .Where(g=>!g.Any(x=>x.Active)).Select(g=>g.First().Label).ToArray();
            var reported=current.Screens.Where(x=>x.Parsec && !current.Screens.Any(y=>!y.Parsec && y.Source==x.Source))
                .SelectMany(DisplayModes.Enumerate).Distinct().ToArray();
            return (inactive,reported);
        });
        MapStatus.Text=$"{current.Screens.Length} 台活动   ·   {current.Present} 台虚拟";
        Inactive.Text=data.inactive.Length==0?"":"未启用    "+string.Join("、",data.inactive);
        Displays.Text=string.Join("\n",current.Screens.Select(s=>
            (s.Parsec?"虚拟屏":s.X==0 && s.Y==0?"主屏":"物理屏")+"    "+current.Actual(s)));
        // Rebuild both sources so that old sessions and removed slots do not survive refresh.
        catalog=new ModeCatalog();
        slotWarning=null;
        try {DisplayModes.ReadSlots(catalog);}
        catch(Exception ex){slotWarning="无法核对驱动预设："+ex.Message;}
        liveModes=data.reported.ToHashSet();
        foreach(var m in data.reported)catalog.Add(m,true);
        if(Selection is {} selected)SetMode(selected);
        ModeStatus();
        if(Nav.SelectedIndex==5)DrawDock();
    }

    static async Task ConfirmIdle()
    {
        foreach(var name in new[]{"parsecd","parsec","parsecvdd"})
        {
            var ps=Process.GetProcessesByName(name);
            foreach(var p in ps)p.Dispose();
            if(ps.Length>0)throw new IOException("检测到其他 Parsec 进程，已取消。");
        }
        await ConfirmSunshineIdle();
    }

    static async Task ConfirmSunshineIdle()
    {
        var processes=Process.GetProcessesByName("sunshine");
        foreach(var p in processes)p.Dispose();
        if(processes.Length==0)return;
        var config=SunshineFiles.Detect();
        var match=Regex.Match(await File.ReadAllTextAsync(config.Config),@"(?m)^\s*port\s*=\s*(\d+)");
        int port=47989;
        if(match.Success && (!int.TryParse(match.Groups[1].Value,out port) || port is <1 or >65535))
            throw new IOException("Sunshine 端口无效，请核对配置中的 port。");
        using var client=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false})
            {Timeout=TimeSpan.FromSeconds(3)};
        XElement? status;
        try{
            status=XDocument.Parse(await client.GetStringAsync($"http://127.0.0.1:{port}/serverinfo")).Root;
        }catch(OperationCanceledException error){
            throw new IOException("Sunshine 状态读取超时，无法确认空闲。请等待服务就绪后再试。",error);
        }catch(HttpRequestException error){
            throw new IOException($"无法通过本机端口 {port} 核对 Sunshine。请检查服务和端口设置。",error);
        }catch(System.Xml.XmlException error){
            throw new IOException("无法识别 Sunshine 状态响应，未确认服务空闲。",error);
        }
        if(status?.Element("currentgame")==null || status.Element("state")==null)
            throw new IOException("Sunshine 响应缺少会话状态，已停止操作。");
        if(status?.Element("currentgame")?.Value!="0" || status.Element("state")?.Value!="SUNSHINE_SERVER_FREE")
            throw new IOException("Sunshine 存在活动或暂停的会话，请先退出串流。");
    }
}
