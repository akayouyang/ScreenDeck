using ScreenDeck.Core;
using System.Text;
using Xunit;

namespace ScreenDeck.Tests;

public class PortableDockTests
{
    static string Sample=>Encoding.UTF8.GetString(PortableDock.Encode(DisplayProfile.Seamless,DockProfile.Default));

    [Fact]
    public void EveryTabletPresetRoundTripsWithoutIdentities(){
        foreach(var preset in new[]{DisplayProfile.Seamless,DisplayProfile.MatchedLandscape,DisplayProfile.MatchedPortrait,
            DisplayProfile.Pad5,DisplayProfile.Pad5Landscape})
        foreach(var edge in Enum.GetValues<DockEdge>()){
            var dock=DockProfile.Default with {Edge=edge,OffsetMm=-9,Anchor=EdgeAnchor.Center};
            var bytes=PortableDock.Encode(preset,dock);
            Assert.Equal((preset,dock),PortableDock.Decode(bytes));
            Assert.DoesNotContain("Path",Encoding.UTF8.GetString(bytes));
            Assert.DoesNotContain("User",Encoding.UTF8.GetString(bytes));
        }
    }

    [Theory]
    [InlineData("784x1176@144","1176x784@144")]
    [InlineData("784x1176@144","vivo")]
    [InlineData("784x1176@144","999999999999x999@60")]
    [InlineData("vivo-pad5-pro","another-tablet")]
    [InlineData("\"Version\": 1","\"Version\": 2")]
    [InlineData("\"Version\": 1","\"Version\": 1,\"Version\": 1")]
    [InlineData("\"WidthMm\": 600","\"WidthMm\": 0")]
    [InlineData("\"WidthMm\": 600","\"WidthMm\": 600,\"WidthMm\": 700")]
    [InlineData("\"Left\"","99")]
    [InlineData("\"End\"","\"Invalid\"")]
    [InlineData("\"Version\": 1","\"Version\": 1,\"Path\":\"local\"")]
    public void RejectsUnknownData(string from,string to){
        var invalid=Sample.Replace(from,to);
        Assert.NotEqual(Sample,invalid);
        Assert.Throws<InvalidDataException>(()=>PortableDock.Decode(Encoding.UTF8.GetBytes(invalid)));
    }

    [Fact]
    public void BoundsBeforeParsing(){
        Assert.Throws<InvalidDataException>(()=>PortableDock.Decode(new byte[8193]));
        Assert.Throws<InvalidDataException>(()=>PortableDock.Decode(ReadOnlyMemory<byte>.Empty));
        Assert.Throws<InvalidDataException>(()=>PortableDock.Encode(DisplayProfile.Standard,DockProfile.Default));
    }
}
