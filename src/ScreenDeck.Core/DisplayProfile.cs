using System.Globalization;
using System.Text.Json;

namespace ScreenDeck.Core;

public sealed record DisplayProfile(uint Width, uint Height, uint Hz)
{
    public static DisplayProfile Standard => new(2560,1440,60);
    public static DisplayProfile Pad5 => new(2064,3096,144);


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

        var fields=input.Split('@');
        if (fields.Length==2 && fields[0].Split('x') is [var w,var h])
            return new DisplayProfile(Number(w),Number(h),Number(fields[1])).Checked();
        throw new FormatException("Use standard, vivo or WIDTHxHEIGHT@HZ");
    }
}

public sealed class ProfileStore(string file)
{
    public DisplayProfile Load() => File.Exists(file)
        ? (JsonSerializer.Deserialize<DisplayProfile>(File.ReadAllBytes(file))
            ?? throw new InvalidDataException("Empty display profile")).Checked()
        : DisplayProfile.Standard;

    public void Save(DisplayProfile profile)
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
            File.Move(temp,file,true);
        }
        finally { File.Delete(temp); }
    }
}

