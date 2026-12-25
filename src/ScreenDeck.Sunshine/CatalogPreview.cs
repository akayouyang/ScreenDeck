using System.Text.Json;
using System.Text.Json.Nodes;

namespace ScreenDeck.Sunshine;

public sealed record CatalogPreview(string DirectoryPath,CatalogChange Change)
{
    public bool Changed=>Change.Before!=Change.After;

    public static IEnumerable<string> Backups(SunshineFiles files,string root)
    {
        if (!Directory.Exists(root)) yield break;
        string current=CatalogChange.Hash(File.ReadAllBytes(files.Apps));
        string conf=CatalogChange.Hash(File.ReadAllBytes(files.Config));
        foreach(var path in Directory.EnumerateDirectories(root).OrderByDescending(Directory.GetLastWriteTimeUtc))
        {
            bool eligible=false;
            try
            {
                var manifest=Path.Combine(path,"change.json");
                if(!File.Exists(manifest)) continue;
                var change=JsonSerializer.Deserialize<CatalogChange>(File.ReadAllBytes(manifest));
                eligible=change!=null && change.Before!=change.After && change.After==current &&
                    conf==change.Configuration &&
                    CatalogChange.Hash(File.ReadAllBytes(Path.Combine(path,"apps.original.json")))==change.Before;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException) {}
            if(eligible) yield return path;
        }
    }

    // Check the exact bytes the user reviewed, including the original and backup.
    public string Validate(SunshineFiles files,string agent)
    {
        var before=File.ReadAllBytes(files.Apps);
        var after=File.ReadAllBytes(Path.Combine(DirectoryPath,"apps.next.json"));
        if(CatalogChange.Hash(before)!=Change.Before || CatalogChange.Hash(after)!=Change.After ||
           CatalogChange.Hash(File.ReadAllBytes(files.Config))!=Change.Configuration ||
           CatalogChange.Hash(File.ReadAllBytes(Path.Combine(DirectoryPath,"sunshine.conf")))!=Change.Configuration ||
           CatalogChange.Hash(File.ReadAllBytes(Path.Combine(DirectoryPath,"apps.original.json")))!=Change.Before)
            throw new IOException("配置或备份已变化，请重新预览。");
        if(Change.Operation!="rollback" && !after.SequenceEqual(AppCatalog.Edit(before,agent,Change.Operation)))
            throw new IOException("计划与所选操作不符。");
        if(Change.Operation=="rollback")
        {
            byte[] Other(byte[] data)=>AppCatalog.Edit(AppCatalog.Edit(data,agent,"repair"),agent,"uninstall");
            if(!Other(before).SequenceEqual(Other(after))) throw new IOException("备份会改变其他应用，已拒绝回滚。");
        }
        var doc=JsonNode.Parse(after.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble)?after.AsSpan(3):after)!;
        var item=doc["apps"]!.AsArray().SingleOrDefault(x=>x?["name"]?.ToString()==AppCatalog.Name);
        if(item==null) return "移除 ScreenDeck 入口";
        var cmd=item["cmd"]?.ToString();
        if(Change.Operation=="rollback" && !JsonNode.DeepEquals(item,AppCatalog.Entry(agent)))
        {
            var legacy=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(agent)!,"..","runtime-m2","ScreenDeck.Agent.exe"));
            var expected=AppCatalog.Entry(legacy);
            foreach(var key in new[]{"cmd","auto-detach","wait-all","elevated","exit-timeout"})expected.Remove(key);
            if(!JsonNode.DeepEquals(item,expected) || !File.Exists(legacy))
                throw new IOException("备份中的旧入口无法验证，已停止。");
            return "恢复旧版 Do / Undo 入口，普通断开后需在 Moonlight 手动退出应用。";
        }
        return "使用 15 秒重连版入口\n"+cmd;
    }
}
