using ScreenDeck.Display;
using ScreenDeck.Sunshine;
using Serilog;

namespace ScreenDeck.Agent;

internal static class SunshineSession
{
    static string Cursor(Guid id) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ScreenDeck",id.ToString("N")+".cursor");
    public static string EventName(Guid id) => @"Local\ScreenDeck.End."+id.ToString("N");

    public static void Arm(Guid owner,SunshineFiles config)
    {
        File.WriteAllText(Cursor(owner),SessionTail.Mark(config.Log));
    }

    public static void RemoveCursor(Guid owner) => File.Delete(Cursor(owner));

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
            var tail=SessionTail.Resume(SunshineFiles.Detect().Log,File.ReadAllText(Cursor(id)));
            long? pendingSince=null;
            while (journal.IsPending && SunshineHook.Owns(id) && Resident.IsReady())
            {
                bool caughtUp=tail.Poll(line=>{
                    int previous=tracker.Clients;
                    tracker.Observe(line,Environment.TickCount64);
                    if(tracker.Reliable && tracker.Clients!=previous)
                        Log.Information("CLIENTS {Owner} {Count}",id,tracker.Clients);
                });
                if (!tracker.Reliable) throw new IOException("Ambiguous session log");
                long now=Environment.TickCount64;
                if(caughtUp)pendingSince=null;
                else if(now-(pendingSince??=now)>30000)throw new IOException("Incomplete session log");
                if (caughtUp && tracker.Expired(now))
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
