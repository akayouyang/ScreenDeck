using System.IO;
using ScreenDeck.Core;
using System.Windows;
using Forms=System.Windows.Forms;
using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace ScreenDeck.App;

internal sealed class LoginShortcut(string folder,string executable)
{
    readonly string file=Path.Combine(folder,"ScreenDeck.lnk");
    const string args="--tray";

    public bool Enabled()
    {
        if(!File.Exists(file))return false;
        WithShortcut(file,link=>{
            if(!string.Equals((string)link.TargetPath,executable,StringComparison.OrdinalIgnoreCase) ||
                (string)link.Arguments!=args)
                throw new IOException("同名登录快捷方式属于其他程序或版本，已保留原文件。");
        });
        return true;
    }

    public void Set(bool enable)
    {
        if(Enabled()==enable)return;
        if(!enable){File.Delete(file);return;}
        string temp=Path.Combine(folder,"ScreenDeck-"+Guid.NewGuid().ToString("N")+".lnk");
        try
        {
            WithShortcut(temp,link=>{
                link.TargetPath=executable;
                link.WorkingDirectory=Path.GetDirectoryName(executable);
                link.Arguments=args;
                link.Description="ScreenDeck";
                link.Save();
            });
            File.Move(temp,file);
        }
        finally {if(File.Exists(temp))File.Delete(temp);}
    }

    static void WithShortcut(string path,Action<dynamic> action)
    {
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true)!)!;
        try
        {
            dynamic link=shell.CreateShortcut(path);
            try {action(link);}
            finally {Marshal.FinalReleaseComObject(link);}
        }
        finally {Marshal.FinalReleaseComObject(shell);}
    }
}

public partial class MainWindow
{
    readonly LoginShortcut login=new(Environment.GetFolderPath(Environment.SpecialFolder.Startup),Environment.ProcessPath!);
    static string TrayChoice=>Path.Combine(Backend.Root,"minimize-on-close");
    Forms.NotifyIcon? tray;
    bool exiting;

    DateTime? lastHostRead;
    string TraySnapshot()
    {
        if(busy)return "正在更新或执行操作…";
        if(state is not { } s || lastHostRead==null)return "状态未知，请打开管理界面刷新";
        string label=s.Ready?(s.Managed?"自动串流":"手动显示"):
            s.Allows("recover")?"待恢复，请打开总览核对":
            s.Pending!=null?"会话切换中":s.Present>0?"虚拟屏归属待核对":"空闲";
        var output=s.Screens.FirstOrDefault(p=>p.Parsec);
        if(output!=null){
            string hz=output.Denominator==0?"刷新率未知":$"{(double)output.Numerator/output.Denominator:0.###} Hz";
            label+=$"  {output.Width}×{output.Height}  {hz}";
        }
        return $"上次读取 {lastHostRead:HH:mm:ss}  ·  {label}";
    }

