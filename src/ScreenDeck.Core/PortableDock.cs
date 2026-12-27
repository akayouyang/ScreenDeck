using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScreenDeck.Core;

// Portable layout files deliberately omit the device path, account and any
// Sunshine settings. They only contain data for a single explicit preset.
public sealed record PortableDock(
    [property:JsonRequired] int Version,
    [property:JsonRequired] string Tablet,
    [property:JsonRequired] string Mode,
    [property:JsonRequired] DockProfile Position)
{
    const string Device="vivo-pad5-pro";
    const int SizeLimit=8192;
    static readonly JsonSerializerOptions Options=new(){
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        MaxDepth=4,WriteIndented=true,
        Converters={new JsonStringEnumConverter<DockEdge>(allowIntegerValues:false),
                    new JsonStringEnumConverter<EdgeAnchor>(allowIntegerValues:false)}
    };

    public static byte[] Encode(DisplayProfile preset,DockProfile position)
    {
        if(!preset.IsTabletPreset())throw new InvalidDataException("只支持平板串流预设。");
        return JsonSerializer.SerializeToUtf8Bytes(new PortableDock(1,Device,preset.ToString(),position.Check()),Options);
    }

    public static (DisplayProfile Preset,DockProfile Profile) Decode(ReadOnlyMemory<byte> buffer)
    {
        if(buffer.Length is 0 or >SizeLimit)throw new InvalidDataException("布局文件为空或超过 8 KB。");
        try{
            using var doc=JsonDocument.Parse(buffer,new JsonDocumentOptions{MaxDepth=4});
            CheckObject(doc.RootElement);
            if(doc.RootElement.TryGetProperty("Position",out var position)){
                DockStore.CheckPositionFields(position);
                if(position.ValueKind==JsonValueKind.Object){
                    CheckName<DockEdge>(position,"Edge");
                    CheckName<EdgeAnchor>(position,"Anchor");
                }
            }
            var item=doc.RootElement.Deserialize<PortableDock>(Options);
            if(item is not {Version:1,Tablet:Device,Position:not null,Mode:not null})
                throw new InvalidDataException("此布局的版本或设备不受支持。");
            var preset=DisplayProfile.Parse(item.Mode);
            if(!preset.IsTabletPreset() || item.Mode!=preset.ToString())
                throw new InvalidDataException("布局预设不受支持。");
            return (preset,item.Position.Check());
        }catch(Exception e) when(e is JsonException or FormatException or ArgumentOutOfRangeException or OverflowException){
            throw new InvalidDataException("无法识别布局内容，请使用 ScreenDeck 导出的文件。",e);
        }
    }

    static void CheckName<T>(JsonElement element,string name) where T:struct,Enum
    {
        if(!element.TryGetProperty(name,out var value) || value.ValueKind!=JsonValueKind.String ||
            !Enum.GetNames<T>().Contains(value.GetString(),StringComparer.Ordinal))
            throw new InvalidDataException("贴靠或对齐方式无效，请重新导出布局。");
    }

    static void CheckObject(JsonElement obj)
    {
        if(obj.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("需要布局对象。");
        HashSet<string> seen=[];
        foreach(var field in obj.EnumerateObject()){
            if(!seen.Add(field.Name))throw new InvalidDataException("布局包含重复字段。");
            if(field.Value.ValueKind==JsonValueKind.Object)CheckObject(field.Value);
        }
    }

    // Publish only a completed file. Never remove a temporary file we did
    // not create, even when CreateNew loses a race.
    public static void ExportNew(string file,DisplayProfile preset,DockProfile position)
    {
        var target=Path.GetFullPath(file);
        if(!string.Equals(Path.GetExtension(target),".sd-layout",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请使用 .sd-layout 扩展名。");
        var bytes=Encode(preset,position);
        var temp=Path.Combine(Path.GetDirectoryName(target)!, $"ScreenDeck-{Guid.NewGuid():N}.tmp");
        bool created=false;
        try{
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                created=true;
                output.Write(bytes);
                output.Flush(true);
            }
            File.Move(temp,target,overwrite:false);
            created=false;
        }catch(IOException ex) when(File.Exists(target)){
            throw new IOException("文件已存在，请换一个文件名以保留旧布局。",ex);
        }finally{
            if(created){
                try{File.Delete(temp);}
                catch(IOException){}
                catch(UnauthorizedAccessException){}
            }
        }
    }

    public static (DisplayProfile Preset,DockProfile Profile) Read(string file)
    {
        using var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(input.Length>SizeLimit)throw new InvalidDataException("布局文件超过 8 KB。");
        var buffer=new byte[(int)input.Length];
        input.ReadExactly(buffer);
        return Decode(buffer);
    }
}
