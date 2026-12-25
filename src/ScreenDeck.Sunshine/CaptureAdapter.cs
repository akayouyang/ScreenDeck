using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace ScreenDeck.Sunshine;

public sealed record CaptureAdapter(string Name,string[] Outputs)
{
    public static CaptureAdapter[] Parse(string report)
    {
        var cards=new Dictionary<string,HashSet<string>>(StringComparer.Ordinal);
        string? name=null,source=null;
        foreach(var line in report.Split('\n'))
        {
            if(line.Contains("====== ADAPTER")){name=source=null;continue;}
            var field=line.Split(':',2,StringSplitOptions.TrimEntries);
            if(field.Length!=2)continue;
            switch(field[0])
            {
                case "Device Name":
                    source=null;
                    name=field[1] is "" or "Microsoft Basic Render Driver"?null:field[1];
                    if(name!=null)cards.TryAdd(name,new(StringComparer.OrdinalIgnoreCase));
                    break;
                case "Output Name": source=field[1];break;
                case "AttachedToDesktop":
                    if(name!=null && !string.IsNullOrEmpty(source) && field[1]=="yes")cards[name].Add(source);
                    source=null;
                    break;
            }
        }
        return cards.Select(x=>new CaptureAdapter(x.Key,x.Value.ToArray())).ToArray();
    }

    public static async Task<CaptureAdapter[]> Read(SunshineFiles files)
    {
        var exe=Path.GetFullPath(Path.Combine(files.Root,"..","tools","dxgi-info.exe"));
        using var process=Process.Start(new ProcessStartInfo(exe){CreateNoWindow=true,UseShellExecute=false,
            RedirectStandardOutput=true}) ?? throw new IOException("无法启动 DXGI 检测。");
        using var timeout=new CancellationTokenSource(5000);
        var output=process.StandardOutput.ReadToEndAsync();
        try { await process.WaitForExitAsync(timeout.Token); }
        catch(OperationCanceledException)
        {
            if(!process.HasExited)process.Kill();
            throw new IOException("DXGI 检测超时。");
        }
        var cards=Parse(await output);
        if(process.ExitCode!=0 || cards.Length==0)throw new IOException("未获取到显卡清单。");
        return cards;
    }
}

public sealed record AdapterPlan(string Folder,string Before,string After,string Apps,string Selected)
{
    static readonly UTF8Encoding Utf8=new(false,true);
    static readonly Regex Key=new(@"(?im)^[ \t]*adapter_name[ \t]*=[ \t]*(?<name>[^\r\n]*)(?:\r?\n|\z)");
    static Match Find(string text)
    {
        var entries=Key.Matches(text);
        if(entries.Count>1 || entries.Count==1 && entries[0].Groups["name"].Value.Contains('#'))
            throw new InvalidDataException("adapter_name 有重复项或行内注释，请先核对原配置。");
        return entries.Count==1?entries[0]:Match.Empty;
    }
    public static string Current(byte[] input)=>Find(Utf8.GetString(input).TrimStart('\uFEFF')).Groups["name"].Value.Trim();

    public static byte[] Edit(byte[] input,string name)
    {
        if(name.Length>128 || name.Any(char.IsControl) || name.IndexOfAny(['#','=','[',']','{','}'])>=0 || name.Trim()!=name)
            throw new InvalidDataException("显卡名称无效。");
        string original=Utf8.GetString(input);
        string text=original.TrimStart('\uFEFF');
        string prefix=original[..(original.Length-text.Length)];
        var entry=Find(text);
        if(Current(input)==name)return input;
        string newline=text.Contains("\r\n")?"\r\n":"\n";
        if(entry.Success)
        {
            if(name.Length==0)text=text.Remove(entry.Index,entry.Length);
            else
            {
                var value=entry.Groups["name"];
                text=text.Remove(value.Index,value.Length).Insert(value.Index,name);
            }
        }
        else text="adapter_name = "+name+newline+text;
        return Utf8.GetBytes(prefix+text);
    }

    public static AdapterPlan Stage(SunshineFiles files,string folder,string name)
    {
        byte[] original=File.ReadAllBytes(files.Config), apps=File.ReadAllBytes(files.Apps);
        var next=Edit(original,name);
        Directory.CreateDirectory(folder);
        void Save(string file,byte[] bytes)
        {
            using var stream=new FileStream(Path.Combine(folder,file),FileMode.CreateNew,FileAccess.Write,FileShare.None);
            stream.Write(bytes);
            stream.Flush(true);
        }
        Save("sunshine.conf",original);
        Save("sunshine.next.conf",next);
        Save("apps.original.json",apps);
        var plan=new AdapterPlan(folder,CatalogChange.Hash(original),CatalogChange.Hash(next),CatalogChange.Hash(apps),name);
        plan.Validate(files);
        return plan;
    }

    public void Validate(SunshineFiles files)
    {
        var original=File.ReadAllBytes(files.Config);
        if(CatalogChange.Hash(original)!=Before || CatalogChange.Hash(File.ReadAllBytes(files.Apps))!=Apps ||
           CatalogChange.Hash(File.ReadAllBytes(Path.Combine(Folder,"apps.original.json")))!=Apps ||
           CatalogChange.Hash(File.ReadAllBytes(Path.Combine(Folder,"sunshine.conf")))!=Before ||
           CatalogChange.Hash(File.ReadAllBytes(Path.Combine(Folder,"sunshine.next.conf")))!=After ||
           CatalogChange.Hash(Edit(original,Selected))!=After)
            throw new IOException("配置或备份已变化，请重新预览。");
    }
}
