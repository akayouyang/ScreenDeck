using System.Text.Json;

namespace ScreenDeck.Core;

public sealed record StreamChoice(DisplayProfile Mode,string? Warning=null,bool CanRepair=false)
{
    public bool Valid=>Warning==null;
}

// Manual settings are kept separate. Only the UI may offer a repair preview.
// Automatic startup always requires a readable and supported preset.
public sealed class StreamPreset(string directory)
{
    readonly string file=Path.Combine(directory,"stream-mode.json");

    static DisplayProfile Load(string path)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        if(stream.Length>8192)throw new IOException("串流预设文件过大，请核对原文件。");
        try{
            using var doc=JsonDocument.Parse(stream,new JsonDocumentOptions{MaxDepth=4});
            var root=doc.RootElement;
            if(root.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("串流预设格式错误。");
            HashSet<string> fields=[];
            foreach(var property in root.EnumerateObject()){
                if(property.Name is not ("Width" or "Height" or "Hz"))
                    throw new IOException("串流预设包含未知字段，请核对程序版本。");
                if(!fields.Add(property.Name))throw new InvalidDataException("串流预设包含重复字段。");
            }
            var mode=root.Deserialize<DisplayProfile>();
            return mode?.IsTabletPreset()==true?mode:throw new InvalidDataException("未知串流预设。");
        }catch(JsonException ex){throw new InvalidDataException("串流预设无法读取。",ex);}
    }

    public DisplayProfile Read()
    {
        if(!File.Exists(file) && !File.Exists(file+".bak"))return DisplayProfile.Pad5;
        if(!File.Exists(file))throw new InvalidDataException("串流预设缺失。");
        return Load(file);
    }

    public StreamChoice Inspect()
    {
        try{return new(Read());}
        catch(InvalidDataException){
            try{
                return new(Load(file+".bak"),"串流预设损坏或缺失，可从上次备份修复。",true);
            }catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException){
                return new(DisplayProfile.Pad5,"串流预设不可用，可重置为原生竖屏。",true);
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){
            return new(DisplayProfile.Pad5,"串流预设被占用、无权限或格式不兼容。请核对文件和版本。");
        }
    }

    public void Repair(StreamChoice preview)
    {
        if(!preview.CanRepair || preview!=Inspect())throw new IOException("预设状态已变化，请刷新后重试。");
        new ProfileStore(file).Write(preview.Mode,file+".invalid-"+Guid.NewGuid().ToString("N"));
    }

    public void Save(DisplayProfile mode)
    {
        if(!mode.IsTabletPreset())throw new InvalidDataException("仅支持平板原生、高清或无缝预设。");
        if(Read()==mode && File.Exists(file))return;
        new ProfileStore(file).Write(mode,file+".bak");
    }
}
