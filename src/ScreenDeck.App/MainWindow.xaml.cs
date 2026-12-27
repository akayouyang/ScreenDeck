using Microsoft.Win32;
using ScreenDeck.Core;
using ScreenDeck.Sunshine;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ScreenDeck.App;

public partial class MainWindow : Window
{
    State? state;
    SessionTrace trace=SessionTrace.Empty;
    bool loadingTrace;

    async Task RefreshTrace()
    {
        if(loadingTrace || OfflinePreview)return;
        loadingTrace=true;
        try{
            trace=await Task.Run(Backend.Recent);
            ShowTrace();
        }finally{loadingTrace=false;}
    }
    void ShowTrace(){
        Timeline.Text=trace.Summary;
        SessionHint.Text=trace.Connection(state?.Pending,state?.Managed==true);
        if(state?.Managed==true && trace.VideoNote(state.Pending,TabletMode()) is string requested)
            SessionHint.Text+="\n"+requested;
        SessionHint.Visibility=SessionHint.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
    }
    readonly string preference=Path.Combine(Backend.Root,"manual.json");
    readonly bool smoke=Environment.GetCommandLineArgs().Contains("--check-ui");
    bool busy;

    public MainWindow()
    {
        InitializeComponent();
        VersionLabel.Text=$"v{typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}    ·    x64";
        Nav.SelectedIndex=0;
        Loaded+=async (_,_)=>{
            if(OfflinePreview)return;
            await Perform(InitializeHost);
        };
        Closing+=(_,e)=>{if(busy && !smoke)e.Cancel=true;};
    }

