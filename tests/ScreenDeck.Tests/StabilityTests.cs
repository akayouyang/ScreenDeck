using ScreenDeck.Display;
using ScreenDeck.Sunshine;
using Xunit;

namespace ScreenDeck.Tests;

// Virtual monotonic clock. No device handles, network or system display changes.
public class StabilityTests
{
    const string Prefix="[2026-12-25 19:10:00.000]: Info: ";

    [Fact]
    public void TenThousandSessionsWithGraceBoundaryAndProbes()
    {
        for(int i=0;i<10000;i++)
        {
            var a=new SessionActivity();
            long now=(long)i*1000000;
            void Send(string s)=>a.Observe(Prefix+s,now);
            Send("CLIENT CONNECTED");
            Send("Creating encoder [hevc_nvenc]");
            if(i%5==0)
            {
                Send("CLIENT CONNECTED");
                Send("CLIENT DISCONNECTED");
                Assert.False(a.Expired(now+60000));
            }
            now+=500;
            Send(i%3==0?"client: Ping Timeout":"CLIENT DISCONNECTED");
            Assert.False(a.Expired(now+60000));
            now+=40;
            Send("Async encoder teardown complete");
            Assert.False(a.Expired(now+14999));
            if(i%2==0)
            {
                now+=i%4==0?14999:6817;
                Send("Creating encoder [av1_nvenc]");
                Send("New streaming session started [active sessions: 1]");
                Send("CLIENT CONNECTED");
                Assert.False(a.Expired(now+60000));
                now+=10000;
                Send("CLIENT DISCONNECTED");
                now+=40;
                Send("Async encoder teardown complete");
            }
            Assert.True(a.Reliable);
            Assert.Equal(0,a.Clients);
            Assert.False(a.Expired(now+14999));
            Assert.True(a.Expired(now+15000));
        }
    }

    [Fact]
    public void ThousandSuccessiveResumesInOneSession()
    {
        var a=new SessionActivity();
        a.Observe(Prefix+"CLIENT CONNECTED",0);
        for(long t=0;t<20000000;t+=20000)
        {
            a.Observe(Prefix+"CLIENT DISCONNECTED",t+1);
            a.Observe(Prefix+"Async encoder teardown complete",t+20);
            a.Observe(Prefix+"CLIENT CONNECTED",t+15019);
            Assert.False(a.Expired(t+15020));
            Assert.Equal(1,a.Clients);
        }
        a.Observe(Prefix+"CLIENT DISCONNECTED",20000001);
        a.Observe(Prefix+"Async encoder teardown complete",20000002);
        Assert.True(a.Expired(20015002));
    }

    sealed class Desktop : IDisplaySystem
    {
        public Layout Current=RecoveryTests.Panel();
        public int Replays;
        public Layout Read()=>Current;
        public void Validate(Layout plan)=>LayoutPlanner.CheckBaseline(plan);
        public void Apply(Layout plan){Current=plan; Replays++;}
    }

    [Fact]
    public async Task HundredJournalCyclesWithAlternatingLayoutDrift()
    {
        var folder=Directory.CreateTempSubdirectory("ScreenDeck-Stability-");
        try
        {
            var journal=new LayoutJournal(folder.FullName);
            var desktop=new Desktop();
            var engine=new Recovery(desktop,journal,()=>0,0,2000);
            var ids=new HashSet<Guid>();
            for(int i=0;i<100;i++)
            {
                var snap=await engine.Prepare(true);
                Assert.True(ids.Add(snap.Id));
                bool changed=i%2==1;
                if(changed)desktop.Current=RecoveryTests.Panel(width:1920);
                Assert.Equal(changed,await engine.Restore(snap.Id,true));
                Assert.False(journal.IsPending);
                Assert.True(LayoutPlanner.Matches(snap.Baseline,desktop.Current));
            }
            Assert.Equal(50,desktop.Replays);
            Assert.Equal(100,folder.GetFiles("*.restored.json").Length);
        }
        finally {folder.Delete(true);}
    }
}
