using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ScreenDeck.Sunshine;

public sealed record CatalogChange(string Before,string After,string Configuration,string Operation)
{
    public static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    // Staging never writes inside Sunshine. Keep a complete original and a
    // proposed document so the privileged step need not run the Agent.
    public static CatalogChange Stage(SunshineFiles files,string agent,string operation,string destination,
        string? restoreFrom=null)
    {
        byte[] old=File.ReadAllBytes(files.Apps), config=File.ReadAllBytes(files.Config);
        byte[] next;
        if (operation=="rollback")
        {
            if (restoreFrom==null) throw new ArgumentException("Select a backup");
            var manifest=JsonSerializer.Deserialize<CatalogChange>(
                File.ReadAllBytes(Path.Combine(restoreFrom,"change.json"))) ?? throw new InvalidDataException();
            next=File.ReadAllBytes(Path.Combine(restoreFrom,"apps.original.json"));
            if (Hash(old)!=manifest.After || Hash(next)!=manifest.Before || Hash(config)!=manifest.Configuration)
                throw new IOException("Catalog or backup changed. Refusing stale rollback");
        }
        else next=AppCatalog.Edit(old,agent,operation);
        _=JsonNode.Parse(next.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) ? next.AsSpan(3) : next);
        Directory.CreateDirectory(destination);
        var result=new CatalogChange(Hash(old),Hash(next),Hash(config),operation);
        void Store(string name,byte[] bytes)
        {
            var path=Path.Combine(destination,name);
            using (var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                file.Write(bytes);
                file.Flush(true);
            }
            if (!File.ReadAllBytes(path).SequenceEqual(bytes)) throw new IOException("Backup verification failed");
        }
        Store("apps.original.json",old);
        Store("apps.next.json",next);
        Store("sunshine.conf",config);
        Store("change.json",JsonSerializer.SerializeToUtf8Bytes(result));
        return result;
    }
}
