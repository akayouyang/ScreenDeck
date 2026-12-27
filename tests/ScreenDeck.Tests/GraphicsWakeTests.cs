using System.Text;
using ScreenDeck.Display;
using ScreenDeck.Sunshine;
using Xunit;

namespace ScreenDeck.Tests;

public sealed class GraphicsWakeTests:IDisposable
{
    readonly DirectoryInfo root=Directory.CreateTempSubdirectory("ScreenDeck-Checks");
    public void Dispose()=>root.Delete(true);

    [Fact]
    public void DuplicateAdaptersMergeOnlyAttachedOutputs()
    {
        var cards=CaptureAdapter.Parse("""
            Device Name : NVIDIA GPU
            Output Name : DISPLAY1
            AttachedToDesktop : yes
            Device Name : AMD GPU
            Output Name : DISPLAY2
            AttachedToDesktop : no
            Device Name : NVIDIA GPU
            Output Name : DISPLAY10
            AttachedToDesktop : yes
            Device Name : Microsoft Basic Render Driver
            """);
        Assert.Equal(2,cards.Length);
        Assert.Equal(new[]{"DISPLAY1","DISPLAY10"},cards[0].Outputs);
        Assert.Empty(cards[1].Outputs);
    }

    [Theory]
    [InlineData("port = 47989\r\n# 中文\r\noutput_name = abc")]
    [InlineData("\uFEFF# adapter_name = commented\nlocale = zh\n")]
    [InlineData("")]
    public void AutomaticRoundTripPreservesAllOriginalBytes(string text)
    {
        var input=Encoding.UTF8.GetBytes(text);
        var next=AdapterPlan.Edit(input,"Test GPU");
        Assert.Equal("Test GPU",AdapterPlan.Current(next));
        Assert.Equal(input,AdapterPlan.Edit(next,""));
    }
    [Theory]
    [InlineData("adapter_name = GPU\nadapter_name = GPU2")]
    [InlineData("adapter_name = GPU # keep")]
    public void AmbiguousSettingsRejected(string text)=>
        Assert.Throws<InvalidDataException>(()=>AdapterPlan.Edit(Encoding.UTF8.GetBytes(text),"GPU"));
    [Fact]
    public void RejectsAdditionalSetting()=>
        Assert.Throws<InvalidDataException>(()=>AdapterPlan.Edit([],"GPU\nport = 0"));
    [Fact]
    public void TestBackupReplaceRollbackAndDriftOnCopies()
    {
        var files=new SunshineFiles(root.FullName);
        var original=Encoding.UTF8.GetBytes("locale = zh\r\nadapter_name = GPU A\r\nport = 47989");
        File.WriteAllBytes(files.Config,original);
        File.WriteAllText(files.Apps,"{}");
        var stage=Path.Combine(root.FullName,"plan");
        var p=AdapterPlan.Stage(files,stage,"GPU B");
        Assert.Equal(original,File.ReadAllBytes(files.Config));
        File.AppendAllText(files.Apps," ");
        Assert.Throws<IOException>(()=>p.Validate(files));
        File.WriteAllText(files.Apps,"{}");
        p.Validate(files);
        var backup=Path.Combine(root.FullName,"old");
        File.Replace(Path.Combine(stage,"sunshine.next.conf"),files.Config,backup);
        Assert.Equal("locale = zh\r\nadapter_name = GPU B\r\nport = 47989",File.ReadAllText(files.Config));
        File.Replace(backup,files.Config,null);
        Assert.Equal(original,File.ReadAllBytes(files.Config));
    }

    sealed class SimulatedDisplay:IDisplaySystem
    {
        public Layout Live=RecoveryTests.Panel();
        public Layout Read()=>Live;
        public void Apply(Layout _) => throw new Exception("Unexpected layout write");
        public void Validate(Layout _) => throw new Exception("Unexpected mode request");
    }
    [Fact]
    public async Task ResumeMatchedLayoutFinalizesOnlyOwnTransaction()
    {
        var journal=new LayoutJournal(root.FullName);
        var display=new SimulatedDisplay();
        var snap=journal.Save(display.Live,true);
        Assert.Equal(WakeResult.DifferentSession,await WakeRecovery.Reconcile(Guid.NewGuid(),journal,display,()=>Task.FromResult(true),1));
        Assert.True(journal.IsPending);
        Assert.Equal(WakeResult.Settled,await WakeRecovery.Reconcile(snap.Id,journal,display,()=>Task.FromResult(true),1));
        Assert.False(journal.IsPending);
        Assert.Equal(WakeResult.Idle,await WakeRecovery.Reconcile(snap.Id,journal,display,()=>Task.FromResult(true),1));
    }
    [Fact]
    public async Task ResumePreservesDriftAndLateAttach()
    {
        var journal=new LayoutJournal(root.FullName);
        var display=new SimulatedDisplay();
        var snap=journal.Save(display.Live,true);
        var calls=0;
        Assert.Equal(WakeResult.Active,await WakeRecovery.Reconcile(snap.Id,journal,display,()=>Task.FromResult(++calls==1),1));
        display.Live=RecoveryTests.Panel(width:1920);
        Assert.Equal(WakeResult.Review,await WakeRecovery.Reconcile(snap.Id,journal,display,()=>Task.FromResult(true),1));
        Assert.True(journal.IsPending);
    }
    [Fact]
    public async Task ResumeChecksDisplayAgainAfterFinalIdleProbe()
    {
        var journal = new LayoutJournal(root.FullName);
        var display = new SimulatedDisplay();
        var snap = journal.Save(display.Live, true);
        int probes = 0;
        var result = await WakeRecovery.Reconcile(snap.Id, journal, display, () =>
        {
            if (++probes == 2) display.Live = RecoveryTests.Panel(width:1920);
            return Task.FromResult(true);
        }, 1);
        Assert.Equal(WakeResult.Review, result);
        Assert.True(journal.IsPending);
    }
}
