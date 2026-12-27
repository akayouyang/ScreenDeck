using System.Globalization;
using System.Text.Json;

namespace ScreenDeck.Core;

public sealed record DisplayProfile(uint Width, uint Height, uint Hz)
{
    public static DisplayProfile Standard => new(2560,1440,60);
    public static DisplayProfile Pad5 => new(2064,3096,144);
    public static DisplayProfile Pad5Landscape => new(3096,2064,144);
    public static DisplayProfile MatchedLandscape => new(1872,1248,144);
    public static DisplayProfile MatchedPortrait => new(1248,1872,144);
    public static DisplayProfile Seamless => new(784,1176,144);
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsHd => this==MatchedPortrait || this==MatchedLandscape;
    [System.Text.Json.Serialization.JsonIgnore]
    public string TabletLabel => this==Seamless?"无缝 · 125%":IsHd?"高清 · 200%":"原生";
    public DisplayProfile RotateTablet() => this==Seamless ? MatchedLandscape : Transposed();
    public DisplayProfile Transposed()=>new(Height,Width,Hz);
    public bool IsTabletPreset()=>this==Pad5 || this==Pad5Landscape || IsHd || this==Seamless;


    public DisplayProfile Checked()
    {
        if (Width is < 320 or > 8192 || Height is < 320 or > 8192 || Hz is < 24 or > 240)
            throw new ArgumentOutOfRangeException(nameof(DisplayProfile),"Expected 320..8192 pixels and 24..240 Hz");
        return this;
    }

    public override string ToString() => FormattableString.Invariant($"{Width}x{Height}@{Hz}");

    public static DisplayProfile Parse(string input)
    {
        static uint Number(string s) => uint.Parse(s,NumberStyles.None,CultureInfo.InvariantCulture);
        if (input=="standard") return Standard;
        if (input=="vivo") return Pad5;
        if (input=="vivo-landscape") return Pad5Landscape;

        var fields=input.Split('@');
        if (fields.Length==2 && fields[0].Split('x') is [var w,var h])
            return new DisplayProfile(Number(w),Number(h),Number(fields[1])).Checked();
        throw new FormatException("Use standard, vivo, vivo-landscape or WIDTHxHEIGHT@HZ");
    }
}

public sealed class ProfileStore(string file)
{
    public DisplayProfile Load() => File.Exists(file)
        ? (JsonSerializer.Deserialize<DisplayProfile>(File.ReadAllBytes(file))
            ?? throw new InvalidDataException("Empty display profile")).Checked()
        : DisplayProfile.Standard;

    public void Save(DisplayProfile profile,string? backup=null)
    {
        profile.Checked();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using (var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                JsonSerializer.Serialize(stream,profile,new JsonSerializerOptions { WriteIndented=true });
                stream.Flush(true);
            }
            if(backup!=null && File.Exists(file))File.Replace(temp,file,backup);
            else File.Move(temp,file,backup==null);
        }
        finally { File.Delete(temp); }
    }
}
