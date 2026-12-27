using ScreenDeck.Display;
using System.Text.Json;
using Xunit;

namespace ScreenDeck.Tests;

public class HostStatusTests
{
    readonly MonitorPath panel=new("LG","Test predicted=...","D1",0,0,2560,1440,165,1,1);
    readonly MonitorPath vdd=new("v#PSCCDD0#virtual","Parsec","D2",-784,264,784,1176,144,1,1);
    readonly SessionStamp active=new(true,Guid.NewGuid(),1,true);
    readonly SessionStamp idle=new(false,null,0,false);

    [Fact]
    public void RoundTripStructuredStatus(){
        var json=JsonSerializer.Serialize(new HostStatus(1,active,[panel,vdd]));
        var result=HostStatus.Read(json);
        Assert.Equal(active,result.Session);
        Assert.Equal(panel,result.Screens[0]);
        Assert.Equal(vdd,result.Screens[1]);
    }
    [Fact]
    public async Task ANewTransactionMustReSamplePaths(){
        int calls=0,reads=0;
        var next=active with {Pending=Guid.NewGuid()};
        var result=await HostStatus.Sample(()=>++calls==1?active:next,()=>{reads++;return [panel,vdd];},0);
        Assert.Equal(next,result.Session);
        Assert.Equal(2,reads);
    }
    [Fact]
    public async Task RapidEventsDoNotProduceAMixedStatus(){
        int calls=0;
        await Assert.ThrowsAsync<IOException>(()=>HostStatus.Sample(()=>++calls%2==0?active:idle,()=>[panel,vdd],0));
        Assert.Equal(8,calls);
    }
    [Fact]
    public async Task RetriesAnIncompleteReadyDisplay(){
        int tries=0;
        var result=await HostStatus.Sample(()=>active,()=>++tries==1?[panel]:[panel,vdd],0);
        Assert.Equal(active,result.Session);
        Assert.Equal(2,tries);
    }
    [Fact]
    public void RejectCloneMissingAndDuplicate(){
        Assert.Throws<InvalidDataException>(()=>new HostStatus(1,active,[panel,vdd with {Source="d1"}]).Checked());
        Assert.Throws<InvalidDataException>(()=>new HostStatus(1,active,[panel]).Checked());
        Assert.Throws<InvalidDataException>(()=>new HostStatus(1,idle,[panel,vdd]).Checked());
        Assert.Throws<InvalidDataException>(()=>new HostStatus(1,idle,[panel,panel]).Checked());
        Assert.Throws<InvalidDataException>(()=>new HostStatus(1,active with {Pending=null},[panel,vdd]).Checked());
        Assert.Throws<InvalidDataException>(()=>new HostStatus(2,idle,[panel]).Checked());
    }
    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{\"Version\":1,\"Session\":{},\"Screens\":[]}")]
    public void UnreadableStatusIsNeverIdle(string text)=>Assert.Throws<InvalidDataException>(()=>HostStatus.Read(text));

    [Fact]
    public void RejectStaleManualStopAfterSunshineStarted(){
        var manual=active with {Managed=false};
        var id=manual.Pending!.Value;
        Assert.True(manual.CanStop(id,false));
        Assert.False(manual.CanStop(Guid.NewGuid(),false));
        Assert.False(manual.CanStop(id,true));
        Assert.False(active.CanStop(id,false));
        Assert.True(active.CanStop(id,true));
        Assert.False(idle.CanStop(Guid.Empty,false));
    }
}
