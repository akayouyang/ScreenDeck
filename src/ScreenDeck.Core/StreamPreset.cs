namespace ScreenDeck.Core;

// A separate file keeps manual choices independent of automatic launches.
public sealed class StreamPreset(string directory)
{
    readonly string file=Path.Combine(directory,"stream-mode.json");
    public DisplayProfile Read()
    {
        if(!File.Exists(file))return DisplayProfile.Pad5;
        var mode=new ProfileStore(file).Load();
        return mode.IsTabletPreset()?mode:throw new InvalidDataException("未知串流预设，请重新选择。");
    }
    public void Save(DisplayProfile mode)
    {
        if(!mode.IsTabletPreset())throw new InvalidDataException("仅支持平板原生、高清或无缝预设。");
        new ProfileStore(file).Save(mode);
    }
}