    async Task InitializeHost()
    {
        SetupTray();
        SetupModes();
        await UpdateState();
        if(smoke) await CheckPages();
        else{
            var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(4)};
            timer.Tick+=async (_,_)=>{
                if(IsVisible && WindowState!=WindowState.Minimized && !busy &&
                   (Nav.SelectedIndex==4 || (Nav.SelectedIndex==0 && state?.Managed==true)))await RefreshTrace();
            };
            Closed+=(_,_)=>timer.Stop();
            timer.Start();
        }
    }

    async Task Perform(Func<Task> action)
    {
        if(busy)return;
        busy=true;
        Activity.Visibility=Visibility.Visible;
        Notice.Foreground=Brushes.LightSkyBlue;
        IsEnabled=false;
        Notice.Text="正在读取本机状态…";
        try { await action(); }
        catch(Exception e)
        {
            Notice.Foreground=Brushes.LightSalmon;
            Notice.Text=e.Message.Split('\n')[0];
            Notice.ToolTip=e.Message;
            Start.IsEnabled=CreateDisplay.IsEnabled=SwitchDisplay.IsEnabled=Stop.IsEnabled=ReleaseDisplay.IsEnabled=Backup.IsEnabled=Recover.IsEnabled=false;
            if(smoke) {File.WriteAllText("ui-error.txt",e.ToString());Application.Current.Shutdown(1);}
        }
        finally { busy=false; IsEnabled=true; Activity.Visibility=Visibility.Collapsed; }
    }

    async Task UpdateState()
    {
        State current;
        try{current=await Task.Run(Backend.Read);}
        catch{
            state=null;
            Hero.Text="主机状态待核对";
            Hero.ToolTip="无法获取一致的显示状态，请稍后刷新。";
            Summary.Text="状态读取失败，已暂停会话操作。";
            Diagnosis.Text=Summary.Text;
            SelectedMode.Text=Displays.Text=Inactive.Text=MapStatus.Text=Timeline.Text="";
            LayoutMap.Children.Clear();
            InvalidatePlan();
            SessionHint.Text=DriverValue.Text=ServerValue.Text=LayoutValue.Text="未知";
            DockPage.IsEnabled=RepairStream.IsEnabled=SeamButton.IsEnabled=RotateTablet.IsEnabled=Density.IsEnabled=false;
            previewReport=null;
            throw;
        }
        Hero.ToolTip=null;
        choice=streamStore.Inspect();
        streamMode=choice.Mode;
        state=current;
        UpdateDockPanel();
        UpdateOverview(current);
        await RefreshTrace();
        Displays.Text=string.Join("\n",current.Screens.Select(State.Describe));
        Sun.Text=$"Sunshine    {(current.Server?"运行中":"未运行")}     ·     入口{current.Integration}\n{current.Config}";
        Automation.Text=$"入口{current.Integration}   ·   {(current.Managed?"Sunshine 正在管理虚拟屏":current.Ready?"手动会话运行中":"未检测到托管会话")}";
        await LoadInventory(current);
        await ReadGraphics(current);
        if(previewReport!=null){
            previewReport=null;
            Logs.Clear();
            LogHint.Text="状态已更新，点击预览报告查看当前快照。";
        }
        Stop.IsEnabled=current.Allows("stop");
        Backup.IsEnabled=current.Allows("backup");
        Recover.IsEnabled=current.Allows("recover");
        Diagnosis.Text=(choice.Warning??CheckConnection(current).Advice)+"\n"+current.Summary+"\n"+(current.Managed?"退出串流请使用 Moonlight。":
            current.Allows("recover")?"存在待恢复记录，请先确认没有活动会话。":"可导出状态摘要，报告不含原始日志和设备路径。");
        await ListBackups();
        Draw();
        Notice.ToolTip=null;
        Notice.Text=$"更新于 {DateTime.Now:HH:mm:ss}    ·    {choice.Warning??Guidance(current)}";
    }

    void Draw()
    {
        if(state==null || LayoutMap.ActualWidth<1 || state.Screens.Length==0)return;
        var screens=state.Screens;
        LayoutMap.Children.Clear();
        double x=screens.Min(s=>s.X),y=screens.Min(s=>s.Y);
        double width=screens.Max(s=>s.X+(double)s.Width)-x,height=screens.Max(s=>s.Y+(double)s.Height)-y;
        double scale=Math.Min(LayoutMap.ActualWidth/width,(LayoutMap.Height-16)/height);
        foreach(var s in screens)
        {
            var card=new Border{Width=Math.Max(1,s.Width*scale-4),Height=Math.Max(1,s.Height*scale-4),
                CornerRadius=new CornerRadius(8),Background=new SolidColorBrush(s.Parsec?Color.FromRgb(34,87,86):Color.FromRgb(37,72,111)),
                BorderBrush=Brushes.LightSkyBlue,BorderThickness=new Thickness(1.5),
                Child=new TextBlock{Text=s.Name+"\n"+s.Width+" × "+s.Height,TextAlignment=TextAlignment.Center,
                    VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap}};
            Canvas.SetLeft(card,(LayoutMap.ActualWidth-width*scale)/2+(s.X-x)*scale);
            Canvas.SetTop(card,(LayoutMap.Height-height*scale)/2+(s.Y-y)*scale);
            LayoutMap.Children.Add(card);
        }
    }
    void ResizeMap(object sender,SizeChangedEventArgs e)=>Draw();
    void Navigate(object sender,SelectionChangedEventArgs e)
    {
        for(int i=0;i<Pages.Children.Count;i++)
            Pages.Children[i].Visibility=i==Nav.SelectedIndex?Visibility.Visible:Visibility.Collapsed;
        Heading.Text=((ListBoxItem)Nav.SelectedItem).Content.ToString();
        PageScroll.ScrollToTop();
        if(Nav.SelectedIndex==5)UpdateDockPanel();
    }
    void OpenDisplays(object sender,RoutedEventArgs e)=>Nav.SelectedIndex=1;

    async void Refresh(object sender,RoutedEventArgs e)=>await Perform(UpdateState);
    async void ShowGpu(object sender,RoutedEventArgs e)
    {
        Nav.SelectedIndex=2;
        await Perform(UpdateState);
    }
    async void Diagnose(object sender,RoutedEventArgs e)
    {
        Nav.SelectedIndex=4;
        await Perform(UpdateState);
    }
    async void Command(object sender,RoutedEventArgs e)=>await Perform(async ()=>{
        var op=(string)((Button)sender).Tag;
        var previous=state?.Pending;
        await UpdateState();
        var s=state!;
        if(!s.Allows(op))
            throw new IOException("当前状态不允许操作。");
        if(previous!=s.Pending)throw new IOException("会话已经变化，请核对状态。");
        var selected=Selection;
        var args=op switch{
            "start"=>new[]{"start",selected?.ToString()??throw new IOException("模式无效"),"--temporary"},
            "switch" when selected!=null && liveModes.Contains(selected) && !IsCurrent(selected)=>Array.Empty<string>(),
            "stop"=>new[]{"stop-if",s.Pending!.Value.ToString("N")},
            "recover"=>new[]{"recover",s.Pending!.Value.ToString()},
            "backup"=>new[]{"backup"},
            _=>throw new InvalidOperationException()};
        if(op!="backup")
        {
            var plan=op switch{
                "start"=>$"备份当前布局，临时创建 {selected} 独立虚拟屏。保持原主屏。",
                "switch"=>$"将当前手动虚拟屏切换至 {selected}，保持原主屏。校验失败时尝试恢复旧模式，无法确认时结束手动会话并恢复原布局。",
                "stop"=>"结束手动会话，释放虚拟屏并复核原布局。",
                _=>"按待恢复事务核对显示器，必要时回放原布局。"};
            if(op=="start" && catalog.MissingTabletMode(selected))
                plan+="\n尚未确认驱动支持这一模式，Windows 可能拒绝创建。此操作不会添加驱动预设。";
            if(MessageBox.Show(this,plan+"\n可能闪屏或移动窗口。请确认无活动串流。是否继续？","确认显示器操作",
                MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)
            {Notice.Text="已取消，未更改显示布局。";return;}
            await UpdateState();
            if(op is "start" or "switch")await ConfirmIdle();
            if(!state!.Allows(op) || state.Pending!=s.Pending || !state.Screens.SequenceEqual(s.Screens))
                throw new IOException("确认期间会话或显示布局已变化，已取消操作。");
        }
        Notice.Text="正在执行，请等待布局复核…";
        string result;
        try
        {
            if(op=="switch")
            {
                if(!liveModes.Contains(selected!) || Selection!=selected)throw new IOException("可用模式已变化。");
                var applied=await ModePipe.Request(s.Pending!.Value,selected!);
                await UpdateState();
                Notice.Text=applied && state?.Pending==s.Pending && IsCurrent(selected!)
                    ? $"已切换至 {selected}，虚拟屏会话保持不变。"
                    : "未确认切换成功，请核对当前模式和 Agent 日志。";
                return;
            }
            result=await Backend.Run(args);
        }
        catch(Exception ex) {await UpdateState(); Notice.Text="操作未完成，请核对布局并查看 Agent 日志。"+ex.Message.Split('\n')[0]; return;}
        await UpdateState();
        Notice.Text=op=="backup"?"已备份    "+result.Split('\n')[0]:"操作完成    "+result.Split('\n')[0];
    });

    async Task ShowLog(bool sun)
    {
        Nav.SelectedIndex=4;
        previewReport=null;
        Logs.Text="";
        LogHint.Text="";
        Logs.Text=await Task.Run(()=>Backend.Tail(sun));
        LogHint.Text=LogAdvice.Explain(Logs.Text);
        Logs.ScrollToEnd();
        Notice.Text=(sun?"Sunshine":"Agent")+"    ·    最近 70 行，仅供本机查看";
    }
    async void ShowAgent(object sender,RoutedEventArgs e)=>await Perform(()=>ShowLog(false));
    async void ShowSun(object sender,RoutedEventArgs e)=>await Perform(()=>ShowLog(true));
    async void Export(object sender,RoutedEventArgs e)=>await Perform(async ()=>{
        if(previewReport==null)await UpdateState();
        var report=previewReport??StatusReport(state!);
        var dialog=new SaveFileDialog{FileName="ScreenDeck-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"),DefaultExt=".txt",Filter="文本文件|*.txt"};
        if(dialog.ShowDialog(this)==true)
        {
            await File.WriteAllTextAsync(dialog.FileName,report);
            Notice.Text="状态报告已导出。";
        }
    });

    async Task CheckPages()
    {
        if(tray?.Visible!=true)throw new InvalidOperationException("Missing tray icon");
        ToTray(this,new RoutedEventArgs());
        if(IsVisible)throw new InvalidOperationException("Hide failed");
        RestoreWindow();
        if(!IsVisible)throw new InvalidOperationException("Restore failed");
        var sandbox=Directory.CreateTempSubdirectory("ScreenDeck-Login-");
        try
        {
            var initial=Selection;
            await CheckWake(sandbox.FullName);
            Resolution.Text="2560 × 1440";
            Rate.Text="60";
            if(Selection!=DisplayProfile.Standard)throw new IOException("Refresh rate binding failed");
            Rate.Text="241";
            if(Selection!=null || SaveMode.IsEnabled || CreateDisplay.IsEnabled)throw new IOException("Bad refresh accepted");
            Resolution.Text="1800x1200";
            Rate.Text="90";
            var store=new ProfileStore(Path.Combine(sandbox.FullName,"test.json"));
            store.Save(Selection!);
            if(store.Load()!=new DisplayProfile(1800,1200,90))throw new IOException("Mode round trip failed");
            Vivo(this,new RoutedEventArgs());
            if(Selection!=DisplayProfile.Pad5)throw new IOException("Vivo selection failed");
            SetMode(initial!);
            var shortcut=new LoginShortcut(sandbox.FullName,Environment.ProcessPath!);
            shortcut.Set(true);
            if(!shortcut.Enabled())throw new IOException("Shortcut test failed");
            var other=new LoginShortcut(sandbox.FullName,Path.Combine(sandbox.FullName,"other.exe"));
            try {other.Set(false);throw new InvalidOperationException("Shortcut collision accepted");}
            catch(IOException) {}
            if(!shortcut.Enabled()) throw new IOException("Shortcut was modified");
            shortcut.Set(false);
            if(shortcut.Enabled()) throw new IOException("Shortcut removal failed");
        }
        finally {sandbox.Delete(true);}
        var active=state! with { Ready=true,Pending=Guid.NewGuid(),Present=1,Managed=true };
        if(active.Allows("stop") || active.Allows("recover") || active.Allows("start") || active.Allows("backup")
            || !(active with {Managed=false}).Allows("stop") || !(active with {Ready=false,Present=0}).Allows("recover"))
            throw new InvalidOperationException("Display action guards failed");
        IsEnabled=true;
        await File.WriteAllTextAsync("gpu-status.txt",GpuCards.Text+"\n"+GpuStatus.Text);
        int originalChoice=GpuList.SelectedIndex;
        for(int i=1;i<GpuList.Items.Count;i++)
        {
            GpuList.SelectedIndex=i;
            if(GpuApply.IsEnabled && (state!.Pending!=null || (string)((ComboBoxItem)GpuList.SelectedItem).Tag!=routed))
                throw new IOException("Unsafe GPU choice");
        }
        GpuList.SelectedIndex=originalChoice;
        for(int i=0;i<Pages.Children.Count;i++)
        {
            Nav.SelectedIndex=i;
            await Dispatcher.InvokeAsync(()=>UpdateLayout(),DispatcherPriority.ApplicationIdle);
            if(!Pages.Children[i].IsVisible || (i==1 && LayoutMap.Children.Count!=state!.Screens.Length))
                throw new IOException($"Page {i} failed");
            var size=((FrameworkElement)Content).RenderSize;
            var bitmap=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);
            bitmap.Render((Visual)Content);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file=File.Create($"page-{i}.png");
            encoder.Save(file);
        }
        await ShowLog(false);
        await ShowLog(true);
        IsEnabled=false;
        if(Backups.Items.Count>0)
        {
            await PreparePlan("rollback");
            if(proposal?.Changed!=true) throw new IOException("Unexpected rollback plan");
        }
        Application.Current.Shutdown(0);
    }
}
