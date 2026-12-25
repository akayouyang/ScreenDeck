using ScreenDeck.Core;
using ScreenDeck.Display;
using Xunit;

namespace ScreenDeck.Tests;

public class HotplugTests
{
    readonly Layout baseline=RecoveryTests.Panel();
    int present;
    bool owned=true;
    Hotplug Monitor() => new(baseline,()=>present,()=>owned,_=>{});

    [Fact]
    public void OnlyOneRetryAfterObservedLoss()
    {
        var h=Monitor();
        h.Observe(0);
        Assert.False(h.CanRetry(baseline));
        h.Observe(1);
        h.Observe(0);
        Assert.True(h.CanRetry(baseline));
        h.Observe(1);
        h.Observe(0);
        Assert.False(h.CanRetry(baseline));
    }

    [Fact]
    public void RejectsDriftMissingOwnerAndLateDevice()
    {
        var h=Monitor();
        h.Observe(1);
        h.Observe(0);
        Assert.False(h.CanRetry(RecoveryTests.Panel(width:1920)));
        owned=false;
        Assert.False(h.CanRetry(baseline));
        owned=true;
        present=1;
        Assert.False(h.CanRetry(baseline));
        Assert.Throws<InvalidOperationException>(()=>h.Observe(1));
        Assert.Throws<InvalidOperationException>(()=>Monitor().Observe(2));
    }

    sealed class Fake : IVdd, IDisplaySystem
    {
        public int Add()=>0;
        public void Ping() {}
        public void Remove(int index)=>throw new Exception("Stale index removed");
        public Layout Read()=>RecoveryTests.Panel();
        public void Apply(Layout plan)=>throw new Exception("Unexpected apply");
        public void Validate(Layout plan)=>throw new Exception("Unexpected validation");
    }

    [Fact]
    public async Task EarlyLossRequiresStableAbsenceAndNeverDeletesStaleIndex()
    {
        var fake=new Fake();
        int samples=0;
        int Count()=>++samples==1 ? 1 : 0;
        var h=new Hotplug(baseline,Count,()=>true,_=>{},0,1);
        var recovery=new Recovery(fake,new LayoutJournal("unused"),Count,1,500);
        using var lease=new DisplayLease(fake);
        var restored=await h.Wait(recovery,lease);
        Assert.True(samples>=5);
        lease.Abandon();
        Assert.True(h.CanRetry(restored));
    }
}
