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
        var original=JsonNode.Parse(before.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble)?before.AsSpan(3):before)!;
        var prior=original["apps"]!.AsArray().SingleOrDefault(x=>x?["name"]?.ToString()==AppCatalog.Name);
        var current=AppCatalog.Entry(agent);
        string priorLabel=prior==null?"无入口":JsonNode.DeepEquals(prior,current)?"当前版入口":"旧版或设置有变动";
        string Summary(string destination)
        {
            List<string> changes=[];
            if(prior!=null && item!=null){
                foreach(var (field,label) in new (string,string)[]{
                    ("cmd","会话监测"),("working-dir","工作目录"),("prep-cmd","启动与退出动作"),
                    ("auto-detach","自动分离"),("wait-all","等待策略"),("elevated","权限"),
                    ("exit-timeout","退出超时"),("image-path","图标")
                }){
                    if(!JsonNode.DeepEquals(prior[field],item[field]))changes.Add(label);
                }
            }
            var details=changes.Count==0?"":"\n变动项包括    "+string.Join("、",changes);
            return $"ScreenDeck    {priorLabel} → {destination}"+details+
                "\n只调整此入口，保留其他应用及 sunshine.conf。应用后可在集成页查看匹配的回滚备份。";
        }
        if(item==null)return Summary("移除 ScreenDeck 入口");
        if(Change.Operation=="rollback" && !JsonNode.DeepEquals(item,AppCatalog.Entry(agent)))
        {
            var legacy=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(agent)!,"..","runtime-m2","ScreenDeck.Agent.exe"));
            var expected=AppCatalog.Entry(legacy);
            foreach(var key in new[]{"cmd","auto-detach","wait-all","elevated","exit-timeout"})expected.Remove(key);
            if(!JsonNode.DeepEquals(item,expected) || !File.Exists(legacy))
                throw new IOException("备份中的旧入口无法验证，已停止。");
            return Summary("恢复旧版 Do / Undo 入口，普通断开后需在 Moonlight 手动退出应用。");
        }
        return Summary("使用 15 秒重连版入口");
    }
}
