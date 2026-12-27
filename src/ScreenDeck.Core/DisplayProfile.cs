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
    public DisplayProfile Load()
    {
        if(!File.Exists(file))return DisplayProfile.Standard;
        using var stream=File.OpenRead(file);
        if(stream.Length>8192)throw new InvalidDataException("预设文件过大，已保留原文件。");
        try{
            using var doc=JsonDocument.Parse(stream,new JsonDocumentOptions{MaxDepth=4});
            if(doc.RootElement.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("预设格式错误。");
            HashSet<string> fields=[];
            foreach(var property in doc.RootElement.EnumerateObject()){
                if(property.Name is not ("Width" or "Height" or "Hz") || !fields.Add(property.Name))
                    throw new InvalidDataException("预设字段重复或版本不兼容，已保留原文件。");
            }
            return doc.RootElement.Deserialize<DisplayProfile>()!.Checked();
        }catch(JsonException error){throw new InvalidDataException("预设损坏，已保留原文件。",error);}
    }

    public void Save(DisplayProfile profile)
    {
        profile.Checked();
        bool existed=File.Exists(file);
        if(existed){
            try{if(Load()==profile)return;}
            catch(ArgumentOutOfRangeException e){throw new InvalidDataException("原预设尺寸或刷新率无效，已保留原文件。",e);}
        }
        Write(profile,existed?file+".bak":null);
    }

    // StreamPreset performs separate compatibility and explicit repair checks.
    internal void Write(DisplayProfile profile,string? backup)
    {
        profile.Checked();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        bool created=false;
        try{
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                created=true;
                JsonSerializer.Serialize(stream,profile,new JsonSerializerOptions { WriteIndented=true });
                stream.Flush(true);
            }
            if(backup!=null && File.Exists(file))File.Replace(temp,file,backup);
            else File.Move(temp,file,false);
            created=false;
        }
        finally {if(created)File.Delete(temp);}
    }
}
