using System.ComponentModel;
using System.Diagnostics;

namespace ScreenDeck.Display;

public sealed class Recovery(IDisplaySystem api, LayoutJournal journal, Func<int> present,
    int pollMs = 250, int waitMs = 12000)
{
    public async Task<Layout> Stable(Func<Layout,bool> accept, CancellationToken token = default, Func<Layout>? read = null)
    {
        var clock = Stopwatch.StartNew();
        Layout? previous = null;
        int count = 0;
        Exception? error = null;
        do
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var current = (read ?? api.Read)();
                error = null;
                if (accept(current))
                {
                    count = previous != null && LayoutPlanner.Matches(previous,current) ? count+1 : 1;
                    previous = current;
                    if (count >= 4) return current;
                }
                else count = 0;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidDataException or IOException)
            {
                error = ex;
                count = 0;
            }
            await Task.Delay(pollMs,token);
        } while (clock.ElapsedMilliseconds < waitMs);
        throw new TimeoutException("Display state not confirmed; no recovery record was discarded",error);
    }

    public async Task<Snapshot> Prepare(bool arm, Guid? owner=null)
    {
        var layout = await Stable(l=>present()==0 && l.Active.Length>0 && !l.Paths.Any(p=>p.IsVdd));
        LayoutPlanner.CheckBaseline(layout);
        api.Validate(LayoutPlanner.Restore(layout,layout));
        var saved = journal.Save(layout,arm,owner);
        var live = api.Read();
        if (present()!=0 || !LayoutPlanner.Matches(saved.Baseline,live))
            throw new IOException("Baseline changed after backup");
        api.Validate(LayoutPlanner.Restore(saved.Baseline,live));
        return saved;
    }

    public async Task<bool> Restore(Guid expected, bool permitApply)
    {
        var snap = LayoutJournal.Load(journal.Pending);
        if (snap.Id != expected) throw new IOException("Stale recovery request");
        var saved = snap.Baseline;
        // Never delete by an old index. After a crash let the VDD watchdog detach first.
        var current = await Stable(l=>present()==0 && LayoutPlanner.SameInventory(saved,l));
        bool changed = !LayoutPlanner.Matches(saved,current);
        if (changed)
        {
            if (!permitApply) throw new IOException("Rollback required but writes disabled");
            var live = api.Read();
            if (present()!=0 || !LayoutPlanner.Matches(current,live))
                throw new IOException("Inventory or layout changed before replay");
            var plan = LayoutPlanner.Restore(saved,live);
            api.Validate(plan);
            api.Apply(plan);
        }
        await Stable(l=>present()==0 && LayoutPlanner.Matches(saved,l));
        journal.Complete(expected);
        return changed;
    }
}


