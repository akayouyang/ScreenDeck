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
    static string Guidance(State s)=>s.Managed?"从 Moonlight 退出应用可结束串流。":
        s.Ready?"手动屏可配合 Desktop 使用。切换到 ScreenDeck 入口前，请退出 Desktop，再释放虚拟屏。":
        s.Allows("recover")?"请先确认没有活动会话，再恢复待处理布局。":
        s.Present>0?"已检测到其他虚拟屏，请检查占用情况。":
        s.Driver!="就绪"?"请在诊断中心核对 Parsec 虚拟显示驱动。":
        !s.Server || s.Integration!="已安装"?"手动模式可用，串流前请检查 Sunshine 集成。":
        "使用 Moonlight 的 ScreenDeck 入口时会自动创建虚拟屏，无需手动创建。";

    void UpdateOverview(State s)
    {
        var good=new SolidColorBrush(Color.FromRgb(100,226,193));
        var warn=Brushes.LightSalmon;
        Hero.Text=s.Ready?(s.Managed?"串流会话运行中":"手动虚拟屏运行中"):
            s.Pending.HasValue?"布局待核对":s.Present>0?"检测到其他虚拟屏":
            s.Driver!="就绪"?"驱动待检查":s.Server && s.Integration=="已安装"?"等待连接":"手动模式可用";
        HealthDot.Fill=s.Ready || s.Allows("start")?good:warn;
        DriverValue.Text=s.Driver;
        DriverValue.Foreground=s.Driver is "就绪" or "使用中"?good:warn;
        ServerValue.Text=s.Server?"运行中":"未运行";
        ServerValue.Foreground=s.Server?good:warn;
        LayoutValue.Text=s.Ready?"会话中":s.Pending.HasValue?"待恢复":s.Present>0?"需核对":"无待恢复记录";
        LayoutValue.Foreground=s.Ready?Brushes.LightSkyBlue:s.Pending.HasValue||s.Present>0?warn:good;
        Summary.Text=$"主屏显卡    {s.Gpu}\n串流入口    {s.Integration}     ·     虚拟屏 {s.Present} 台\n"+
            string.Join("\n",s.Screens.Select(x=>(x.Parsec?"虚拟屏":x.X==0&&x.Y==0?"主屏":"扩展屏")+"    "+State.Describe(x)));
    }

    int displayEpoch;
    void DisplayChanged(object? sender,EventArgs args)
    {
        if(smoke || Dispatcher.HasShutdownStarted)return;
        Dispatcher.InvokeAsync(async ()=>{
            int epoch=++displayEpoch;
            await Task.Delay(2400);
            if(epoch!=displayEpoch || !IsLoaded || busy)return;
            if(IsVisible && WindowState!=WindowState.Minimized && Nav.SelectedIndex==0)
                await Perform(UpdateState);
            else Notice.Text="显示布局已变化，请刷新状态。";
        });
    }

    // Render without opening a window, starting the Agent or reading system settings.
    internal void RenderPreview()
    {
        var panel=new MonitorPath("mock","LG ULTRAGEAR","DISPLAY1",0,0,2560,1440,164958,1000,1);
        var idle=new State(false,null,0,false,"就绪",true,"已安装","",new[]{panel},"NVIDIA GeForce RTX 4070 Laptop GPU");
        var active=idle with {Ready=true,Managed=true,Present=1,Pending=Guid.NewGuid(),Driver="使用中",
            Screens=new[]{panel,new MonitorPath("mock2","ParsecVDA","DISPLAY2",2560,0,2064,3096,144,1,1)}};
        var view=(FrameworkElement)Content;
        foreach(var sample in new[]{idle,active,idle with {Pending=Guid.NewGuid(),Driver="未检测"}}){
            state=sample;
            UpdateOverview(sample);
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
