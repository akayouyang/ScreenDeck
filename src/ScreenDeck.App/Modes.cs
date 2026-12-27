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
            $"\n串流预设    {streamMode.TabletLabel}   ·   {SizeOf(streamMode)}   ·   {streamMode.Hz} Hz";
        if(!choice.Valid)SelectedMode.Text=choice.Warning;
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
        var processes=Process.GetProcessesByName("sunshine");
        foreach(var p in processes)p.Dispose();
        if(processes.Length==0)return;
        var config=SunshineFiles.Detect();
        var match=Regex.Match(await File.ReadAllTextAsync(config.Config),@"(?m)^\s*port\s*=\s*(\d+)");
        int port=match.Success?int.Parse(match.Groups[1].Value):47989;
        using var client=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false})
            {Timeout=TimeSpan.FromSeconds(3)};
        var status=XDocument.Parse(await client.GetStringAsync($"http://127.0.0.1:{port}/serverinfo")).Root;
        if(status?.Element("currentgame")?.Value!="0" || status.Element("state")?.Value!="SUNSHINE_SERVER_FREE")
            throw new IOException("Sunshine 存在活动或暂停的会话，请先退出串流。");
    }
}
