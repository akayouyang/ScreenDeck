using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using ScreenDeck.Sunshine;

namespace ScreenDeck.App;

public partial class MainWindow
{
    CatalogPreview? proposal;
    static string BackupRoot=>Path.Combine(Backend.Root,"backups");
    static string AgentPath=>Path.Combine(Backend.Root,"runtime-m2-session","ScreenDeck.Agent.exe");
    static string Label(string action)=>action switch
    {
        "install"=>"安装","uninstall"=>"卸载","repair"=>"修复","rollback"=>"回滚",
        _=>throw new ArgumentException("未知操作")
    };

    void InvalidatePlan()
    {
        proposal=null;
        ApplyPlan.IsEnabled=false;
        Plan.Text="";
    }

    async Task ListBackups()
    {
        InvalidatePlan();
        Backups.Items.Clear();
        try
        {
            var paths=await Task.Run(()=>CatalogPreview.Backups(SunshineFiles.Detect(),BackupRoot).ToArray());
            foreach(var path in paths)
                Backups.Items.Add(new ComboBoxItem{Content=Directory.GetLastWriteTime(path).ToString("yyyy-MM-dd HH:mm:ss")+"    "+Path.GetFileName(path),Tag=path});
            Backups.SelectedIndex=paths.Length>0?0:-1;
            Rollback.IsEnabled=paths.Length>0;
            BackupTitle.Text=paths.Length>0?"与当前配置匹配的备份":"暂无匹配的回滚备份";
        }
        catch(Exception e){BackupTitle.Text=e.Message; Rollback.IsEnabled=false;}
    }

    async Task PreparePlan(string action)
    {
        InvalidatePlan();
        var stage=Path.Combine(BackupRoot,"preview-"+Guid.NewGuid().ToString("N"));
        var args=new List<string>{"sun-plan",action,stage};
        if(action=="rollback"){
            if(Backups.SelectedItem is not ComboBoxItem {Tag:string selected})
                throw new IOException("请选择与当前 Sunshine 配置匹配的备份。");
            args.Add(selected);
        }
        var change=JsonSerializer.Deserialize<CatalogChange>(await Backend.Run(args.ToArray()))!;
        if(change.Operation!=action) throw new IOException("操作与计划不符。");
        var candidate=new CatalogPreview(stage,change);
        var description=await Task.Run(()=>candidate.Validate(SunshineFiles.Detect(),AgentPath));
        Plan.Text=Label(action)+"预览    ·    "+(candidate.Changed?description:"无需改动")+"\n备份目录    "+stage;
        proposal=candidate;
        ApplyPlan.IsEnabled=candidate.Changed;
        Notice.Text="已备份并生成计划，尚未修改 Sunshine。";
    }
    async void Preview(object sender,RoutedEventArgs e)=>await Perform(()=>PreparePlan((string)((Button)sender).Tag));
    void BackupChanged(object sender,SelectionChangedEventArgs e)
    {
        if(proposal?.Change.Operation=="rollback") InvalidatePlan();
    }

    async void Apply(object sender,RoutedEventArgs e)=>await Perform(async ()=>{
        if(proposal is not {Changed:true} plan || smoke)return;
        var change=plan.Change;
        string message=Plan.Text+"\n\n将通过管理员授权替换 apps.json 并重启 Sunshine，启动失败时尝试恢复原文件。\n请确认所有串流均已退出。是否继续？";
        if(MessageBox.Show(this,message,"确认"+Label(change.Operation),MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)
        {Notice.Text="已取消，未更改配置。";return;}
        InvalidatePlan();
        var current=await Task.Run(Backend.Read);
        if(!current.Allows("backup") || !current.Server) throw new IOException("请先结束显示器会话并确认 Sunshine 正在运行。");
        await ConfirmSunshineIdle();
        await Task.Run(()=>plan.Validate(SunshineFiles.Detect(),AgentPath));
        await RunHelper(plan.DirectoryPath,change.Before,change.After,change.Configuration,false);
    });

    async Task RunHelper(string stage,string before,string after,string other,bool adapter)
    {
        var helper=Path.Combine(AppContext.BaseDirectory,"sunshine-apply.ps1");
        if(!File.Exists(helper))throw new IOException("缺少配置助手。");
        var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"))
            {UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden};
        foreach(var value in new[]{"-NoProfile","-NonInteractive","-ExecutionPolicy","Bypass","-File",helper,
            "-Stage",stage,"-Before",before,"-After",after,"-Configuration",other})
            info.ArgumentList.Add(value);
        if(adapter)info.ArgumentList.Add("-Adapter");
        Notice.Text="正在等待管理员确认并检查 Sunshine 启动状态…";
        Process StartHelper()=>Process.Start(info) ?? throw new IOException("无法启动配置助手。");
        int exitCode;
        try{
            using var process=StartHelper();
            await process.WaitForExitAsync();
            exitCode=process.ExitCode;
        }catch(System.ComponentModel.Win32Exception ex) when(ex.NativeErrorCode==1223){
            Notice.Text="已取消管理员授权，未启动配置助手。备份已保留。";
            Notice.ToolTip=stage;
            return;
        }
        string result=exitCode switch
        {
            0=>"配置已更新，Sunshine 启动检查通过。",
            20=>"预检或写入失败。请检查活动会话、文件权限及备份。",
            21=>"启动检查失败，已回滚并重新启动。",
            22=>"无法确认回滚，请停止操作并核对备份。"+stage,
            23=>"发现外部变更，已停止覆盖。请检查配置。",
            _=>"未确认操作结果，返回码 "+exitCode
        };
        try{await UpdateState();}
        catch(Exception error){
            throw new IOException(result+" 管理界面未能刷新，请勿重复应用。备份目录 "+stage, error);
        }
        Notice.Text=result;
        Notice.ToolTip=$"配置助手返回 {exitCode}，备份目录 {stage}";
    }
}
