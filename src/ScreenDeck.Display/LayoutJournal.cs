using System.Security.Cryptography;
using System.Text.Json;

namespace ScreenDeck.Display;

public sealed record Snapshot(int Version, Guid Id, DateTimeOffset Created, Layout Baseline);

public sealed class LayoutJournal(string directory)
{
    private sealed record Envelope(string Sha256, JsonElement Data);
    public string Pending => Path.Combine(directory,"pending.json");
    public string FileName(Guid id) => Path.Combine(directory,$"{id:N}.json");
    public bool IsPending => File.Exists(Pending);

    static void Persist(string path, Snapshot snapshot)
    {
        var data = JsonSerializer.SerializeToElement(snapshot);
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(data)));
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new Envelope(digest,data), new JsonSerializerOptions { WriteIndented=true });
                stream.Flush(true);
            }
            File.Move(tmp,path,false);
        }
        finally { File.Delete(tmp); }
    }

    public static Snapshot Load(string path)
    {
        var e = JsonSerializer.Deserialize<Envelope>(File.ReadAllBytes(path)) ?? throw new InvalidDataException();
        if (Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(e.Data))) != e.Sha256)
            throw new InvalidDataException("Snapshot checksum mismatch");
        var s = e.Data.Deserialize<Snapshot>() ?? throw new InvalidDataException();
        if (s.Version != 1 || s.Id == Guid.Empty) throw new InvalidDataException("Unsupported snapshot");
        LayoutPlanner.CheckBaseline(s.Baseline);
        return s;
    }

    public Snapshot Save(Layout baseline, bool arm, Guid? owner=null)
    {
        LayoutPlanner.CheckBaseline(baseline);
        if (arm && IsPending) throw new IOException("Unfinished rollback; recover first");
        Directory.CreateDirectory(directory);
        var s = new Snapshot(1,owner ?? Guid.NewGuid(),DateTimeOffset.UtcNow,baseline);
        Persist(FileName(s.Id),s);
        var verified = Load(FileName(s.Id));
        if (arm)
        {
            Persist(Pending,verified);
            return Load(Pending);
        }
        return verified;
    }

    public void Complete(Guid id)
    {
        if (Load(Pending).Id != id) throw new IOException("Recovery owner changed");
        File.Move(Pending,Path.Combine(directory,$"{id:N}.restored.json"),false);
    }
}