    void SetupTray()
    {
        HideOnClose.IsChecked=File.Exists(TrayChoice);
        try {Autostart.IsChecked=login.Enabled();}
        catch(Exception error){Autostart.IsEnabled=false; Autostart.ToolTip=error.Message;}
        var menu=new Forms.ContextMenuStrip();
        var statusLine=menu.Items.Add("正在读取状态…");
        statusLine.Enabled=false;
        var recoveryLine=menu.Items.Add("最近恢复记录");
        recoveryLine.Enabled=false;
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("打开 ScreenDeck",null,(_,_)=>RestoreWindow());
        var presets=new Forms.ToolStripMenuItem("串流预设");
        foreach(var choice in docks){
            var label=$"{choice.TabletLabel}  {(choice.Width>choice.Height?"横屏":"竖屏")}  {choice.Width} × {choice.Height}";
            presets.DropDownItems.Add(label,null,async (_,_)=>{
                if(busy)return;
                await ChangeTablet(false,requested:choice);
                if(!IsVisible){
                    tray?.ShowBalloonTip(3500,"ScreenDeck",Notice.Text,Forms.ToolTipIcon.Info);
                }
            });
        }
        menu.Opening+=(_,_)=>{
            statusLine.Text=TraySnapshot();
            recoveryLine.Visible=lastHostRead!=null && trace.Id.HasValue;
            recoveryLine.Text=trace.Restored?"最近会话日志已记录布局复核":"最近会话日志尚未记录布局复核";
            bool idle=state is { Ready:false,Pending:null,Present:0 };
            bool managed=state is { Ready:true,Managed:true,Pending:not null,Present:1 };
            presets.Enabled=!busy && lastHostRead!=null && choice.Valid && (idle || managed);
            presets.Text=lastHostRead==null?"请打开管理界面刷新预设":managed?"切换当前串流预设":"下次串流预设";
            for(int i=0;i<docks.Length;i++){
                var item=(Forms.ToolStripMenuItem)presets.DropDownItems[i];
                var target=docks[i];
                item.Checked=managed?IsCurrent(target):idle && choice.Valid && streamMode==target;
                item.Enabled=managed?liveModes.Contains(target):idle && catalog.Known(target);
                item.ToolTipText=!item.Enabled?"未确认此模式可用，请打开管理界面刷新。":
                    managed?"立即切换并记住此选择，可能闪屏。":"仅记住下次选择，不创建虚拟屏。";
            }
        };
        menu.Items.Add(presets);
        menu.Items.Add("布局校准",null,(_,_)=>{RestoreWindow(); Nav.SelectedIndex=5;});
        menu.Items.Add("诊断中心",null,(_,_)=>{RestoreWindow(); Nav.SelectedIndex=4;});
        menu.Items.Add("退出管理界面",null,(_,_)=>{
            if(busy){RestoreWindow();return;}
            exiting=true;Close();
        });
        var icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        tray=new Forms.NotifyIcon{Icon=icon??System.Drawing.SystemIcons.Application,
            Text="ScreenDeck · 显示器管理",ContextMenuStrip=menu,Visible=true};
        tray.DoubleClick+=(_,_)=>RestoreWindow();
        SystemEvents.PowerModeChanged+=Power;
        SystemEvents.DisplaySettingsChanged+=DisplayChanged;
        Closing+=(_,e)=>{
            if(!exiting && !busy && !smoke && HideOnClose.IsChecked==true){e.Cancel=true;Hide();}
        };
        Closed+=(_,_)=>{
            SystemEvents.PowerModeChanged-=Power;
            SystemEvents.DisplaySettingsChanged-=DisplayChanged;
            tray.Visible=false;
            tray.Dispose();
            icon?.Dispose();
            menu.Dispose();
        };
        if(!smoke && Environment.GetCommandLineArgs().Contains("--tray")) Hide();
    }

    internal void RestoreWindow()
    {
        Show();
        if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        if(!smoke) Activate();
        if(!busy)Refresh(this,new RoutedEventArgs());
    }
    void ToTray(object sender,RoutedEventArgs e)
    {
        if(tray?.Visible==true)Hide();
    }
    void SaveTrayChoice(object sender,RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Backend.Root);
            if(HideOnClose.IsChecked==true) File.WriteAllText(TrayChoice,"1");
            else File.Delete(TrayChoice);
            Notice.Text="已保存关闭窗口的行为。";
        }
        catch(Exception ex){HideOnClose.IsChecked=File.Exists(TrayChoice); Notice.Text=ex.Message;}
    }
    void ChangeStartup(object sender,RoutedEventArgs e)
    {
        bool enable=Autostart.IsChecked==true;
        Autostart.IsChecked=!enable;
        string plan=enable?"在当前用户的启动文件夹创建 ScreenDeck.lnk，登录后仅启动管理界面到托盘，不创建虚拟屏。":
            "从当前用户的启动文件夹删除本版本创建的 ScreenDeck.lnk。";
        if(smoke || MessageBox.Show(this,plan+"\n是否继续？","确认登录启动设置",MessageBoxButton.YesNo,
            MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        try { login.Set(enable); Autostart.IsChecked=login.Enabled(); Notice.Text="已更新登录启动设置。"; }
        catch(Exception ex){Notice.Text=ex.Message;}
    }

}
