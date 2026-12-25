using ScreenDeck.Sunshine;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace ScreenDeck.App;

public partial class MainWindow
{
    CaptureAdapter[] adapters=[];
    string? routed;
    Guid? observedTarget;
    string currentGpu="";
    static string GpuName(string value)=>value==""?"自动选择":value;

    async Task ReadGraphics(State snapshot)
    {
        try
        {
            var files=SunshineFiles.Detect();
            var target=files.Output();
            var cards=await CaptureAdapter.Read(files);
            currentGpu=AdapterPlan.Current(await File.ReadAllBytesAsync(files.Config));
            if(target!=observedTarget || snapshot.Present!=0)routed=null;
            observedTarget=target;
            var screen=snapshot.Screens.SingleOrDefault(x=>x.Parsec);
            if(screen!=null && snapshot.Ready && OutputIdentity.Predict(screen.Path)==target)
            {
                var owners=cards.Where(c=>c.Outputs.Contains(screen.Source,StringComparer.OrdinalIgnoreCase)).ToArray();
                if(owners.Length==1)routed=owners[0].Name;
            }
            adapters=cards;
            GpuCards.Text=string.Join("\n",cards.Select(c=>c.Name+"    ·    "+
                (c.Outputs.Length==0?"无活动输出":string.Join("、",c.Outputs.Select(o=>o.Replace(@"\\.\",""))))));
            GpuList.Items.Clear();
            foreach(var name in new[]{""}.Concat(cards.Select(c=>c.Name)))
                GpuList.Items.Add(new ComboBoxItem{Content=GpuName(name),Tag=name});
            GpuList.SelectedIndex=Math.Max(0,Array.FindIndex(cards,c=>c.Name==currentGpu)+1);
            GpuStatus.Text="Sunshine 当前设置    "+GpuName(currentGpu)+"\n"+
                (routed==null?"尚未核对目标显卡。创建手动虚拟屏后刷新即可检测。":
                (screen==null?"上次虚拟屏输出    ":"当前虚拟屏输出    ")+routed);
            GpuChoiceChanged(null!,null!);
        }
        catch(Exception e)
        {
            adapters=[]; routed=null;
            GpuCards.Text="无法核对显卡    "+e.Message;
            GpuStatus.Text="";
            GpuList.Items.Clear();
            GpuApply.IsEnabled=false;
        }
    }

    void GpuChoiceChanged(object sender,SelectionChangedEventArgs e)
    {
        if(GpuApply==null)return;
        GpuApply.IsEnabled=false;
        if(GpuList.SelectedItem is not ComboBoxItem item)return;
        string name=(string)item.Tag;
        GpuHint.Text=name==currentGpu?"正在使用此设置。":
            name!="" && name!=routed?"未确认此显卡能捕获目标屏，已阻止写入。":
            state?.Allows("backup")!=true?"先释放虚拟屏，再应用。":
            "此选项影响全部 Sunshine 应用，需重启服务。";
        GpuApply.IsEnabled=name!=currentGpu && (name=="" || name==routed) && state?.Allows("backup")==true;
    }

    async void ApplyGpu(object sender,RoutedEventArgs e)=>await Perform(async ()=>{
        if(smoke || GpuList.SelectedItem is not ComboBoxItem item)return;
        var name=(string)item.Tag;
        var files=SunshineFiles.Detect();
        var target=files.Output();
        if(name==currentGpu || (name!="" && (name!=routed || target!=observedTarget)))
            throw new IOException("请重新核对目标输出。");
        var stage=Path.Combine(BackupRoot,"gpu-"+Guid.NewGuid().ToString("N"));
        var plan=AdapterPlan.Stage(files,stage,name);
        if(plan.Before==plan.After){Notice.Text="设置未变化。";return;}
        var message=$"Sunshine 全局捕获显卡\n{GpuName(currentGpu)} → {GpuName(name)}\n\n仅更新 sunshine.conf 的 adapter_name，保留应用清单、输出、配对和端口。需管理员授权并重启服务，启动检查失败时尝试回滚。不会迁移 Windows 显示器。\n备份：{stage}\n\n是否继续？";
        if(MessageBox.Show(this,message,"确认显卡设置",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)
        {Notice.Text="已取消，保留本地备份。";return;}
        var check=await Task.Run(Backend.Read);
        if(!check.Allows("backup") || !check.Server || files.Output()!=target)throw new IOException("会话或输出已变化。");
        await ConfirmIdle();
        if(name!="" && (routed!=name || !(await CaptureAdapter.Read(files)).Any(c=>c.Name==name)))
            throw new IOException("显卡状态已变化。");
        plan.Validate(files);
        await RunHelper(stage,plan.Before,plan.After,plan.Apps,true);
    });
}
