using ScreenDeck.Core;
using Xunit;

namespace ScreenDeck.Tests;

public sealed class PresetRecoveryTests:IDisposable
{
    readonly DirectoryInfo dir=Directory.CreateTempSubdirectory("SD-Preset-");
    string PathToFile=>Path.Combine(dir.FullName,"stream-mode.json");
    StreamPreset Store=>new(dir.FullName);
    public void Dispose()=>dir.Delete(true);

    [Fact]
    public void EmptyFolderDefaultsToPortraitWithoutWriting(){
        Assert.True(Store.Inspect().Valid);
        Assert.Equal(DisplayProfile.Pad5,Store.Read());
        Assert.Empty(dir.GetFiles());
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"Width\":784,\"Height\":1176,\"Hz\":144,\"Hz\":144}")]
    [InlineData("{\"Width\":0,\"Height\":0,\"Hz\":0}")]
    public void RecoverCorruptionOnlyAfterExplicitRepair(string broken){
        Store.Save(DisplayProfile.Seamless);
        Store.Save(DisplayProfile.MatchedPortrait);
        Store.Save(DisplayProfile.MatchedPortrait);
        File.WriteAllText(PathToFile,broken);
        var preview=Store.Inspect();
        Assert.False(preview.Valid);
        Assert.True(preview.CanRepair);
        Assert.Equal(DisplayProfile.Seamless,preview.Mode);
        Assert.Throws<InvalidDataException>(()=>Store.Read());
        Assert.Throws<InvalidDataException>(()=>Store.Save(DisplayProfile.Pad5));
        Assert.Equal(broken,File.ReadAllText(PathToFile));
        Store.Repair(preview);
        Assert.Equal(DisplayProfile.Seamless,Store.Read());
        Assert.Equal(broken,File.ReadAllText(dir.GetFiles("*.invalid-*").Single().FullName));
        Assert.Throws<IOException>(()=>Store.Repair(preview));
    }

    [Fact]
    public void UnknownSchemaIsReadOnly(){
        File.WriteAllText(PathToFile,"{\"Version\":2,\"Width\":784,\"Height\":1176,\"Hz\":144}");
        Assert.False(Store.Inspect().Valid);
        Assert.False(Store.Inspect().CanRepair);
        Assert.Throws<IOException>(()=>Store.Save(DisplayProfile.Pad5));
        Assert.Throws<IOException>(()=>Store.Repair(Store.Inspect()));
    }

    [Fact]
    public void RestoreMissingPrimaryWhenBackupExists(){
        Store.Save(DisplayProfile.MatchedLandscape);
        Store.Save(DisplayProfile.Pad5);
        File.Delete(PathToFile);
        Assert.Throws<InvalidDataException>(()=>Store.Read());
        Store.Repair(Store.Inspect());
        Assert.Equal(DisplayProfile.MatchedLandscape,Store.Read());
    }

    [Fact]
    public void DamagedFirstProfileCanResetWithoutBackup(){
        File.WriteAllText(PathToFile,"broken");
        var preview=Store.Inspect();
        Assert.Equal(DisplayProfile.Pad5,preview.Mode);
        Store.Repair(preview);
        Assert.True(Store.Inspect().Valid);
    }
}
