using ScreenDeck.Core;
using ScreenDeck.Display;
using Xunit;

namespace ScreenDeck.Tests;

public sealed class DockTests : IDisposable
{
    readonly DirectoryInfo folder=Directory.CreateTempSubdirectory("Placement-");
    DockStore Store=>new(folder.FullName);
    static DisplayProfile Tablet=>DisplayProfile.Seamless;
    static DockProfile Base=>DockProfile.Default;
    public void Dispose()=>folder.Delete(true);

    [Theory]
    [InlineData(DockEdge.Left,EdgeAnchor.Start,-784,0)]
    [InlineData(DockEdge.Left,EdgeAnchor.Center,-784,132)]
    [InlineData(DockEdge.Left,EdgeAnchor.End,-784,264)]
    [InlineData(DockEdge.Right,EdgeAnchor.Center,2560,132)]
    [InlineData(DockEdge.Top,EdgeAnchor.Start,0,-1176)]
    [InlineData(DockEdge.Top,EdgeAnchor.Center,888,-1176)]
    [InlineData(DockEdge.Bottom,EdgeAnchor.End,1776,1440)]
    public void SharedEdge(DockEdge edge,EdgeAnchor anchor,int x,int y)
        =>Assert.Equal((x,y),(Base with {Edge=edge,Anchor=anchor}).Desktop(2560,1440,Tablet));

    [Theory]
    [InlineData(710,170,DockEdge.Right,EdgeAnchor.Center)]
    [InlineData(-90,137,DockEdge.Left,EdgeAnchor.Start)]
    [InlineData(-90,205,DockEdge.Left,EdgeAnchor.End)]
    [InlineData(91,-150,DockEdge.Top,EdgeAnchor.Start)]
    [InlineData(300,500,DockEdge.Bottom,EdgeAnchor.Center)]
    public void DragSnapsToSharedAnchor(double x,double y,DockEdge edge,EdgeAnchor anchor)
        =>Assert.Equal(Base with {Edge=edge,Anchor=anchor},Base.Snap(x,y,Tablet));

    [Fact]
    public void RejectsGapOverlapAndCorner(){
        Assert.Throws<InvalidDataException>(()=>Base.Capture(2560,1440,Tablet,-785,0));
        Assert.Throws<InvalidDataException>(()=>Base.Capture(2560,1440,Tablet,-783,0));
        Assert.Throws<InvalidDataException>(()=>Base.Capture(2560,1440,Tablet,-784,1440));
    }

    [Theory]
    [InlineData(-784,264)]
    [InlineData(2560,-37)]
    [InlineData(300,-1176)]
    [InlineData(1200,1440)]
    public void CanImportExistingWindowsPosition(int x,int y){
        var saved=Base.Capture(2560,1440,Tablet,x,y);
        var result=saved.Desktop(2560,1440,Tablet);
        Assert.InRange(Math.Abs(result.X-x),0,2);
        Assert.InRange(Math.Abs(result.Y-y),0,2);
    }

    [Fact]
    public void MmScalesWithResolution(){
        var moved=Base with {OffsetMm=-17};
        Assert.Equal((-784,192),moved.Desktop(2560,1440,Tablet));
        Assert.Equal((-784,1560),moved.Desktop(5120,2880,Tablet));
        Assert.Throws<InvalidDataException>(()=>(Base with {OffsetMm=300}).Desktop(2560,1440,Tablet));
        Assert.Throws<InvalidDataException>(()=>(Base with {Edge=DockEdge.Top,OffsetMm=-900}).Desktop(2560,1440,Tablet));
        Assert.Throws<InvalidDataException>(()=>(Base with {WidthMm=0}).Check());
    }

