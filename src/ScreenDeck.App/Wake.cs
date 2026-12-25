using Microsoft.Win32;
using ScreenDeck.Display;
using System.IO;
using Forms=System.Windows.Forms;

namespace ScreenDeck.App;

public partial class MainWindow
{
    readonly LayoutJournal wakeJournal=new(Path.Combine(Backend.Root,"layouts"));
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
                                    var lines=await Backend.Run("status");
                                    return epoch==powerEpoch && lines.StartsWith("ready=False pending=True present=0",StringComparison.Ordinal);
                                });
                                break;
                            }
                        }
                        result=WakeResult.Active;
                        if((await Backend.Run("status")).StartsWith("ready=True pending=True present=1",StringComparison.Ordinal))break;
                        await Task.Delay(1200);
                    }
                }
                catch(Exception ex){result=WakeResult.Review; WakeStatus.ToolTip=ex.Message;}
                await UpdateState();
                if(state?.Pending==null && result!=WakeResult.Settled)result=WakeResult.Idle;
                else if(state?.Pending!=null && !state.Ready)result=WakeResult.Review;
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
            _=>"唤醒后需要核对显示器，请在总览查看待恢复记录。"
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
