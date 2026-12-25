using Microsoft.Win32;
using System.Text.RegularExpressions;

namespace ScreenDeck.Sunshine;

public sealed record SunshineFiles(string Root)
{
    public string Apps => Path.Combine(Root,"apps.json");
    public string Config => Path.Combine(Root,"sunshine.conf");
    public string Log => Path.Combine(Root,"sunshine.log");

    public static SunshineFiles Detect()
    {
        using var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SunshineService");
        var path=key?.GetValue("ImagePath") as string;
        if (string.IsNullOrWhiteSpace(path)) throw new IOException("SunshineService not found");
        string exe=path.Trim().Trim('"');
        if (!File.Exists(exe) || !Path.GetFileName(exe).Equals("sunshinesvc.exe",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Unsupported service path or command arguments");
        return new(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(exe)!,"..","config")));
    }

    public Guid Output()
    {
        var lines=File.ReadAllLines(Config);
        if (lines.Any(l=>Regex.IsMatch(l,@"^\s*(file_apps|log_path)\s*=",RegexOptions.IgnoreCase)))
            throw new InvalidDataException("Custom Sunshine paths require explicit review");
        var output=lines.Where(l=>Regex.IsMatch(l,@"^\s*output_name\s*=",RegexOptions.IgnoreCase)).ToArray();
        if (output.Length!=1 || !Guid.TryParse(output[0].Split('=',2)[1].Trim(),out var id) || id==Guid.Empty)
            throw new InvalidDataException("Expected one configured output UUID");
        return id;
    }
}

public sealed record ClientRequest(int Width,int Height,int Fps,bool Hdr)
{
    public static ClientRequest Read(Func<string,string?> env)
    {
        int Get(string key,int limit)
        {
            if (int.TryParse(env("SUNSHINE_CLIENT_"+key),out var n) && n>0 && n<=limit) return n;
            throw new InvalidDataException("Invalid Sunshine client "+key);
        }
        if (!bool.TryParse(env("SUNSHINE_CLIENT_HDR"),out var hdr))
            throw new InvalidDataException("Invalid Sunshine HDR flag");
        return new(Get("WIDTH",16384),Get("HEIGHT",16384),Get("FPS",1000),hdr);
    }
}
