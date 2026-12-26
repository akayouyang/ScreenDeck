using ScreenDeck.Core;
using Xunit;

namespace ScreenDeck.Tests;

public class ModeCatalogTests
{
    [Fact]
    public void PortraitOrWrongRateDoesNotImplyLandscapeSupport()
    {
        var c=new ModeCatalog();
        c.Add(DisplayProfile.Pad5,false);
        c.Add(new(3096,2064,60),true);
        var target=DisplayProfile.Parse("vivo-landscape");
        Assert.Equal("3096x2064@144",target.ToString());
        Assert.Equal(DisplayProfile.Pad5,DisplayProfile.Parse("vivo"));
        Assert.True(c.NeedsLandscapeCheck(target));
        Assert.False(c.NeedsLandscapeCheck(DisplayProfile.Pad5));
        Assert.False(c.NeedsLandscapeCheck(null));
        Assert.Equal(new uint[]{60},c.Rates(3096,2064));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExactLandscapeMatchRetainsItsSource(bool windows)
    {
        var c=new ModeCatalog();
        var target=DisplayProfile.Pad5Landscape;
        c.Add(target,windows);
        Assert.False(c.NeedsLandscapeCheck(target));
        Assert.Equal(windows?"Windows 已列出":"Parsec 已配置",c.Source(target));
        Assert.Equal(new uint[]{144},c.Rates(3096,2064));
    }

    [Theory]
    [InlineData("2064 × 3096","144","2064x3096@144")]
    [InlineData(" 1920X1080 "," 120 ","1920x1080@120")]
    [InlineData("320x8192","24","320x8192@24")]
    [InlineData("1920x1080","240","1920x1080@240")]
    public void ReadsSizeAndFrequency(string size,string rate,string expected)
    {
        Assert.True(ModeCatalog.TryRead(size,rate,out var p));
        Assert.Equal(expected,p!.ToString());
    }
    [Theory]
    [InlineData("1920x","60")]
    [InlineData("1920x1080x120","60")]
    [InlineData("1920x1080","60.5")]
    [InlineData("1920x1080","241")]
    [InlineData("1920x1080","0")]
    [InlineData("319x1080","60")]
    [InlineData("8193x1080","60")]
    [InlineData("999999999999999x1080","60")]
    public void InvalidModesCannotLaunch(string size,string rate)
    {
        Assert.False(ModeCatalog.TryRead(size,rate,out var profile));
        Assert.Null(profile);
    }

    [Fact]
    public void SeparatesRatesByOrientationAndTracksSource()
    {
        var c=new ModeCatalog();
        c.Add(DisplayProfile.Pad5,false);
        c.Add(new(3096,2064,90),true);
        c.Add(new(2064,3096,60),true);
        c.Add(new(2064,3096,999),true);
        Assert.Equal("Parsec 已配置",c.Source(DisplayProfile.Pad5));
        c.Add(DisplayProfile.Pad5,true);
        Assert.Equal("Windows 已列出",c.Source(DisplayProfile.Pad5));
        Assert.Equal(new uint[]{60,144},c.Rates(2064,3096));
        Assert.Equal(new uint[]{90},c.Rates(3096,2064));
    }
}
