using ScreenDeck.Core;
using ScreenDeck.Display;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ScreenDeck.App;

public partial class MainWindow
{
    readonly DockStore dockStore=new(Backend.Root);
    static readonly DisplayProfile[] docks=[DisplayProfile.Seamless,DisplayProfile.MatchedPortrait,
        DisplayProfile.MatchedLandscape,DisplayProfile.Pad5,DisplayProfile.Pad5Landscape];
    int selectedDock=-1;
    MonitorPath? hostPanel;
    string? draftOwner;
    DockProfile draft=DockProfile.Default,original=DockProfile.Default;
    bool readOnlyDock,dragging,savedDock;
    Rect tabletRect,hostRect;
    double factor;
    Vector grab;
    bool demoMode;
    readonly Dictionary<int,DockProfile> demoLayouts=[],demoPrevious=[];
    DockProfile? backupDock;
    bool reviewingBackup;
    bool editingDimensions,writingDimensions;
    void BindDimensions()
    {
        foreach(var field in new[]{MmWidth,MmHeight,MmShift})
            field.TextChanged+=(_,_)=>{
                if(writingDimensions || selectedDock<0)return;
                editingDimensions=true;
                SaveDock.IsEnabled=ExportPositionButton.IsEnabled=false;
                DockReadout.Text="尺寸或偏移尚未应用。请点「更新预览」，或点「撤销编辑」放弃更改。";
            };
    }
    bool PendingDimensions()
    {
        if(editingDimensions)Notice.Text="请先更新尺寸预览或撤销编辑。";
        return editingDimensions;
    }
    bool OfflinePreview=>demoMode || Environment.GetCommandLineArgs().Contains("--preview-offline");

    internal void ConfigureDemo()
    {
        demoMode=true;
        Title="ScreenDeck · 离线布局体验";
        Width=850;MinWidth=745;Height=880;
        Workspace.ColumnDefinitions[0].Width=new GridLength(0);
        Sidebar.Visibility=TrayButton.Visibility=RefreshButton.Visibility=CaptureDock.Visibility=Visibility.Collapsed;
        SaveDock.Content="记住模拟布局";
        SaveHint.Text="仅使用模拟数据，关闭后清空。可导出布局文件，在正式版中导入预览，不更改显示配置。";
        var panel=new MonitorPath("demo","LG 模拟主屏","DISPLAY1",0,0,2560,1440,165,1,1);
        state=new State(false,null,0,false,"模拟",false,"模拟","",[panel],"模拟"){
            Scales=new Dictionary<string,int?>{{panel.Path,125}}};
        streamMode=DisplayProfile.Seamless;
        foreach(var mode in docks)catalog.Add(mode,false);
        PixelView.IsChecked=false;
        Nav.SelectedIndex=5;
        UpdateDockPanel();
        Heading.Text="ScreenDeck    /    离线布局体验";
        Notice.Text="模拟环境    ·    2560 × 1440    ·    主屏 125%    ·    vivo Pad5 Pro";
    }

    void UpdateDockPanel()
    {
        if(state==null || Nav.SelectedIndex!=5)return;
        var hosts=state.Screens.Where(p=>!p.Parsec).ToArray();
        if(hosts.Length!=1 || hosts[0].Width==0 || hosts[0].Height==0){
            hostPanel=null;
            if(dragging)DockCanvas.ReleaseMouseCapture();
            rulerWindow?.Close();
            DockPage.IsEnabled=false;
            DockCanvas.Children.Clear();
            DockCaption.Text="布局校准目前需要一块活动实体屏。";
            DockReadout.Text=DockHelp.Text=Suggestions.Text="";
            return;
        }
        DockPage.IsEnabled=true;
        if(hostPanel!=hosts[0]){
            if(dragging)DockCanvas.ReleaseMouseCapture();
            bool samePanel=selectedDock>=0 && string.Equals(draftOwner,hosts[0].Path,StringComparison.OrdinalIgnoreCase);
            if(!samePanel)rulerWindow?.Close();
            hostPanel=hosts[0];
            if(samePanel)DrawDock();
            else SelectDock(Math.Max(0,Array.IndexOf(docks,streamMode)));
        }else DrawDock();
    }

