using ScreenDeck.Core;
using Xunit;

namespace ScreenDeck.Tests;

public class StreamPresetTests
{
    [Fact]
    public void SeamlessPersistsAndRotatesIntoSupportedLandscape()
    {
        var root=Directory.CreateTempSubdirectory();
        try{
            var store=new StreamPreset(root.FullName);
            store.Save(DisplayProfile.Seamless);
            var mode=new StreamPreset(root.FullName).Read();
            Assert.Equal(new DisplayProfile(784,1176,144),mode);
            Assert.Equal(DisplayProfile.MatchedLandscape,mode.RotateTablet());
            Assert.Throws<InvalidDataException>(()=>store.Save(mode.Transposed()));
            Assert.Equal(mode,store.Read());
            store.Save(DisplayProfile.MatchedPortrait);
            Assert.Equal(DisplayProfile.MatchedPortrait,new StreamPreset(root.FullName).Read());
        }finally{root.Delete(true);}
    }

    [Fact]
    public void ScaleUsesTheTargetRangeEvenWhenOldPreferenceIsClamped()
    {
        Assert.Equal(1,ScreenDeck.Display.TabletScale.RelativeStep(DisplayProfile.Seamless,0,1));
        Assert.Equal(2,ScreenDeck.Display.TabletScale.RelativeStep(DisplayProfile.MatchedPortrait,-2,3));
        Assert.Throws<IOException>(()=>ScreenDeck.Display.TabletScale.RelativeStep(DisplayProfile.MatchedPortrait,0,1));
        Assert.Throws<IOException>(()=>ScreenDeck.Display.TabletScale.RelativeStep(DisplayProfile.Pad5,0,4));
    }

    [Theory]
    [InlineData("0",true)]
    [InlineData("4",true)]
    [InlineData("5",false)]
    [InlineData("-1",false)]
    [InlineData("01",false)]
    public void OnlySupportedDriverSlotsAreAdvertised(string name,bool expected)
        =>Assert.Equal(expected,ScreenDeck.Display.DisplayModes.ValidSlot(name));

    [Fact]
    public void OrientationAndSizePersistWithoutTouchingManualMode()
    {
        var root=Directory.CreateTempSubdirectory();
        try{
            var store=new StreamPreset(root.FullName);
            Assert.Equal(DisplayProfile.Pad5,store.Read());
            var manual=new ProfileStore(Path.Combine(root.FullName,"manual.json"));
            manual.Save(DisplayProfile.Standard);
            foreach(var mode in new[]{DisplayProfile.Pad5,DisplayProfile.MatchedPortrait}){
                store.Save(mode.Transposed());
                Assert.Equal(mode,new StreamPreset(root.FullName).Read().Transposed());
                Assert.True(store.Read().Width>store.Read().Height);
                store.Save(mode);
                Assert.Equal(mode,store.Read());
            }
            Assert.Throws<InvalidDataException>(()=>store.Save(DisplayProfile.Standard));
            Assert.Equal(DisplayProfile.MatchedPortrait,store.Read());
            Assert.Equal(DisplayProfile.Standard,manual.Load());
        }finally{root.Delete(true);}
    }
}
