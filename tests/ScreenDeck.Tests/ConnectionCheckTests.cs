using ScreenDeck.Core;
using Xunit;

namespace ScreenDeck.Tests;

public class ConnectionCheckTests
{
    static readonly ConnectionCheck Idle=new(false,false,0,false,true,true,true,true,DisplayProfile.Seamless);
    static readonly ConnectionCheck Live=Idle with {Ready=true,Managed=true,Pending=true,Present=1,
        Actual=DisplayProfile.Seamless,Scale=125};

    [Fact]
    public void PendingAndForeignTakePriority(){
        Assert.Equal(HealthCode.Recovery,(Idle with {Pending=true,DriverOk=false,Server=false}).Code());
        Assert.Equal(HealthCode.Transition,(Idle with {Pending=true,Present=1}).Code());
        Assert.Equal(HealthCode.Transition,(Live with {Present=2}).Code());
        Assert.Equal(HealthCode.Foreign,(Idle with {Present=1}).Code());
        Assert.Equal(HealthCode.Manual,(Live with {Managed=false}).Code());
    }

    [Fact]
    public void StartupChecksBeforeConnecting(){
        Assert.Equal(HealthCode.Driver,(Idle with {DriverOk=false}).Code());
        Assert.Equal(HealthCode.Server,(Idle with {Server=false}).Code());
        Assert.Equal(HealthCode.Entry,(Idle with {Integrated=false}).Code());
        Assert.Equal(HealthCode.Mode,(Idle with {ModeKnown=false}).Code());
        Assert.Equal(HealthCode.Available,Idle.Code());
    }

    [Fact]
    public void ReadyDoesNotImplyCorrectDpiOrResolution(){
        Assert.Equal(HealthCode.MissingOutput,(Live with {Actual=null}).Code());
        Assert.Equal(HealthCode.Mismatch,(Live with {Actual=DisplayProfile.Pad5}).Code());
        Assert.Equal(HealthCode.DpiUnknown,(Live with {Scale=null}).Code());
        Assert.Equal(HealthCode.DpiMismatch,(Live with {Scale=200}).Code());
        Assert.Equal(HealthCode.Running,Live.Code());
        Assert.Equal(HealthCode.Running,(Live with {Preset=DisplayProfile.Pad5,Actual=DisplayProfile.Pad5,Scale=null}).Code());
        Assert.Equal(HealthCode.DpiMismatch,(Live with {Preset=DisplayProfile.MatchedPortrait,Actual=DisplayProfile.MatchedPortrait}).Code());
    }
}
