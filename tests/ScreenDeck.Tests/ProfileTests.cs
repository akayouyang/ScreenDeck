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

    [Theory]
    [InlineData("""{"Width":784,"Height":1176,"Hz":144,"Future":7}""")]
    [InlineData("""{"Width":784,"Height":1176,"Hz":60,"Hz":144}""")]
    [InlineData("""{"Width":784}""")]
    [InlineData("broken")]
    public void ManualSavePreservesUnreadableOrNewerData(string text)
    {
        var dir=Directory.CreateTempSubdirectory();
        try{
            var path=Path.Combine(dir.FullName,"manual.json");
            File.WriteAllText(path,text);
            var store=new ProfileStore(path);
            Assert.Throws<InvalidDataException>(()=>store.Save(DisplayProfile.Pad5));
            Assert.Equal(text,File.ReadAllText(path));
            Assert.Single(dir.GetFiles());
        }finally{dir.Delete(true);}
    }

    [Fact]
    public void ManualReplacementKeepsLastGoodProfile()
    {
        var dir=Directory.CreateTempSubdirectory();
        try{
            var path=Path.Combine(dir.FullName,"manual.json");
            var store=new ProfileStore(path);
            store.Save(DisplayProfile.Seamless);
            store.Save(DisplayProfile.Pad5);
            Assert.Equal(DisplayProfile.Seamless,new ProfileStore(path+".bak").Load());
            Assert.Equal(DisplayProfile.Pad5,store.Load());
        }finally{dir.Delete(true);}
    }

    [Theory]
    [InlineData(143999,1000,true)]
    [InlineData(144001,1000,true)]
    [InlineData(14399,100,false)]
    [InlineData(14401,100,false)]
    [InlineData(14398,100,false)]
    [InlineData(144,1,true)]
    [InlineData(0,0,false)]
    public void SameRateDecisionForStreamAndDiagnostics(int n,int d,bool accepted)
    {
        var mode=DisplayProfile.Seamless;
        Assert.Equal(accepted,RefreshRate.Matches((uint)n,(uint)d,mode.Hz));
        var check=new ConnectionCheck(true,true,1,true,true,true,true,true,mode,mode,125)
            {MeasuredHz=(double)n/d};
        Assert.Equal(accepted,check.Code()==HealthCode.Running);
    }
}
