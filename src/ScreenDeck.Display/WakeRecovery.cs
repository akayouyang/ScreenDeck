namespace ScreenDeck.Display;

public enum WakeResult { Idle, Active, Settled, Review, DifferentSession }

public static class WakeRecovery
{
    // This pathway can only finalize a journal. It cannot apply a layout.
    public static async Task<WakeResult> Reconcile(Guid? before,LayoutJournal journal,
        IDisplaySystem display,Func<Task<bool>> clear,int interval=350)
    {
        if(!journal.IsPending)return WakeResult.Idle;
        try{return await Check(before,journal,display,clear,interval);}
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return WakeResult.Review;
        }
    }

    static async Task<WakeResult> Check(Guid? before,LayoutJournal journal,
        IDisplaySystem display,Func<Task<bool>> clear,int interval)
    {
        var pending=LayoutJournal.Load(journal.Pending);
        if(before!=pending.Id)return WakeResult.DifferentSession;
        var original=journal.VerifyPair(pending.Id,pending);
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
        journal.Complete(original);
        return WakeResult.Settled;
    }
}
