using ScreenDeck.Core;
using System.IO;
using System.Windows;

namespace ScreenDeck.App;

public partial class MainWindow
{
    readonly StreamPreset streamStore=new(Backend.Root);
    DisplayProfile streamMode=DisplayProfile.Pad5;
    StreamChoice choice=new(DisplayProfile.Pad5);

    async void RepairChoice(object sender,RoutedEventArgs e)=>await Perform(async ()=>{
        if(OfflinePreview)return;
        var preview=choice;
        await UpdateState();
        if(!choice.CanRepair || preview!=choice || state is not {Ready:false,Pending:null,Present:0}){
            Notice.Text="状态已变化，请在空闲时核对预设。";return;
        }
        if(MessageBox.Show(this,$"{choice.Warning}\n将使用 {choice.Mode}。若存在损坏的预设文件，将单独保留。确认修复？",
           "修复串流预设",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes){
            Notice.Text="已保留原文件。";return;
        }
        streamStore.Repair(preview);
        await UpdateState();
        Notice.Text=choice.Warning??"串流预设已修复。";
    });

    DisplayProfile TabletMode()
    {
        var v=state?.Screens.FirstOrDefault(s=>s.Parsec);
        return v==null || v.Denominator==0?streamMode:
            new DisplayProfile(v.Width,v.Height,(uint)Math.Round((double)v.Numerator/v.Denominator));
    }

    void UpdateTabletButtons()
    {
        var p=TabletMode();
        bool idle=state is {Ready:false,Pending:null,Present:0};
        bool live=state is {Ready:true,Pending:not null,Present:1};
        RotateTablet.Content=p.Width>p.Height?"切换至竖屏":"切换至横屏";
        bool seamless=p==DisplayProfile.Seamless;
        SeamButton.Content=seamless?"切换至高清":"切换至无缝";
        SeamButton.IsEnabled=idle || (live && state!.Managed);
        RotateTablet.ToolTip=seamless?"无缝模式仅支持竖屏。点击切换到高清横屏。":"切换方向并记住下次串流预设。";
        Density.Content=p.IsHd || seamless?"恢复原生":"切换至高清";
        RotateTablet.IsEnabled=Density.IsEnabled=idle || live;
        Stop.Visibility=state?.Allows("stop")==true?Visibility.Visible:Visibility.Collapsed;
        RepairStream.Visibility=choice.CanRepair?Visibility.Visible:Visibility.Collapsed;
        RepairStream.IsEnabled=idle;
        if(!choice.Valid && !(live && state?.Managed==false)){
            SeamButton.IsEnabled=RotateTablet.IsEnabled=Density.IsEnabled=false;
        }
        Start.Visibility=state?.Ready==true?Visibility.Collapsed:Visibility.Visible;
    }

    async void Rotate(object sender,RoutedEventArgs e)=>await ChangeTablet(true);
    async void ToggleDensity(object sender,RoutedEventArgs e)=>await ChangeTablet(false);

    async void ToggleSeam(object sender,RoutedEventArgs e)=>await ChangeTablet(false,true);

    Task ChangeTablet(bool rotate,bool seam=false,DisplayProfile? requested=null)=>Perform(async ()=>{
        var previous=state;
        var mode=TabletMode();
        await UpdateState();
        if(previous==null || previous.Pending!=state!.Pending || previous.Managed!=state.Managed ||
           mode!=TabletMode() || !previous.Screens.SequenceEqual(state.Screens)){
            Notice.Text="显示状态已变化，请按刷新后的方向重新选择。";return;
        }
        if(!choice.Valid && !(state.Ready && !state.Managed)){
            Notice.Text=choice.Warning;return;
        }
        if(requested!=null && (state.Ready && !state.Managed || !requested.IsTabletPreset())){
            Notice.Text="托盘预设仅用于自动串流。手动会话请在显示器管理中切换。";return;
        }
        var target=requested ?? (seam ? (mode==DisplayProfile.Seamless?DisplayProfile.MatchedPortrait:DisplayProfile.Seamless)
            : rotate ? mode.RotateTablet()
            : mode.IsHd || mode==DisplayProfile.Seamless ? DisplayProfile.Pad5Landscape : DisplayProfile.MatchedLandscape);
        if(requested==null && !seam && !rotate && mode.Width<mode.Height)target=target.Transposed();
        bool manual=state.Ready && !state.Managed;
        if((seam && manual) || (!manual && !target.IsTabletPreset())){
            Notice.Text="当前串流模式无法自动旋转。";return;
        }
        if(state.Ready && state.Pending is Guid id && state.Present==1)
        {
            if(!liveModes.Contains(target)){
                Notice.Text=$"Windows 未列出 {target}，已保留当前模式。";return;
            }
            if(manual)await ConfirmIdle();
            Notice.Text=$"正在切换至 {target}…";
            bool ok;
            try {ok=await ModePipe.Request(id,target);}
            finally {await UpdateState();}
            if(!ok || state!.Pending!=id || !IsCurrent(target)){
                Notice.Text="未确认切换成功。请核对当前输出，串流预设未改动。";return;
            }
            if(manual){SetMode(target);Notice.Text=$"手动屏已切换至 {target}。";return;}
        }
        else if(state.Pending!=null || state.Ready || state.Present!=0){
            Notice.Text="请先核对虚拟屏和待恢复布局。";return;
        }
        else if(!catalog.Known(target)){
            Notice.Text=$"未检测到 {target}。请先配置对应 Parsec 模式，再刷新。原预设已保留。";return;
        }
        streamStore.Save(target);
        streamMode=target;
        choice=new(target);
        ModeStatus();
        Notice.Text=state.Ready?$"已切换至 {target.TabletLabel}  ·  {target}。若画面比例不符，请用相同方向重新连接。":
            $"下次串流使用 {target.TabletLabel}  ·  {target}。请直接点 Moonlight 的 ScreenDeck 入口，无需手动创建。";
    });
}
