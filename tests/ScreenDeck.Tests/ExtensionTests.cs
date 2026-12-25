using ScreenDeck.Display;
using Xunit;

namespace ScreenDeck.Tests;

public class ExtensionTests
{
    readonly Layout baseline=RecoveryTests.Panel();

    Layout Plugged()
    {
        var host=baseline.Active[0];
        var clone=host with { Path="monitor#PSCCDD0#slot", Label="VDD",
            Route=host.Route with { Target=host.Route.Target with { Id=2 } } };
        var free=clone with { Route=clone.Route with { Source=clone.Route.Source with { Id=1 },Flags=0 } };
        return new([host,clone,free],baseline.Modes);
    }

    [Fact]
    public void VirtualIndicesPreserveSourceAndOmitDesktopHint()
    {
        var r=baseline.Paths[0].Route with {Flags=9};
        var encoded=DisplayConfig.Encode(r);
        Assert.Equal(0xffffu,encoded.Source.Mode);
        Assert.Equal(0x1ffffu,encoded.Target.Mode);
        Assert.Equal(r,DisplayConfig.Decode(encoded));
        var unknown=r with {Target=r.Target with {Mode=uint.MaxValue}};
        Assert.Equal(unknown,DisplayConfig.Decode(DisplayConfig.Encode(unknown)));
        Assert.Equal(baseline.Paths[0].Route,DisplayConfig.Encode(baseline.Paths[0].Route));
    }

    [Fact]
    public void SameNumericSourceOnSeparateAdaptersIsIndependent()
    {
        var inventory=Plugged();
        var v=inventory.Paths[1].Route;
        var adapter=new Adapter(12,0);
        inventory.Paths[1]=inventory.Paths[1] with { Route=new(
            v.Source with { Adapter=adapter },v.Target with { Adapter=adapter },9) };
        var plan=Extension.Candidates(baseline,inventory).First();
        Assert.Equal(0u,plan.Paths[0].Route.Source.Id);
        Assert.Equal(0u,plan.Paths[1].Route.Source.Id);
        Assert.NotEqual(plan.Paths[0].Route.Source.Adapter,plan.Paths[1].Route.Source.Adapter);
        Assert.Equal(9u,plan.Paths[1].Route.Flags);
        Assert.True(Extension.Verified(baseline,plan,plan));
    }

    [Fact]
    public void BreaksCloneWithoutMovingHost()
    {
        var cloned=Plugged();
        var selected=Extension.Candidates(baseline,cloned).Single();
        Assert.False(Extension.Verified(baseline,selected,cloned));
        Assert.True(Extension.Verified(baseline,selected,selected));
        var v=selected.Active.Single(p=>p.IsVdd);
        Assert.Equal(2560,selected.Desktop(v).X);
        Assert.Equal(1u,v.Route.Source.Id);
        Assert.Equal(0,selected.Desktop(selected.Paths[0]).X);
    }

    [Fact]
    public void SourceCollisionIsNotAnExtension()
    {
        var l=Plugged();
        Assert.Empty(Extension.Candidates(baseline,l with {Paths=l.Active}));
    }

    [Fact]
    public void SingleRouteVddCanReserveCloneSource()
    {
        var l=Plugged();
        var host=l.Paths[0];
        var alternative=host with {Route=host.Route with {Source=host.Route.Source with {Id=1},Flags=0}};
        var plan=Extension.Candidates(baseline,l with {Paths=[..l.Active,alternative]}).Single();
        Assert.Equal(1u,plan.Paths[0].Route.Source.Id);
        Assert.Equal(0u,plan.Paths[1].Route.Source.Id);
        Assert.True(Extension.Verified(baseline,plan,plan));
        Assert.True(LayoutPlanner.Matches(baseline,Extension.WithoutVdd(plan)));
    }

    [Fact]
    public void NewPhysicalMonitorPreventsExtension()
    {
        var l=Plugged();
        var altered=l with {Paths=[..l.Paths,l.Paths[0] with {Path="usb"}]};
        Assert.Throws<IOException>(()=>Extension.Candidates(baseline,altered).ToArray());
    }

    [Fact]
    public void RefusesUnexpectedTimingOrAdditionalVdd()
    {
        var l=Plugged();
        var plan=Extension.Candidates(baseline,l).Single();
        var v=plan.Paths[1];
        var slow=v with { Route=v.Route with {Target=v.Route.Target with {HzN=30}}};
        Assert.False(Extension.Verified(baseline,plan,plan with {Paths=[plan.Paths[0],slow]}));
        Assert.Throws<IOException>(()=>Extension.Candidates(baseline,l with {
            Paths=[..l.Paths,v with {Path="monitor#PSCCDD0#second"}]}).ToArray());
    }

    [Fact]
    public void PreserveInactivePanelAndOriginalCloneGroup()
    {
        var host=baseline.Paths[0];
        var panel=host with {Path="internal",Route=host.Route with {Flags=0}};
        var saved=baseline with {Paths=[host,panel]};
        var live=Plugged();
        var candidate=Extension.Candidates(saved,live with {Paths=[..live.Paths,panel]}).Single();
        Assert.DoesNotContain(candidate.Paths,p=>p.Path=="internal");

        var mirror=host with {Path="mirror",Route=host.Route with {
            Target=host.Route.Target with {Id=8,Mode=2}}};
        var group=new Layout([host,mirror],[..baseline.Modes,baseline.Modes[1] with {Id=8}]);
        var restored=LayoutPlanner.Restore(group,group);
        Assert.Equal(restored.Paths[0].Route.Source,restored.Paths[1].Route.Source);
        Assert.True(LayoutPlanner.Matches(group,restored));
    }
}



