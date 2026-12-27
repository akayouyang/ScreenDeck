using ScreenDeck.Core;
using ScreenDeck.Display;
using ScreenDeck.Sunshine;
using Xunit;

namespace ScreenDeck.Tests;

// Completely in-memory display API. The real journal is exercised under a
// temporary root so no installed agent or Windows desktop is involved.
public class OfflineSessionTests
{
    sealed class SimulatedDisplay(Layout layout):IDisplaySystem
    {
        public Layout Current=layout;
        public int PhysicalWrites;
        public Layout Read()=>Current;
        public void Validate(Layout plan)=>Assert.NotEmpty(plan.Active);
        public void Apply(Layout plan){
            if(!plan.Active.Any(x=>x.IsVdd))PhysicalWrites++;
            Current=plan;
        }
    }

    [Fact]
    public async Task HundredCyclesAcrossSavedPositionsDpiFailuresAndReconnects()
    {
        var temp=Directory.CreateTempSubdirectory("ScreenDeck-Sim-");
        try{
            var placements=new DockStore(temp.FullName);
            var presets=new StreamPreset(temp.FullName);
            var journal=new LayoutJournal(Path.Combine(temp.FullName,"layouts"));
            var hd=DisplayProfile.MatchedPortrait;
            var small=DisplayProfile.Seamless;
            int recovered=0,failedSwitch=0;
            for(int cycle=0;cycle<100;cycle++){
                var physical=RecoveryTests.Panel((uint)cycle+3);
                var api=new SimulatedDisplay(physical);
                int present=0;
                var recovery=new Recovery(api,journal,()=>present,0,1000);
                var snap=await recovery.Prepare(true);
                var host=physical.Active.Single();
                var v=host with {Path="sim#PSCCDD0#test",Route=host.Route with {
                    Source=host.Route.Source with {Id=5},Target=host.Route.Target with {Id=6}}};
                var profile=DockProfile.Default with {Edge=(DockEdge)(cycle%4),
                    Anchor=(EdgeAnchor)(cycle%3),OffsetMm=cycle%31-15};
                placements.Save(host.Path,small,profile);
                presets.Save(hd);
                var active=Extension.Candidates(physical,physical with {Paths=[host,v]},hd).Single();
                api.Current=LiveMode.AlignTablet(active,hd,placements);
                present=1;
                var previous=api.Current;
                var next=await LiveMode.Change(physical,previous,small,api,api.Read,
                    ()=>journal.IsPending && present==1,async expected=>{
                        Assert.True(Extension.Verified(physical,expected,api.Read()));
                        bool rollback=expected==previous;
                        await TabletScale.VerifyScale(rollback?hd:small,()=>true,
                            ()=>rollback || cycle%10==0 ? 192u :120u,()=>(0,1),_=>{},()=>Task.CompletedTask);
                    },true,placements);
                if(cycle%10==0){
                    Assert.False(next.Applied);
                    Assert.Same(previous,api.Read());
                    Assert.Equal(hd,presets.Read());
                    failedSwitch++;
                }else{
                    Assert.True(next.Applied);
                    presets.Save(small);
                    Assert.Equal(small,new StreamPreset(temp.FullName).Read());
                    var m=api.Current.Modes[^1];
                    Assert.Equal(profile.Desktop(2560,1440,small),(m.X,m.Y));
                }
                var activity=new SessionActivity();
                void Observe(string msg,long time)=>activity.Observe("[test]: Info: "+msg,time);
                Observe("CLIENT CONNECTED",0);
                Observe("CLIENT DISCONNECTED",1000);
                Observe("Async encoder teardown complete",1100);
                Assert.False(activity.Expired(16099));
                if(cycle%2==0){
                    Observe("CLIENT CONNECTED",15000);
                    Assert.False(activity.Expired(17000));
                    Observe("CLIENT DISCONNECTED",18000);
                    Observe("Async encoder teardown complete",18100);
                }
                Assert.True(activity.Expired(34000));
                present=0;
                bool drift=cycle%5==0;
                api.Current=drift?RecoveryTests.Panel(44,1,11,1920):physical;
                var fresh=new Recovery(api,new LayoutJournal(Path.Combine(temp.FullName,"layouts")),()=>present,0,1000);
                Assert.Equal(drift,await fresh.Restore(snap.Id,true));
                Assert.Equal(drift?1:0,api.PhysicalWrites);
                Assert.True(LayoutPlanner.Matches(physical,api.Read()));
                Assert.False(journal.IsPending);
                recovered++;
            }
            Assert.Equal(100,recovered);
            Assert.Equal(10,failedSwitch);
        }finally{temp.Delete(true);}
    }
}
