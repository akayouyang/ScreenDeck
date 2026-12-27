using Microsoft.Win32;
using ScreenDeck.Core;
using ScreenDeck.Display;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ScreenDeck.App;

public partial class MainWindow
{
    static string Guidance(State s)=>s is {Ready:true,Managed:true} && s.CaptureMatches!=true?s.CaptureNote:
        s.Managed?"从 Moonlight 退出应用可结束串流。":
        s.Ready?"手动屏可配合 Desktop 使用。切换到 ScreenDeck 入口前，请退出 Desktop，再释放虚拟屏。":
        s.Allows("recover")?"请先确认没有活动会话，再恢复待处理布局。":
        s.Present>0?"已检测到其他虚拟屏，请检查占用情况。":
        s.Driver!="就绪"?"请在诊断中心核对 Parsec 虚拟显示驱动。":
        !s.Server || s.Integration!="已安装"?"手动模式可用，串流前请检查 Sunshine 集成。":
        "使用 Moonlight 的 ScreenDeck 入口时会自动创建虚拟屏，无需手动创建。";

    MainWindow? practice;
    bool introduced;
    void OpenLayoutPractice(object sender,RoutedEventArgs e)
    {
        if(OfflinePreview || busy)return;
        if(practice!=null){
            if(practice.WindowState==WindowState.Minimized)practice.WindowState=WindowState.Normal;
            practice.Activate();
            return;
        }
        var window=new MainWindow{Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        window.ConfigureDemo();
        window.Closed+=(_,_)=>practice=null;
        window.Show();
        practice=window;
    }

    void OpenIntegrationGuide(object sender,RoutedEventArgs e)=>Nav.SelectedIndex=2;

    void UpdateFirstStep(State s)
    {
        var check=CheckConnection(s);
        FirstStep.Text=choice.Warning??(s.Ready && s.Managed?ConnectionAdvice(s):check.Advice);
        if(!introduced){
            introduced=true;
            GettingStarted.IsExpanded=!choice.Valid || check.Code() is
                HealthCode.Driver or HealthCode.Server or HealthCode.Entry or HealthCode.Mode;
        }
    }

    void UpdateOverview(State s)
    {
        var good=new SolidColorBrush(Color.FromRgb(100,226,193));
        var warn=Brushes.LightSalmon;
        Hero.Text=s.Ready?(s.Managed?"串流屏已就绪":"手动虚拟屏运行中"):
            s.Pending.HasValue?"布局待核对":s.Present>0?"检测到其他虚拟屏":
            s.Driver!="就绪"?"驱动待检查":s.Server && s.Integration=="已安装"?"等待连接":"手动模式可用";
        HealthDot.Fill=s.Ready || s.Allows("start")?good:warn;
        if(s.Ready && s.Managed && s.CaptureMatches!=true){
            Hero.Text=s.CaptureMatches==false?"捕获目标不符":"捕获目标待核对";
            Hero.ToolTip=s.CaptureNote;
            HealthDot.Fill=warn;
        }
        DriverValue.Text=s.Driver;
        DriverValue.Foreground=s.Driver is "就绪" or "使用中"?good:warn;
        ServerValue.Text=s.Server?"运行中":"未运行";
        ServerValue.Foreground=s.Server?good:warn;
        LayoutValue.Text=s.Ready?"会话中":s.Pending.HasValue?"待恢复":s.Present>0?"需核对":"无待恢复记录";
        LayoutValue.Foreground=s.Ready?Brushes.LightSkyBlue:s.Pending.HasValue||s.Present>0?warn:good;
        Summary.Text=$"主屏显卡    {s.Gpu}\n串流入口    {s.Integration}     ·     虚拟屏 {s.Present} 台\n"+
            string.Join("\n",s.Screens.Select(x=>(x.Parsec?"虚拟屏":x.X==0&&x.Y==0?"主屏":"扩展屏")+"    "+s.Actual(x)));
    }

    int displayEpoch;
    void DisplayChanged(object? sender,EventArgs args)
    {
        if(smoke || Dispatcher.HasShutdownStarted)return;
        Dispatcher.InvokeAsync(async ()=>{
            int epoch=++displayEpoch;
            await Task.Delay(2400);
            while(epoch==displayEpoch && IsLoaded && busy)await Task.Delay(400);
            if(epoch!=displayEpoch || !IsLoaded)return;
            lastHostRead=null;
            if(IsVisible && WindowState!=WindowState.Minimized && Nav.SelectedIndex is 0 or 4 or 5)
                await Perform(UpdateState);
            else Notice.Text="显示布局已变化，请刷新状态。";
        });
    }

    // Render without opening a window, starting the Agent or reading system settings.
    internal void RenderPreview()
    {
        var panel=new MonitorPath("mock","LG ULTRAGEAR","DISPLAY1",0,0,2560,1440,164958,1000,1);
        var idle=new State(false,null,0,false,"就绪",true,"已安装","",new[]{panel},"NVIDIA GeForce RTX 4070 Laptop GPU");
        var active=idle with {Ready=true,Managed=true,Present=1,Pending=Guid.NewGuid(),Driver="使用中",Scales=new Dictionary<string,int?>{{"mock",125},{"mock2",125}},
            Screens=new[]{panel,new MonitorPath("mock2","ParsecVDA","DISPLAY2",-784,264,784,1176,144,1,1)}};
        var view=(FrameworkElement)Content;
        foreach(var sample in new[]{idle,active,idle with {Pending=Guid.NewGuid(),Driver="未检测"}}){
            streamMode=sample.Ready?DisplayProfile.Seamless:DisplayProfile.Pad5;
            state=sample;
            UpdateOverview(sample);
            trace=sample.Managed?new SessionTrace(sample.Pending,1,false,["12:00:00     模拟会话"]){Request=new(1248,1872,60,9230)}:SessionTrace.Empty;
            ShowTrace();
            SetMode(saved);
            ModeStatus();
            Recover.IsEnabled=sample.Allows("recover");
            Backup.IsEnabled=sample.Allows("backup");
            Notice.Text=Guidance(sample);
            if(Start.IsEnabled!=sample.Allows("start") || Stop.IsEnabled || Recover.IsEnabled!=sample.Allows("recover"))
                throw new IOException("Unsafe overview actions");
            RenderPage(sample.Ready?"active.png":sample.Pending.HasValue?"recovery.png":"overview.png",
                sample.Ready?new Size(924,600):new Size(1024,718));
        }
        state=idle;
        UpdateOverview(idle);
        ShowTrace();
        choice=new(DisplayProfile.Seamless,"串流预设损坏或缺失，可从上次备份修复。",true);
        ModeStatus();
        Recover.IsEnabled=false;
        Backup.IsEnabled=true;
        Notice.Text="模拟损坏预设，原文件尚未修改";
        if(!RepairStream.IsEnabled || RepairStream.Visibility!=Visibility.Visible || SeamButton.IsEnabled ||
           RotateTablet.IsEnabled || Density.IsEnabled)throw new IOException("Damaged preset safety check failed");
        RenderPage("repair.png",new Size(1024,718));
        choice=new(DisplayProfile.MatchedLandscape);
        streamMode=DisplayProfile.MatchedLandscape;
        ModeStatus();
        Recover.IsEnabled=false;
        Backup.IsEnabled=true;
        if(DeviceBadge.Text!="横屏" || !SelectedMode.Text.Contains("1872 × 1248") ||
           RotateTablet.Content.ToString()!="切换至竖屏")throw new IOException("Invalid automatic orientation");
        Notice.Text="自动连接使用 1872 × 1248，手动预设不变。";
        RenderPage("tablet.png",new Size(1024,718));
        streamMode=DisplayProfile.Seamless;
        ModeStatus();
        if(!SeamButton.IsEnabled || SeamButton.Content.ToString()!="切换至高清" ||
           !SelectedMode.Text.Contains("784 × 1176"))throw new IOException("Invalid seamless preview");
        Notice.Text="下次串流使用无缝竖屏，位于主屏左侧，下沿对齐。";
        RenderPage("seamless.png",new Size(1024,718));
        streamMode=DisplayProfile.Pad5;
        Nav.SelectedIndex=1;
        MapStatus.Text="1 台活动   ·   0 台虚拟";
        Displays.Text="主屏    "+State.Describe(panel);
        Notice.Text="手动模式预览    ·    Sunshine 保持竖屏";
        Landscape(this,new RoutedEventArgs());
        if(Selection!=DisplayProfile.Pad5Landscape || !ModeNote.Text.Contains("创建可能失败"))
            throw new IOException("Missing landscape fallback");
        catalog.Add(DisplayProfile.Pad5Landscape,false);
        Landscape(this,new RoutedEventArgs());
        if(!ModeHint.Text.Contains("Parsec 已配置") || saved!=DisplayProfile.Pad5 || DeviceBadge.Text!="竖屏")
            throw new IOException("Landscape selection failed");
        RenderPage("landscape.png",new Size(1024,718));
        Vivo(this,new RoutedEventArgs());
        if(Selection!=DisplayProfile.Pad5 || DeviceBadge.Text!="竖屏")throw new IOException("Portrait selection failed");

        streamMode=DisplayProfile.Seamless;
        state=idle with {Scales=new Dictionary<string,int?>{{"mock",125}}};
        catalog.Add(DisplayProfile.Seamless,true);
        catalog.Add(DisplayProfile.MatchedPortrait,false);
        Nav.SelectedIndex=5;
        Notice.Text="布局校准预览    ·    拖动不会改变桌面";
        RenderPage("dock.png",new Size(1024,768));
        if(!DockReadout.Text.Contains("(-784, 264)") || DockCanvas.Children.Count!=2)
            throw new IOException("Dock geometry failed: "+DockReadout.Text);
        if(!Suggestions.Text.Contains("784 × 1176") || !Suggestions.Text.Contains("1248 × 1872"))
            throw new IOException("Recommendations failed");
        RenderPage("sizes.png",new Size(1024,1060));
        draft=draft.Snap(710,170,streamMode);
        PixelView.IsChecked=true;
        RenderPage("dock-right.png",new Size(924,640));
        if(!DockReadout.Text.Contains("(2560, 132)") || !SaveDock.IsEnabled)
            throw new IOException("Snap failed: "+DockReadout.Text);

        Nav.SelectedIndex=4;
        var token=Guid.NewGuid();
        trace=SessionTrace.Parse(new[]{$"SESSION {token} managed x","EXTENDED",$"STREAM_REQUEST {token} 1248 1872 60 9230",$"CLIENTS {token} 1",
            $"CLIENTS {token} 0",$"RESTORED applied=False id={token}"}
            .Select((line,i)=>$"2026-12-26 11:00:{i:00}.000 +08:00 [INF] {line}"));
        ShowTrace();
        Diagnosis.Text=CheckConnection(idle).Advice;
        var safe=StatusReport(idle);
        if(safe.Contains("NVIDIA") || safe.Contains("mock") || safe.Contains("LG ULTRAGEAR") ||
           safe.Contains(token.ToString()))throw new IOException("Unredacted diagnostic data");
        Logs.Text=safe;
        LogHint.Text="报告预览    ·    模拟数据";
        Notice.Text="模拟会话    ·    原布局已恢复";
        if(!Timeline.Text.Contains("客户端已断开"))throw new IOException("Timeline failed");
        RenderPage("history.png",new Size(1024,770));

        ConfigureDemo();
        RenderPage("demo.png",new Size(840,1020));
        if(!OfflinePreview || Sidebar.IsVisible || hostPanel?.Path!="demo")throw new IOException("Demo isolation failed");
        draft=draft with {OffsetMm=-6};
        SaveProfile(this,new RoutedEventArgs());
        SelectDock(1);
        SelectDock(0);
        if(draft.OffsetMm!=-6)throw new IOException("Demo memory save failed");
        draft=draft with {OffsetMm=8};
        SaveProfile(this,new RoutedEventArgs());
        PreviewLastDock(this,new RoutedEventArgs());
        if(draft.OffsetMm!=-6 || original.OffsetMm!=8)throw new IOException("Demo backup preview failed");

        view=new ReferenceCard(DockProfile.Default,2560,1440);
        RenderPage("ruler.png",new Size(920,420));
        view=new ReferenceCard(DockProfile.Default with {Edge=DockEdge.Top},2560,1440);
        RenderPage("ruler-vertical.png",new Size(600,780));

        void RenderPage(string path,Size size){
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);
            bitmap.Render(view);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file=File.Create(path);
            encoder.Save(file);
        }
    }
}
