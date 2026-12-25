using ScreenDeck.Display;
using ScreenDeck.Sunshine;
using Serilog;
using System.Text;

namespace ScreenDeck.Agent;

internal static class SunshineSession
{
    static string Cursor(Guid id) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ScreenDeck",id.ToString("N")+".cursor");
    public static string EventName(Guid id) => @"Local\ScreenDeck.End."+id.ToString("N");

    public static void Arm(Guid owner,SunshineFiles config)
    {
        using var stream=OpenLog(config.Log);
        File.WriteAllText(Cursor(owner),stream.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public static void RemoveCursor(Guid owner) => File.Delete(Cursor(owner));
    static FileStream OpenLog(string file) => new(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);

    public static async Task<int> Watch()
    {
        if (Environment.GetEnvironmentVariable("SUNSHINE_APP_NAME")!=AppCatalog.Name)
            throw new InvalidOperationException("Not a ScreenDeck launch");
        Log.Information("Session monitor entered pid={Pid}",Environment.ProcessId);
        var journal=Guard.Journal;
        var id=LayoutJournal.Load(journal.Pending).Id;
        if (!SunshineHook.Owns(id)) throw new IOException("Session ownership lost");
        using var ended=EventWaitHandle.OpenExisting(EventName(id));
        Log.Information("Session monitor started {Owner}",id);
        var tracker=new SessionActivity();
        try
        {
            using var stream=OpenLog(SunshineFiles.Detect().Log);
            stream.Position=long.Parse(File.ReadAllText(Cursor(id)),System.Globalization.CultureInfo.InvariantCulture);
            using var reader=new StreamReader(stream,Encoding.UTF8,false);
            var partial=new StringBuilder();
            char[] buffer=new char[8192];
            while (journal.IsPending && SunshineHook.Owns(id) && Resident.IsReady())
            {
                if (stream.Length<stream.Position) throw new IOException("Log truncated");
                int size;
                while ((size=reader.Read(buffer,0,buffer.Length))>0)
                {
                    foreach (char c in buffer.Take(size))
                    {
                        if (c=='\n')
                        {
                            tracker.Observe(partial.ToString(),Environment.TickCount64);
                            partial.Clear();
                        }
                        else if (partial.Length<16384) partial.Append(c);
                    }
                }
                if (!tracker.Reliable) throw new IOException("Ambiguous session log");
                if (tracker.Expired(Environment.TickCount64))
                {
                    Log.Information("Last client disconnected and encoder closed. Reconnect window expired {Owner}",id);
                    ended.Set();
                    return 0;
                }
                await Task.Delay(500);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
        {
            Log.Warning(e,"Cannot determine disconnect. Waiting for explicit Quit App");
            while (journal.IsPending && SunshineHook.Owns(id) && Resident.IsReady()) await Task.Delay(1000);
        }
        return 0;
    }

    // Sunshine calls proc.running() in serverinfo. After the monitored app
    // exits, this lets Sunshine reap it and execute its own Undo even when
    // the client no longer polls the host. Never issue cancel or change ports.
    public static async Task Reap(Guid owner,EventWaitHandle stop,CancellationToken ct)
    {
        try
        {
            using var http=new HttpClient(new HttpClientHandler { UseProxy=false, AllowAutoRedirect=false })
                { Timeout=TimeSpan.FromSeconds(8) };
            var port=47989;
            foreach (var line in File.ReadLines(SunshineFiles.Detect().Config))
            {
                var parts=line.Split('=',2);
                if (parts.Length==2 && parts[0].Trim()=="port") port=int.Parse(parts[1].Trim());
            }
            for (int retry=0;retry<3;retry++)
            {
                await Task.Delay(1000,ct);
                if (!SunshineHook.Owns(owner) || stop.WaitOne(0)) return;
                using var response=await http.GetAsync($"http://127.0.0.1:{port}/serverinfo",ct);
                if (response.IsSuccessStatusCode && stop.WaitOne(0)) return;
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) { Log.Warning(ex,"Sunshine refresh failed"); }
        finally
        {
            if (!ct.IsCancellationRequested && SunshineHook.Owns(owner)) stop.Set();
        }
    }
}
