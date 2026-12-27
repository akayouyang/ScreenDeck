using Microsoft.Win32;
using ScreenDeck.Display;
using System.IO;
using Forms=System.Windows.Forms;

namespace ScreenDeck.App;

public partial class MainWindow
{
    readonly LayoutJournal wakeJournal=new(Path.Combine(Backend.Root,"layouts"));
    // Read-only comparison for the manual recovery dialog. Keep paths local.
    (Snapshot Saved,Layout Live,string Text) ReviewPending(Guid owner)
    {
        var saved=LayoutJournal.Load(wakeJournal.Pending);
        if(saved.Id!=owner)throw new IOException("待恢复记录已变化，请刷新后重新核对。");
        var live=new DisplayConfig().Read();
        if(!LayoutPlanner.SameInventory(saved.Baseline,live))
            throw new IOException("连接的屏幕与备份不同。请接回原屏幕并断开新增屏幕，保留待恢复记录。");
        LayoutPlanner.CheckBaseline(live);
        static string Detail(Layout layout,string path)
        {
            var output=layout.Active.SingleOrDefault(p=>string.Equals(path,p.Path,StringComparison.OrdinalIgnoreCase));
            if(output==null)return "未启用";
            var m=layout.Desktop(output);
            var target=output.Route.Target;
            string rate=target.HzD==0?"刷新率未知":$"{(double)target.HzN/target.HzD:0.###} Hz";
            return $"{m.A}×{m.B} ({m.X},{m.Y}) {rate}";
        }
        var rows=new List<string>{$"备份时间 {saved.Created.ToLocalTime():yyyy-MM-dd HH:mm:ss}"};
        var paths=saved.Baseline.Active.Concat(live.Active).Select(p=>p.Path)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        for(int i=0;i<Math.Min(paths.Length,6);i++){
            var now=Detail(live,paths[i]);
            var then=Detail(saved.Baseline,paths[i]);
            rows.Add($"屏幕 {i+1}   "+(now==then?now:$"{now} → {then}"));
        }
        if(paths.Length>6)rows.Add($"另有 {paths.Length-6} 个输出未展开。");
        rows.Add(LayoutPlanner.Matches(saved.Baseline,live)
            ?"当前布局与备份一致。Agent 将再次核对，若仍一致只结束事务。"
            :"将请求恢复原布局。箭头由当前指向备份，旋转、缩放或复制关系也可能不同。");
        return (saved,live,string.Join("\n",rows));
    }

    Guid? suspended;
    int powerEpoch;

    void RecordSuspend(LayoutJournal journal)
    {
        suspended=null;
        try { if(journal.IsPending)suspended=LayoutJournal.Load(journal.Pending).Id; }
        catch(Exception){WakeStatus.Text="未能读取睡眠前的布局记录，将保留待恢复事务。";}
    }

    void Power(object sender,PowerModeChangedEventArgs e)
    {
        if(smoke || e.Mode==PowerModes.StatusChange)return;
        Dispatcher.InvokeAsync(async ()=>{
            var epoch=++powerEpoch;
            routed=null;
            if(e.Mode==PowerModes.Suspend)
            {
                RecordSuspend(wakeJournal);
                return;
            }
            var before=suspended;
            suspended=null;
            await Task.Delay(3500);
            while(IsLoaded && busy && epoch==powerEpoch)await Task.Delay(500);
            if(!IsLoaded || epoch!=powerEpoch)return;
            await Perform(async ()=>{
                WakeStatus.ToolTip=null;
                WakeStatus.Text="正在核对唤醒后的布局…";
                WakeResult result=WakeResult.Review;
                try
                {
                    for(int i=0;i<6;i++)
                    {
                        if(epoch!=powerEpoch)return;
                        if(!wakeJournal.IsPending){result=WakeResult.Idle;break;}
                        // Never compete with an active supervisor or its shutdown path.
                        using(var gate=new Mutex(false,@"Local\ScreenDeck.Vdd",out var exclusive))
                        {
                            if(exclusive)
                            {
                                result=await WakeRecovery.Reconcile(before,wakeJournal,new DisplayConfig(),async ()=>{
                                    var stamp=HostStatus.Read(await Backend.Run("status-json")).Session;
                                    return epoch==powerEpoch && !stamp.Ready && stamp.Pending==before && stamp.Present==0;
                                });
                                break;
                            }
                        }
                        result=WakeResult.Active;
                        if(HostStatus.Read(await Backend.Run("status-json")).Session.Ready)break;
                        await Task.Delay(1200);
                    }
                }
                catch(Exception ex){result=WakeResult.Review; WakeStatus.ToolTip=ex.Message;}
                if(epoch!=powerEpoch)return;
                try{await UpdateState();}
                catch{
                    if(epoch==powerEpoch)ReportWake(WakeResult.Review);
                    throw;
                }
                if(epoch!=powerEpoch)return;
                if(state==null)result=WakeResult.Review;
                else if(state.Pending is Guid active){
                    result=before!=active?WakeResult.DifferentSession:
                           state.Ready?WakeResult.Active:WakeResult.Review;
                }else if(state.Present!=0 || wakeJournal.IsPending)result=WakeResult.Review;
                else if(result!=WakeResult.Settled)result=WakeResult.Idle;
                ReportWake(result);
                Notice.Text=WakeStatus.Text;
                if(result==WakeResult.Review)
                    tray?.ShowBalloonTip(5000,"ScreenDeck",Notice.Text,Forms.ToolTipIcon.Warning);
            });
        });
    }

    void ReportWake(WakeResult result)
    {
        WakeStatus.Text=result switch {
            WakeResult.Idle=>"唤醒检查完成，没有待恢复事务。",
            WakeResult.Settled=>"已复核原布局，遗留事务已结束。未改动显示设置。",
            WakeResult.Active=>"守护进程仍在运行，保留当前会话。",
            WakeResult.DifferentSession=>"当前会话已变化，保留现有记录。",
            _=>"唤醒后未确认布局，请刷新总览并核对虚拟屏和待恢复记录。"
        };
    }

    async Task CheckWake(string directory)
    {
        if(!smoke || state?.Allows("backup")!=true)return;
        var journal=new LayoutJournal(directory);
        var display=new DisplayConfig();
        var snapshot=journal.Save(display.Read(),true);
        var initial=WakeStatus.Text;
        RecordSuspend(journal);
        if(suspended!=snapshot.Id)throw new IOException("Missing suspend snapshot");
        ReportWake(await WakeRecovery.Reconcile(suspended,journal,display,()=>Task.FromResult(false),1));
        if(!journal.IsPending || !WakeStatus.Text.Contains("保留当前会话"))throw new IOException("Active session guard failed");
        var active=WakeStatus.Text;
        ReportWake(await WakeRecovery.Reconcile(suspended,journal,display,()=>Task.FromResult(true),1));
        if(journal.IsPending || !WakeStatus.Text.Contains("遗留事务已结束"))throw new IOException("Resume check failed");
        await File.WriteAllLinesAsync("wake-simulation.txt",new[]{"模拟唤醒，仅使用临时事务",active,WakeStatus.Text});
        WakeStatus.Text=initial;
        suspended=null;
    }
}
