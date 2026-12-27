namespace ScreenDeck.Display;

public enum WakeResult { Idle, Active, Settled, Review, DifferentSession }

public static class WakeRecovery
{
    // This pathway can only finalize a journal. It cannot apply a layout.
    public static async Task<WakeResult> Reconcile(Guid? before,LayoutJournal journal,
        IDisplaySystem display,Func<Task<bool>> clear,int interval=350)
    {
        if(!journal.IsPending)return WakeResult.Idle;
        var pending=LayoutJournal.Load(journal.Pending);
        if(before!=pending.Id)return WakeResult.DifferentSession;
        var original=LayoutJournal.Load(journal.FileName(pending.Id));
        if(original.Id!=pending.Id || original.Created!=pending.Created || !LayoutPlanner.Matches(original.Baseline,pending.Baseline))
            return WakeResult.Review;
        if(!await clear())return WakeResult.Active;
        for(int i=0;i<4;i++)
        {
            if(i>0)await Task.Delay(interval);
            if(!LayoutPlanner.Matches(original.Baseline,display.Read()))return WakeResult.Review;
        }
        if(!await clear())return WakeResult.Active;
        if(!journal.IsPending)return WakeResult.Idle;
        var final=LayoutJournal.Load(journal.Pending);
        if(final.Id!=before)return WakeResult.DifferentSession;
        if(final.Created!=original.Created || !LayoutPlanner.Matches(original.Baseline,final.Baseline))
            return WakeResult.Review;
        if(!LayoutPlanner.Matches(original.Baseline,display.Read()))return WakeResult.Review;
        journal.Complete(original.Id);
        return WakeResult.Settled;
    }
}
