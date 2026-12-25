using ScreenDeck.Core;
using ScreenDeck.Display;
using System.ComponentModel;
using Xunit;

namespace ScreenDeck.Tests;

public class LiveModeTests
{
    readonly Layout physical=RecoveryTests.Panel();
    readonly Layout initial;
    public LiveModeTests()
    {
        var host=physical.Active[0];
        var vdd=host with {Path="dev#PSCCDD0#one", Route=host.Route with {
            Source=host.Route.Source with {Id=3}, Target=host.Route.Target with {Id=4} }};
        initial=Extension.Candidates(physical,physical with {Paths=[host,vdd]},DisplayProfile.Standard).Single();
    }
    sealed class Fake(Layout layout):IDisplaySystem
    {
        public Layout Live=layout;
        public int Writes;
        public bool Reject;
        public Layout Read()=>Live;
        public void Apply(Layout plan){Writes++;Live=plan;}
        public void Validate(Layout plan){if(Reject)throw new Win32Exception(87);}
    }
    [Fact]
    public async Task ChangeKeepsThePhysicalScreenAndVirtualRoute()
    {
        var api=new Fake(initial);
        var result=await LiveMode.Change(physical,initial,DisplayProfile.Pad5,api,api.Read,()=>true,
            plan=>{Assert.True(Extension.Verified(physical,plan,api.Live));return Task.CompletedTask;});
        Assert.True(result.Applied);
        Assert.Equal(initial.Active[0],result.Plan.Active[0]);
        Assert.Equal(initial.Active[1].Route.Source,result.Plan.Active[1].Route.Source);
        Assert.Equal(2560u,initial.Modes[^1].A);
        Assert.Equal(2064u,api.Live.Modes[^1].A);
        Assert.Equal(144u,api.Live.Active[1].Route.Target.HzN);
    }
    [Fact]
    public async Task RejectedModeLeavesOriginalUntouched()
    {
        var api=new Fake(initial){Reject=true};
        var result=await LiveMode.Change(physical,initial,DisplayProfile.Pad5,api,api.Read,()=>true,_=>throw new Exception());
        Assert.False(result.Applied);
        Assert.Equal(0,api.Writes);
    }
    [Fact]
    public async Task RevertUnconfirmedChange()
    {
        var api=new Fake(initial);
        var result=await LiveMode.Change(physical,initial,DisplayProfile.Pad5,api,api.Read,()=>true,
            p=>p==initial?Task.CompletedTask:throw new TimeoutException());
        Assert.False(result.Applied);
        Assert.Same(initial,api.Live);
        Assert.Equal(2,api.Writes);
    }
    [Fact]
    public async Task StopWhenOwnershipChanges()
    {
        var api=new Fake(initial);
        int checks=0;
        await Assert.ThrowsAsync<InvalidOperationException>(()=>LiveMode.Change(physical,initial,DisplayProfile.Pad5,
            api,api.Read,()=>++checks==1,_=>Task.CompletedTask));
        Assert.Equal(0,api.Writes);
    }
    [Fact]
    public async Task DoNotOverwritePhysicalDrift()
    {
        var api=new Fake(initial);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>LiveMode.Change(physical,initial,DisplayProfile.Pad5,
            api,api.Read,()=>true,_=>{api.Live=RecoveryTests.Panel(width:1920);throw new TimeoutException();}));
        Assert.Equal(1,api.Writes);
    }
    [Fact]
    public async Task SamePipeHandlesTwoSequentialChanges()
    {
        var id=Guid.NewGuid();
        using var server=new ModePipe(id);
        foreach(var mode in new[]{DisplayProfile.Standard,DisplayProfile.Pad5})
        {
            var response=ModePipe.Request(id,mode);
            using var limit=new CancellationTokenSource(4000);
            while(!response.IsCompleted)
            {
                await server.Poll(p=>Task.FromResult(p==mode));
                await Task.Delay(10,limit.Token);
            }
            Assert.True(await response);
        }
    }
}
