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

    void SetupTray()
    {
        HideOnClose.IsChecked=File.Exists(TrayChoice);
        try {Autostart.IsChecked=login.Enabled();}
        catch(Exception error){Autostart.IsEnabled=false; Autostart.ToolTip=error.Message;}
        var menu=new Forms.ContextMenuStrip();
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
            presets.Enabled=!busy && state!=null && choice.Valid;
            for(int i=0;i<docks.Length;i++){
                var item=(Forms.ToolStripMenuItem)presets.DropDownItems[i];
                item.Checked=streamMode==docks[i];
                item.ToolTipText="空闲时记住下次选择。串流中会立即切换，可能闪屏。";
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
