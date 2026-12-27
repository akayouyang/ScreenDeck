using ScreenDeck.Core;
using ScreenDeck.Display;
using Xunit;

namespace ScreenDeck.Tests;

public class ScaleAndAdviceTests
{
    static Task Tick()=>Task.CompletedTask;
    static DisplayProfile Small=>DisplayProfile.Seamless;
    static DisplayProfile Hd=>DisplayProfile.MatchedPortrait;

    [Fact]
    public async Task ClampedModeDoesNotOverwriteStoredHd(){
        int reads=0;
        await TabletScale.VerifyScale(Small,()=>true,()=>++reads==1?192u:120u,
            ()=>throw new Exception(),_=>throw new Exception(),Tick);
        Assert.Equal(3,reads);
    }

    [Fact]
    public async Task RequiresStableReadbackAndWritesOnce(){
        var samples=new Queue<uint>([120,120,120,192,120,192,192]);
        List<int> writes=[];
        await TabletScale.VerifyScale(Hd,()=>true,samples.Dequeue,()=>(-2,3),writes.Add,Tick);
        Assert.Equal([2],writes);
        Assert.Empty(samples);
    }

    [Fact]
    public async Task OwnershipLostDuringQueryPreventsWrite(){
        bool ours=true;
        await Assert.ThrowsAsync<IOException>(()=>TabletScale.VerifyScale(Hd,()=>ours,()=>120,
            ()=>{ours=false;return (0,4);},_=>throw new Exception(),Tick));
    }

    [Fact]
    public async Task UnsupportedScaleIsNeverWritten(){
        await Assert.ThrowsAsync<IOException>(()=>TabletScale.VerifyScale(Hd,()=>true,()=>120,
            ()=>(0,1),_=>throw new Exception(),Tick));
    }

    [Fact]
    public async Task DpiThatNeverSettlesFailsBounded(){
        int writes=0;
        await Assert.ThrowsAsync<IOException>(()=>TabletScale.VerifyScale(Small,()=>true,()=>192,
            ()=>(0,1),_=>writes++,Tick));
        Assert.Equal(1,writes);
    }

    [Fact]
    public void PhysicalAndLogicalErrorsAreDifferent(){
        var panel=DockProfile.Default;
        var hd=ModeAdvisor.Estimate(2560,1440,125,panel,Hd);
        Assert.InRange(hd.PixelRatio,.61,.64);
        Assert.InRange(hd.LogicalRatio!.Value,.98,1.02);
        var seamless=ModeAdvisor.Estimate(2560,1440,125,panel,Small);
        Assert.InRange(seamless.PixelRatio,.98,1.02);
        Assert.Equal(seamless.PixelRatio,seamless.LogicalRatio!.Value,6);
        Assert.Null(ModeAdvisor.Estimate(2560,1440,null,panel,Hd).LogicalRatio);
    }

    [Fact]
    public void RecommendsOnlySupportedModesWithKnownScale(){
        var catalog=new ModeCatalog();
        SizeEstimate? Best(SizeGoal goal,int? scale=125,bool portrait=true)
            =>ModeAdvisor.Best(goal,2560,1440,scale,DockProfile.Default,portrait,catalog);
        Assert.Null(Best(SizeGoal.Span));
        catalog.Add(Hd,false);catalog.Add(Small,false);
        Assert.Equal(Hd,Best(SizeGoal.Reading)!.Mode);
        Assert.Equal(Small,Best(SizeGoal.Span)!.Mode);
        Assert.Null(Best(SizeGoal.Span,150));
        Assert.Null(Best(SizeGoal.Reading,null));
        Assert.Null(Best(SizeGoal.Span,125,false));
        catalog.Add(Small,true);
        Assert.True(Best(SizeGoal.Span)!.WindowsListed);
        Assert.Equal(Hd,Best(SizeGoal.Reading)!.Mode);
        Assert.False(Best(SizeGoal.Reading)!.WindowsListed);
    }
}