    void SelectDock(int index)
    {
        if(hostPanel==null)return;
        if(selectedDock<0)BindDimensions();
        editingDimensions=false;
        selectedDock=index;
        draftOwner=hostPanel.Path;
        savedDock=false;
        readOnlyDock=false;
        reviewingBackup=false;
        backupDock=null;
        try{
            var profile=OfflinePreview?demoLayouts.GetValueOrDefault(index):dockStore.Load(hostPanel.Path,docks[index]);
            savedDock=profile!=null;
            original=profile??DockProfile.Default;
        }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException){
            original=DockProfile.Default;
            readOnlyDock=true;
            Notice.Text=ex.Message;
        }
        try{
            backupDock=OfflinePreview?demoPrevious.GetValueOrDefault(index):dockStore.Previous(hostPanel.Path,docks[index]);
        }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException){
            Notice.Text="上次布局不可读，已保留备份。";
        }
        draft=original;
        DrawDock();
    }

    static void MarkDock(WrapPanel bar,int selected)
    {
        foreach(var b in bar.Children.OfType<Button>()){
            bool chosen=(string)b.Tag==selected.ToString();
            b.Background=new SolidColorBrush(chosen?Color.FromRgb(45,103,128):Color.FromRgb(42,54,74));
            b.Foreground=chosen?Brushes.White:Brushes.LightSteelBlue;
            b.FontWeight=chosen?FontWeights.SemiBold:FontWeights.Normal;
        }
    }

    void DrawDock()
    {
        if(hostPanel==null || selectedDock<0)return;
        var p=hostPanel;
        if(rulerWindow?.Content is ReferenceCard card)card.Update(draft,p.Width,p.Height);
        var mode=docks[selectedDock];
        LastDock.IsEnabled=backupDock!=null;
        bool repair=readOnlyDock && reviewingBackup && draft==backupDock;
        SaveDock.Content=repair?"从备份修复…":demoMode?"记住模拟布局":"保存此预设布局";
        CaptureDock.IsEnabled=state is {Ready:true,Managed:true,Present:1} && IsCurrent(mode);
        bool pixels=PixelView.IsChecked==true;
        bool v=draft.Vertical;
        var (tw,th)=DockProfile.VivoSize(mode);
        double w=draft.WidthMm,h=draft.HeightMm;
        if(pixels){w=p.Width;h=p.Height;tw=mode.Width;th=mode.Height;}
        var (x,y)=draft.Place(w,h,tw,th);
        MarkDock(PresetBar,selectedDock);
        MarkDock(EdgeBar,(int)draft.Edge);
        MarkDock(AnchorBar,(int)draft.Anchor);
        AnchorStart.Content=v?"顶部":"左端";
        AnchorEnd.Content=v?"底部":"右端";
        MinusMm.Content=v?"上移 1 mm":"左移 1 mm";
        PlusMm.Content=v?"下移 1 mm":"右移 1 mm";
        if(!editingDimensions){
            writingDimensions=true;
            try{
                MmWidth.Text=draft.WidthMm.ToString();
                MmHeight.Text=draft.HeightMm.ToString();
                MmShift.Text=draft.OffsetMm.ToString();
            }finally{writingDimensions=false;}
        }
        DockCaption.Text=$"{p.Name}    /    {mode.Width} × {mode.Height}    ·    "+
            (pixels?"像素视图，切回物理视图可拖动":"拖动绿色平板，靠近对齐点时自动吸附");
        try{
            var (px,py,contact,pixelsAlong)=draft.PreviewDesktop(p.Width,p.Height,mode);
            string length=contact<0.1?"<0.1":contact.ToString("F1");
            DockReadout.Text=$"预览坐标  ({px}, {py})     ·     偏移  {draft.OffsetMm:+0;-0;0} mm     ·     "+
                $"公共边 {length} mm / {pixelsAlong} px    ·    "+
                (repair?"正在预览上次保存的备份":readOnlyDock?"档案不可读，禁止覆盖":draft!=original?"尚未保存":savedDock?"已保存":"预览，尚未建立档案");
            ExportPositionButton.IsEnabled=!dragging;
            SaveDock.IsEnabled=(repair || (!readOnlyDock && (!savedDock || draft!=original))) && !dragging;
        }catch(InvalidDataException ex){
            ExportPositionButton.IsEnabled=false;
            SaveDock.IsEnabled=false;
            DockReadout.Text=ex.Message;
        }
        if(editingDimensions){
            SaveDock.IsEnabled=ExportPositionButton.IsEnabled=false;
            DockReadout.Text="当前画布仍为上次预览，请更新尺寸或撤销编辑。";
        }
        double tabletPpi=mode.Width*25.4/DockProfile.VivoSize(mode).W;
        double hostPpi=p.Width*25.4/draft.WidthMm;
        var size=DockProfile.VivoSize(mode);
        double ratioY=size.H*p.Height/(draft.HeightMm*(double)mode.Height);
        DockHelp.Text=$"横向密度    主屏 {hostPpi:F1} PPI    ·    平板 {tabletPpi:F1} PPI    ·    "+
            $"同像素内容的实物尺寸比（平板 / 主屏）宽 {hostPpi/tabletPpi:P1}，高 {ratioY:P1}";
        var percent=state?.Scales.GetValueOrDefault(p.Path);
        string Suggest(SizeGoal goal){
            if(percent==null)return "主屏缩放未知，请刷新状态";
            var best=ModeAdvisor.Best(goal,p.Width,p.Height,percent,draft,mode.Width<mode.Height,catalog);
            if(best==null){
                var available=catalog.Modes.Where(m=>m.IsTabletPreset() && catalog.Known(m) &&
                    (m.Width<m.Height)==(mode.Width<mode.Height)).ToArray();
                if(available.Length==0)return "当前方向没有已确认的驱动模式";
                var scales=available.Select(m=>ModeAdvisor.Estimate(p.Width,p.Height,percent,draft,m).Scale)
                    .OfType<int>().ToArray();
                if(scales.Length==0)return "可用模式的目标缩放未知";
                if(goal==SizeGoal.Span && !scales.Contains(percent.Value))return "当前方向没有同主屏缩放的预设";
                return "宽或高的误差超过 5%，请核对主屏发光尺寸";
            }
            double zoom=best.Scale!.Value/100d;
            return $"{best.Mode.Width} × {best.Mode.Height} · {best.Scale}% · 最大误差 {best.Error(goal):P1} · "+
                $"约 {best.Mode.Width/zoom:F0} × {best.Mode.Height/zoom:F0} 逻辑像素 · "+
                (demoMode?"模拟可用":best.WindowsListed?"Windows 已列出":"驱动已配置");
        }
        Suggestions.Text=$"跨屏拼接    {Suggest(SizeGoal.Span)}\n独立阅读    {Suggest(SizeGoal.Reading)}";
        var canvas=DockCanvas;
        if(canvas.ActualWidth<=40)return;
        if(!dragging){
            double l=Math.Min(0,x),t=Math.Min(0,y);
            double spanX=Math.Max(w,x+tw)-l,spanY=Math.Max(h,y+th)-t;
            factor=Math.Min((canvas.ActualWidth-42)/spanX,(canvas.Height-30)/spanY);
            hostRect=new Rect((canvas.ActualWidth-spanX*factor)/2-l*factor,
                (canvas.Height-spanY*factor)/2-t*factor,w*factor,h*factor);
        }
        tabletRect=new Rect(hostRect.X+x*factor,hostRect.Y+y*factor,tw*factor,th*factor);
        canvas.Children.Clear();
        void Card(Rect rect,bool tablet,string text){
            var label=new TextBlock{Text=text,TextAlignment=TextAlignment.Center,FontWeight=FontWeights.SemiBold,
                Foreground=tablet?Brushes.Aquamarine:Brushes.LightBlue};
            var border=new Border{Width=rect.Width,Height=rect.Height,CornerRadius=new CornerRadius(7),
                BorderThickness=new Thickness(1.5),BorderBrush=label.Foreground,
                Background=new SolidColorBrush(tablet?Color.FromRgb(22,65,68):Color.FromRgb(30,56,85)),
                Cursor=tablet&&!pixels?Cursors.SizeAll:Cursors.Arrow,
                Child=new Viewbox{StretchDirection=StretchDirection.DownOnly,Margin=new Thickness(6),Child=label}};
            Canvas.SetLeft(border,rect.X);Canvas.SetTop(border,rect.Y);
            canvas.Children.Add(border);
        }
        Card(hostRect,false,"主屏\n"+(pixels?$"{w} × {h}":$"{w} × {h} mm"));
        Card(tabletRect,true,"vivo\n"+(pixels?$"{tw} × {th}":$"{tw:F0} × {th:F0}"));
    }

    const string LayoutFilter="ScreenDeck 布局文件|*.sd-layout";
    void ExportPosition(object sender,RoutedEventArgs e)
    {
        if(PendingDimensions())return;
        if(hostPanel==null || selectedDock<0)return;
        var mode=docks[selectedDock];
        var panel=hostPanel;
        var snapshot=draft;
        var picker=new Microsoft.Win32.SaveFileDialog{Filter=LayoutFilter,DefaultExt=".sd-layout",
            FileName=$"vivo-{mode.Width}x{mode.Height}.sd-layout",OverwritePrompt=false};
        if(picker.ShowDialog(this)!=true)return;
        try{
            if(hostPanel!=panel || draft!=snapshot || selectedDock<0 || docks[selectedDock]!=mode || dragging)
                throw new InvalidDataException("预设已变化，请重新确认布局。");
            snapshot.PreviewDesktop(panel.Width,panel.Height,mode);
            PortableDock.ExportNew(picker.FileName,mode,snapshot);
            Notice.Text="已导出此预设的尺寸和位置。文件不含设备标识或账户信息。";
        }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException){
            Notice.Text=ex.Message;
        }
    }
    void ImportPosition(object sender,RoutedEventArgs e)
    {
        if(hostPanel==null)return;
        var panel=hostPanel;
        var snapshot=draft;
        int previousIndex=selectedDock;
        var picker=new Microsoft.Win32.OpenFileDialog{Filter=LayoutFilter,CheckFileExists=true,Multiselect=false};
        if(picker.ShowDialog(this)!=true)return;
        try{
            var (mode,dock)=PortableDock.Read(picker.FileName);
            int index=Array.IndexOf(docks,mode);
            if(index<0)throw new InvalidDataException("本机未支持此预设。");
            dock.PreviewDesktop(panel.Width,panel.Height,mode);
            if((editingDimensions || draft!=original) && MessageBox.Show(this,"替换未保存的布局预览？","导入预览",
                MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            if(hostPanel!=panel || draft!=snapshot || selectedDock!=previousIndex || dragging)
                throw new InvalidDataException("主屏或预览已变化，请核对后重新导入。");
            SelectDock(index);
            reviewingBackup=false;
            draft=dock;
            DrawDock();
            Notice.Text=$"已预览 {mode}。请核对尺寸和位置，未写入本机档案。";
        }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException){
            Notice.Text=ex.Message;
        }
    }

    void PickDock(object sender,RoutedEventArgs e){
        int i=int.Parse((string)((Button)sender).Tag);
        if(i==selectedDock)return;
        if((editingDimensions || draft!=original) && MessageBox.Show(this,"放弃当前未保存的布局？","切换预设",
            MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        SelectDock(i);
    }
    void SetEdge(object sender,RoutedEventArgs e){
        if(PendingDimensions())return;
        draft=draft with {Edge=(DockEdge)int.Parse((string)((Button)sender).Tag),OffsetMm=0};
        DrawDock();
    }
    void SetAnchor(object sender,RoutedEventArgs e){
        if(PendingDimensions())return;
        draft=draft with {Anchor=(EdgeAnchor)int.Parse((string)((Button)sender).Tag),OffsetMm=0};
        DrawDock();
    }
    void Nudge(object sender,RoutedEventArgs e){
        if(PendingDimensions())return;
        draft=draft with {OffsetMm=Math.Clamp(draft.OffsetMm+int.Parse((string)((Button)sender).Tag),-2000,2000)};
        DrawDock();
    }
    void UseDimensions(object sender,RoutedEventArgs e){
        if(!int.TryParse(MmWidth.Text,out int w)||!int.TryParse(MmHeight.Text,out int h)||!int.TryParse(MmShift.Text,out int d)){
            Notice.Text="请输入整数毫米。";return;
        }
        try{draft=(draft with {WidthMm=w,HeightMm=h,OffsetMm=d}).Check();editingDimensions=false;DrawDock();Notice.Text="尺寸已更新到预览。";}
        catch(InvalidDataException){Notice.Text="宽高范围 100–3000 mm，偏移范围 ±2000 mm。";}
    }
    void ViewChanged(object sender,RoutedEventArgs e)=>DrawDock();
    void DockSize(object sender,SizeChangedEventArgs e)=>DrawDock();
    void PreviewLastDock(object sender,RoutedEventArgs e){
        if(PendingDimensions())return;
        if(backupDock==null)return;
        reviewingBackup=true;
        draft=backupDock;
        DrawDock();
        Notice.Text="正在预览上一次保存的布局，尚未覆盖当前档案。";
    }
    void RevertDock(object sender,RoutedEventArgs e){editingDimensions=false;reviewingBackup=false;draft=original;DrawDock();}
    void DefaultDock(object sender,RoutedEventArgs e){
        if(PendingDimensions())return;
        reviewingBackup=false;
        draft=DockProfile.Default;
        DrawDock();
    }
    void DragBegin(object sender,MouseButtonEventArgs e){
        if(PendingDimensions())return;
        var at=e.GetPosition(DockCanvas);
        if(hostPanel==null || PixelView.IsChecked==true || !tabletRect.Contains(at))return;
        grab=at-new Point(tabletRect.X+tabletRect.Width/2,tabletRect.Y+tabletRect.Height/2);
        dragging=DockCanvas.CaptureMouse();
        if(dragging)DrawDock();
    }
    void DragMoveTablet(object sender,MouseEventArgs e){
        if(!dragging || factor<=0)return;
        var center=e.GetPosition(DockCanvas)-grab;
        draft=draft.Snap((center.X-hostRect.X)/factor,(center.Y-hostRect.Y)/factor,docks[selectedDock]);
        DrawDock();
    }
    void DragEnd(object sender,MouseButtonEventArgs e)=>DockCanvas.ReleaseMouseCapture();
    void DragCancel(object sender,MouseEventArgs e){dragging=false;DrawDock();}
    async void CapturePosition(object sender,RoutedEventArgs e)=>await Perform(async ()=>{
        if(PendingDimensions())return;
        if(OfflinePreview || hostPanel==null || state?.Pending is not Guid id)return;
        var latest=await Task.Run(Backend.Read);
        var hosts=latest.Screens.Where(x=>!x.Parsec).ToArray();
        var screens=latest.Screens.Where(x=>x.Parsec).ToArray();
        var mode=docks[selectedDock];
        if(!latest.Ready || !latest.Managed || latest.Pending!=id || hosts.Length!=1 || hosts[0]!=hostPanel ||
           screens.Length!=1 || screens[0].Width!=mode.Width || screens[0].Height!=mode.Height ||
           screens[0].Denominator==0 || Math.Abs((double)screens[0].Numerator/screens[0].Denominator-mode.Hz)>.01)
            throw new IOException("当前屏幕与预设不符，请刷新后核对。");
        draft=draft.Capture(hostPanel.Width,hostPanel.Height,mode,screens[0].X-hostPanel.X,screens[0].Y-hostPanel.Y);
        DrawDock();
        Notice.Text="已读取当前位置并取整到毫米，请核对预览后保存。";
    });

    async void SaveProfile(object sender,RoutedEventArgs e)=>await Perform(async ()=>{
        bool repair=readOnlyDock && reviewingBackup && draft==backupDock;
        if(PendingDimensions() || hostPanel==null || (!repair && (readOnlyDock || savedDock && draft==original)) || dragging)return;
        if(OfflinePreview){
            if(demoMode){
                if(savedDock)demoPrevious[selectedDock]=backupDock=original;
                demoLayouts[selectedDock]=original=draft;
                savedDock=true;
                DrawDock();
                Notice.Text="已记住模拟布局，关闭窗口后自动清空。";
            }
            return;
        }
        var current=(await Task.Run(MonitorPath.Active)).Where(p=>!p.Parsec).ToArray();
        if(current.Length!=1 || current[0]!=hostPanel)throw new IOException("实体屏已改变，请刷新后重试。");
        var mode=docks[selectedDock];
        draft.PreviewDesktop(hostPanel.Width,hostPanel.Height,mode);
        if(repair){
            if(MessageBox.Show(this,"从上次备份恢复此预设？损坏的文件将另存，保留原备份。",
                "确认修复布局",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes){
                Notice.Text="已取消修复。";return;
            }
            dockStore.Repair(hostPanel.Path,mode,draft);
        }else{
            var currentProfile=dockStore.Load(hostPanel.Path,mode);
            if(currentProfile!=(savedDock?original:null)){
                Notice.Text="磁盘上的布局已变化，未覆盖。可先导出草稿，再切换预设并返回以重新加载。";
                return;
            }
            dockStore.Save(hostPanel.Path,mode,draft);
        }
        SelectDock(selectedDock);
        Notice.Text=$"已保存 {mode} 的布局，下次连接或切换到该模式时应用。";
    });
}
