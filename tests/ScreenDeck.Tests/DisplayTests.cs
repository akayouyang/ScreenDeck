using ScreenDeck.Display;
using ScreenDeck.Sunshine;
using Xunit;

namespace ScreenDeck.Tests;

public class DisplayTests
{
    static readonly MonitorPath Host = new("panel","Host","a",0,0,2560,1440,60,1,1);
    static readonly MonitorPath Vdd = Host with { Path="x#PSCCDD0#y", Source="b", X=2560 };

    [Fact]
    public void OnlyIndependentExtensionIsReady()
    {
        Assert.True(Topology.IsExtension([Host],[Host,Vdd]));
        Assert.False(Topology.IsExtension([Host],[Host,Vdd with { Source="a", X=0 }]));
        Assert.False(Topology.IsExtension([Host],[Host]));
        Assert.False(Topology.IsExtension([Host],[Host with { Width=1280 },Vdd]));
        Assert.False(Topology.IsExtension([Host],[Host,Vdd,Vdd]));
        Assert.False(Topology.IsExtension([Host,Vdd],[Host,Vdd,Vdd]));
    }

    [Fact]
    public void InstanceCounterIgnoredButPortAndEdidMatter()
    {
        Guid Id(int counter, int port, byte value=1) =>
            OutputIdentity.Compute("path", $@"DISPLAY\ABC\1&123&{counter}&UID{port}", [value]);
        Assert.Equal(Id(1,1),Id(2,1));
        Assert.NotEqual(Id(1,1),Id(1,2));
        Assert.NotEqual(Id(1,1),Id(1,1,2));
    }

    [Fact]
    public void MissingEdidUsesDevicePath()
    {
        Assert.NotEqual(OutputIdentity.Compute("x","a",null),OutputIdentity.Compute("y","a",null));
        Assert.Equal(OutputIdentity.Compute("x","a",null),OutputIdentity.Compute("x","b",[]));
    }
}
