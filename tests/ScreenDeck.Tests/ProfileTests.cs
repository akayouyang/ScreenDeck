using ScreenDeck.Core;
using ScreenDeck.Display;
using Xunit;

namespace ScreenDeck.Tests;

public class ProfileTests
{
    [Fact]
    public void VivoStaysPortraitWithoutRotation()
    {
        var request=DisplayProfile.Parse("vivo");
        Assert.Equal("2064x3096@144",request.ToString());
        var physical=RecoveryTests.Panel();
        var host=physical.Paths[0];
        var vdd=host with {Path="dev#PSCCDD0#one", Route=host.Route with {
            Source=host.Route.Source with {Id=3}, Target=host.Route.Target with {Id=4} }};
        var attached=physical with {Paths=[host,vdd]};
        var plan=Extension.Candidates(physical,attached,request).Single();
        var display=plan.Paths[1];
        var m=plan.Desktop(display);
        Assert.Equal((2064u,3096u,2560,0),(m.A,m.B,m.X,m.Y));
        Assert.Equal(1u,display.Route.Target.Rotation);
        Assert.Equal(144u,display.Route.Target.HzN);
        Assert.True(Extension.Verified(physical,plan,plan));
        var slower=display with {Route=display.Route with {Target=display.Route.Target with {HzN=60}}};
        Assert.False(Extension.Verified(physical,plan,plan with {Paths=[plan.Paths[0],slower]}));
    }

    [Theory]
    [InlineData("0x3096@144")]
    [InlineData("2064x3096@0")]
    [InlineData("3096x2064@241")]
    [InlineData("2064x3096")]
    [InlineData("1920x1080@60@144")]
    [InlineData("8193x1080@60")]
    public void InvalidRequestRejected(string input)
    {
        var error=Record.Exception(()=>DisplayProfile.Parse(input));
        Assert.True(error is FormatException or ArgumentOutOfRangeException);
    }

    [Fact]
    public void SettingsRoundTripAndRejectInvalidReplacement()
    {
        var dir=Directory.CreateTempSubdirectory();
        try
        {
            string path=Path.Combine(dir.FullName,"display.json");
            var profile=new ProfileStore(path);
            Assert.Equal(DisplayProfile.Standard,profile.Load());
            profile.Save(DisplayProfile.Pad5);
            Assert.Equal(DisplayProfile.Pad5,new ProfileStore(path).Load());
            profile.Save(DisplayProfile.Parse("1800x1200@60"));
            Assert.Throws<ArgumentOutOfRangeException>(()=>profile.Save(new(0,0,0)));
            Assert.Equal("1800x1200@60",profile.Load().ToString());
            File.WriteAllText(path,"{}");
            Assert.Throws<ArgumentOutOfRangeException>(()=>profile.Load());
        }
        finally {dir.Delete(true);}
    }
}