    [Fact]
    public void SeparateFilesAndBackup(){
        Store.Save("panel",Tablet,Base);
        Store.Save("PANEL",Tablet,Base with {OffsetMm=5});
        Assert.Equal(5,Store.Load("panel",Tablet)!.OffsetMm);
        Assert.Null(Store.Load("other",Tablet));
        Assert.Null(Store.Load("panel",DisplayProfile.MatchedPortrait));
        Assert.Single(folder.GetFiles("*.bak",SearchOption.AllDirectories));
        Assert.Empty(folder.GetFiles("*.tmp",SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{")]
    [InlineData("{\"Version\":2,\"Profile\":null}")]
    [InlineData("{\"Version\":1,\"Profile\":{\"Edge\":1}}")]
    public void NeverOverwriteUnknownFiles(string contents){
        Store.Save("panel",Tablet,Base);
        var file=folder.GetFiles("*.json",SearchOption.AllDirectories).Single();
        File.WriteAllText(file.FullName,contents);
        Assert.Throws<InvalidDataException>(()=>Store.Save("panel",Tablet,Base));
        Assert.Equal(contents,File.ReadAllText(file.FullName));
    }

    [Fact]
    public void RepairPreservesDamagedFileAndPriorVersion(){
        Store.Save("panel",Tablet,Base);
        Store.Save("panel",Tablet,Base with {OffsetMm=5});
        var file=folder.GetFiles("*.json",SearchOption.AllDirectories).Single();
        File.WriteAllText(file.FullName,"truncated");
        Assert.Equal(Base,Store.Previous("panel",Tablet));
        Assert.Throws<IOException>(()=>Store.Repair("panel",Tablet,Base with {OffsetMm=2}));
        Store.Repair("panel",Tablet,Base);
        Assert.Equal(Base,Store.Load("panel",Tablet));
        Assert.Equal(Base,Store.Previous("panel",Tablet));
        var broken=folder.GetFiles("*.invalid-*",SearchOption.AllDirectories).Single();
        Assert.Equal("truncated",File.ReadAllText(broken.FullName));
        Assert.Throws<IOException>(()=>Store.Repair("panel",Tablet,Base));
    }

    [Fact]
    public void NeverDowngradeANewerLayout(){
        Store.Save("panel",Tablet,Base);
        Store.Save("panel",Tablet,Base with {OffsetMm=5});
        var file=folder.GetFiles("*.json",SearchOption.AllDirectories).Single();
        const string newer="{\"Version\":99,\"Arbitrary\":true}";
        File.WriteAllText(file.FullName,newer);
        Assert.Throws<InvalidDataException>(()=>Store.Repair("panel",Tablet,Base));
        Assert.Equal(newer,File.ReadAllText(file.FullName));
    }

    [Fact]
    public void ApplyOnlyMatchingProfileAndFallbackOnDamage(){
        var panel=RecoveryTests.Panel();
        var host=panel.Active[0];
        var v=host with {Path="dev#PSCCDD0#one",Route=host.Route with {
            Source=host.Route.Source with {Id=3},Target=host.Route.Target with {Id=4}}};
        var live=Extension.Candidates(panel,panel with {Paths=[host,v]},Tablet).Single();
        Store.Save("panel",Tablet,Base with {Edge=DockEdge.Right,Anchor=EdgeAnchor.Center});
        var updated=LiveMode.AlignTablet(live,Tablet,Store);
        Assert.Equal((2560,132),(updated.Modes[^1].X,updated.Modes[^1].Y));
        Assert.Equal(0,live.Modes[^1].Y);
        Assert.Equal(live.Modes[0],updated.Modes[0]);
        File.WriteAllText(folder.GetFiles("*.json",SearchOption.AllDirectories).Single().FullName,"bad");
        var restored=LiveMode.AlignTablet(live,Tablet,Store);
        Assert.Equal((-784,264),(restored.Modes[^1].X,restored.Modes[^1].Y));
    }

    [Fact]
    public void LayoutGridNeverCreatesGapOrOverlap(){
        foreach(var edge in Enum.GetValues<DockEdge>())
        foreach(var anchor in Enum.GetValues<EdgeAnchor>())
        foreach(var mode in new[]{Tablet,DisplayProfile.MatchedPortrait,DisplayProfile.MatchedLandscape,DisplayProfile.Pad5,DisplayProfile.Pad5Landscape})
        for(int delta=-500;delta<=500;delta++){
            var d=Base with {Edge=edge,Anchor=anchor,OffsetMm=delta};
            var (x,y)=d.Place(2560,1440,mode.Width,mode.Height);
            bool shared=d.Vertical?Math.Round(y)<1440 && Math.Round(y)+mode.Height>0:
                Math.Round(x)<2560 && Math.Round(x)+mode.Width>0;
            if(!shared){Assert.Throws<InvalidDataException>(()=>d.Desktop(2560,1440,mode));continue;}
            var (a,b)=d.Desktop(2560,1440,mode);
            Assert.True(d.Vertical?a+mode.Width==0 || a==2560:b+mode.Height==0 || b==1440);
        }
    }
}
