using ScreenDeck.Core;
using System.Diagnostics;

namespace ScreenDeck.Display;

// Only the pre-apply phase may recover from an early disappearance.
// Never re-add after a topology change or a failed mode switch.
public sealed class Hotplug(Layout baseline, Func<int> present, Func<bool> owns,
    Action<string> log, int settleMs=3500, int pollMs=150)
{
    bool seen, lost, retried;

    public void Observe(int count)
    {
        if (count is <0 or >1 || (lost && count!=0))
            throw new InvalidOperationException("Ambiguous VDD ownership");
        seen |= count==1;
        lost |= seen && count==0;
    }

    public bool CanRetry(Layout current)
    {
        if (!lost || retried || !owns() || present()!=0 ||
            !LayoutPlanner.Matches(baseline,current)) return false;
        retried=true;
        seen=lost=false;
        return true;
    }

    public async Task<Layout> Wait(Recovery recovery,DisplayLease lease)
    {
        var clock=Stopwatch.StartNew();
        int last=-1;
        int Sample()
        {
            int n=present();
            if (last!=n)
                log($"HOTPLUG index={lease.Index} ms={clock.ElapsedMilliseconds} present={n} pulses={lease.Pulses} maxGapMs={lease.MaxGapMs}");
            last=n;
            Observe(n);
            if (lease.Fault.IsCompletedSuccessfully)
                throw new InvalidOperationException("Heartbeat failed during hotplug",lease.Fault.Result);
            return n;
        }
        do
        {
            Sample();
            await Task.Delay(pollMs);
        } while (clock.ElapsedMilliseconds<settleMs);
        return await recovery.Stable(layout=>{
            int count=Sample();
            bool visible=layout.Paths.Any(p=>p.IsVdd);
            if (lost && !visible && count==0) return true;
            return count==1 && visible && LayoutPlanner.SameInventory(baseline,Extension.WithoutVdd(layout));
        });
    }
}
