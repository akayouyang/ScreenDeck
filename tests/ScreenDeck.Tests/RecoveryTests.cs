using ScreenDeck.Display;
using Xunit;

namespace ScreenDeck.Tests;

public sealed class RecoveryTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("ScreenDeckTests").FullName;
    LayoutJournal Journal => new(root);
    public void Dispose() => Directory.Delete(root,true);

    internal static Layout Panel(uint adapter=5,uint source=0,uint target=9,uint width=2560)
    {
        Adapter a = new(adapter,0);
        Source s = new(a,source,0,1);
        Target t = new(a,target,1,10,1,1,60000,1000,1,1,1);
        return new([new("panel","Panel",new(s,t,1))],
            [Mode.Desktop(s,width,1440,0,0), new Mode {Kind=2,Id=target,Adapter=a,A=123}]);
    }

    sealed class Screens : IDisplaySystem
    {
        public Layout Current = Panel();
        public int Writes;
        public bool Reject, Ignore;
        public Action? OnValidate,OnApply;
        public Layout Read() => Current;
        public void Validate(Layout plan)
        {
            OnValidate?.Invoke();
            if (Reject) throw new IOException("validation failed");
        }
        public void Apply(Layout plan)
        {
            Writes++;
            OnApply?.Invoke();
            if (!Ignore) Current=plan;
        }
    }

    readonly Screens api = new();
    Recovery Engine => new(api,Journal,()=>0,1,3000);

    [Fact]
    public async Task FreshProcessCanRecoverAndRebind()
    {
        var s = await Engine.Prepare(true);
        api.Current=Panel(22,1,11,1920);
        Assert.True(await Engine.Restore(s.Id,true));
        Assert.Equal(1,api.Writes);
        Assert.Equal(22u,api.Current.Modes[0].Adapter.Low);
        Assert.Equal(11u,api.Current.Modes[1].Id);
        Assert.Equal(123u,api.Current.Modes[1].A);
        Assert.True(LayoutPlanner.Matches(s.Baseline,api.Current));
        Assert.False(Journal.IsPending);
        Assert.True(File.Exists(Journal.FileName(s.Id)));
    }

    [Fact]
    public async Task AlreadyRestoredIsReadOnly()
    {
        var s=await Engine.Prepare(true);
        api.Current=Panel(15,3,44);
        Assert.False(await Engine.Restore(s.Id,false));
        Assert.Equal(0,api.Writes);
    }

    [Fact]
    public async Task ValidationFailureRetainsPendingRecord()
    {
        var s=await Engine.Prepare(true);
        api.Current=Panel(width:1280);
        api.Reject=true;
        await Assert.ThrowsAsync<IOException>(()=>Engine.Restore(s.Id,true));
        Assert.True(Journal.IsPending);
        Assert.Equal(0,api.Writes);
    }

    [Fact]
    public async Task SuccessCodeWithoutRestoredGeometryIsFailure()
    {
        var s=await Engine.Prepare(true);
        api.Current=Panel(width:1280);
        api.Ignore=true;
        await Assert.ThrowsAsync<TimeoutException>(()=>Engine.Restore(s.Id,true));
        Assert.True(Journal.IsPending);
        Assert.Equal(1,api.Writes);
    }

    [Fact]
    public async Task UnexpectedHardwareBlocksReplay()
    {
        var s=await Engine.Prepare(true);
        api.Current.Paths[0]=api.Current.Paths[0] with {Path="new monitor"};
        await Assert.ThrowsAsync<TimeoutException>(()=>Engine.Restore(s.Id,true));
        Assert.True(Journal.IsPending);
        Assert.Equal(0,api.Writes);
    }

    [Fact]
    public async Task StaleTransactionCannotClearOrReplaceBackup()
    {
        var s=await Engine.Prepare(true);
        Assert.Throws<IOException>(()=>Journal.Save(Panel(),true));
        await Assert.ThrowsAsync<IOException>(()=>Engine.Restore(Guid.NewGuid(),true));
        Assert.Equal(s.Id,LayoutJournal.Load(Journal.Pending).Id);
    }

    [Fact]
    public async Task CorruptionFailsClosed()
    {
        var s=await Engine.Prepare(true);
        File.WriteAllText(Journal.Pending,File.ReadAllText(Journal.Pending).Replace("2560","1080"));
        await Assert.ThrowsAsync<InvalidDataException>(()=>Engine.Restore(s.Id,true));
        Assert.Equal(0,api.Writes);
    }

    [Fact]
    public async Task ReadOnlyGuardNeverWrites()
    {
        var s=await Engine.Prepare(true);
        api.Current=Panel(width:1920);
        await Assert.ThrowsAsync<IOException>(()=>Engine.Restore(s.Id,false));
        Assert.Equal(0,api.Writes);
        Assert.True(Journal.IsPending);
    }

    [Fact]
    public void MissingTimingAndPrimaryAreRejected()
    {
        var l=Panel();
        l.Modes[0]=l.Modes[0] with {X=100};
        Assert.Throws<InvalidDataException>(()=>LayoutPlanner.CheckBaseline(l));
        Assert.Throws<InvalidDataException>(()=>LayoutPlanner.CheckBaseline(Panel() with {Modes=[]}));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("different")]
    [InlineData("after-validation")]
    [InlineData("after-apply")]
    public async Task ConflictingCopiesNeverCloseTransaction(string when)
    {
        var s=await Engine.Prepare(true);
        api.Current=Panel(width:1920);
        string original=Journal.FileName(s.Id);
        void ReplaceOriginal()
        {
            var other=new LayoutJournal(Path.Combine(root,"alternative"));
            other.Save(Panel(width:1920),false,s.Id);
            File.Copy(other.FileName(s.Id),original,true);
        }
        if(when=="missing")File.Delete(original);
        if(when=="different")ReplaceOriginal();
        if(when=="after-validation")api.OnValidate=ReplaceOriginal;
        if(when=="after-apply")api.OnApply=ReplaceOriginal;
        var error=await Record.ExceptionAsync(()=>Engine.Restore(s.Id,true));
        Assert.True(error is IOException or InvalidDataException);
        Assert.Equal(when=="after-apply"?1:0,api.Writes);
        Assert.True(Journal.IsPending);
    }

    [Fact]
    public async Task WakeRechecksOriginalAfterIdleProbe()
    {
        var s=await Engine.Prepare(true);
        int probes=0;
        var result=await WakeRecovery.Reconcile(s.Id,Journal,api,()=>{
            if(++probes==2)File.Delete(Journal.FileName(s.Id));
            return Task.FromResult(true);
        },1);
        Assert.Equal(WakeResult.Review,result);
        Assert.True(Journal.IsPending);
        Assert.Equal(0,api.Writes);
    }
}
