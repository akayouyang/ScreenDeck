using ScreenDeck.Core;
using ScreenDeck.Display;
using ScreenDeck.Sunshine;
using System.Diagnostics;
using Serilog;

namespace ScreenDeck.Agent;

internal static class SunshineHook
{
    public const string OwnerVariable="SCREENDECK_SUN_OWNER";
    public const string ServerVariable="SCREENDECK_SUN_PID";
    static string Ticket => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ScreenDeck","sunshine-owner.txt");

    public static bool Owns(Guid pending) =>
        File.Exists(Ticket) && Guid.TryParse(File.ReadAllText(Ticket),out var owner) && pending==owner;

    public static async Task<int> Run(bool start)
    {
        using var gate = new Mutex(false,@"Local\ScreenDeck.Prep",out bool first);
        if (!first) throw new IOException("Concurrent Sunshine operation");
        var journal=Guard.Journal;
        if (!start)
        {
            Guid? quitting=journal.IsPending?LayoutJournal.Load(journal.Pending).Id:null;
            if (!quitting.HasValue || !Owns(quitting.Value))
            {
                Log.Information("Undo skipped: no matching Sunshine transaction");
                return 0;
            }
            Log.Information("Sunshine Undo requested");
            int code=await Resident.RequestStop(quitting,true);
            if (code==0 && !journal.IsPending && Owns(quitting.Value)) File.Delete(Ticket);
            return code;
        }
        if (Environment.GetEnvironmentVariable("SUNSHINE_APP_NAME")!=AppCatalog.Name)
            throw new InvalidOperationException("Unexpected Sunshine application");
        var client=ClientRequest.Read(Environment.GetEnvironmentVariable);
        var config=SunshineFiles.Detect();
        var expected=config.Output();
        using var current=Process.GetCurrentProcess();
        using var server=Process.GetProcessesByName("sunshine").Single(p=>p.SessionId==current.SessionId);
        if (journal.IsPending || Driver.Present!=0 || Resident.IsReady())
            throw new IOException("A pre-existing session cannot be taken over");
        var mode=new StreamPreset(Path.GetDirectoryName(Ticket)!).Read();
        Log.Information("Sunshine Do client {@Client}, requested mode {Mode}",client,mode.ToString());
        var owner=Guid.NewGuid();
        Environment.SetEnvironmentVariable(OwnerVariable,owner.ToString("N"));
        Environment.SetEnvironmentVariable(ServerVariable,server.Id.ToString());
        try
        {
            SunshineSession.Arm(owner,config);
            var timer=Stopwatch.StartNew();
            await Resident.Start(mode);
            if (!journal.IsPending || LayoutJournal.Load(journal.Pending).Id!=owner || !Owns(owner))
                throw new IOException("Lost startup ownership");
            var paths=MonitorPath.Active();
            IOException Mismatch(string reason)
            {
                // Preserve a stable reason before cleanup can append RESTORED.
                Log.Warning("PREP_FAILURE {Owner} {Reason:l}",owner,reason);
                return new IOException("Sunshine capture target mismatch: "+reason);
            }
            var virtualScreens=paths.Where(p=>p.Parsec).ToArray();
            if(virtualScreens.Length!=1)throw Mismatch("count");
            var virtualScreen=virtualScreens[0];
            if(paths.Count(p=>string.Equals(p.Source,virtualScreen.Source,StringComparison.OrdinalIgnoreCase))!=1)
                throw Mismatch("clone");
            if(virtualScreen.Width!=mode.Width || virtualScreen.Height!=mode.Height)
                throw Mismatch("size");
            if(virtualScreen.Denominator==0 || virtualScreen.Numerator!=(long)mode.Hz*virtualScreen.Denominator)
                throw Mismatch("rate");
            if(OutputIdentity.Predict(virtualScreen.Path)!=expected)throw Mismatch("target");
            if(config.Output()!=expected)throw Mismatch("config");
            if(ServerGone(server.Id))throw Mismatch("server");
            if(!Resident.IsReady())throw Mismatch("agent");
            Log.Information("STREAM_REQUEST {Owner} {Width} {Height} {Fps} {HostReadyMs}",
                owner,client.Width,client.Height,client.Fps,timer.ElapsedMilliseconds);
            Log.Information("Sunshine Do ready {Transaction} on {Source}",owner,virtualScreen.Source);
            Console.WriteLine($"PREP READY {owner}");
            return 0;
        }
        catch
        {
            if (journal.IsPending && LayoutJournal.Load(journal.Pending).Id==owner)
                await Resident.RequestStop(owner,true);
            SunshineSession.RemoveCursor(owner);
            throw;
        }
    }

    public static void Record(Guid id)
    {
        string temp=Ticket+"."+id.ToString("N");
        File.WriteAllText(temp,id.ToString("N"));
        File.Move(temp,Ticket,true);
    }

    // A service restart cannot execute the old process's Undo.
    public static bool ServerGone(int pid)
    {
        try
        {
            using var process=Process.GetProcessById(pid);
            using var self=Process.GetCurrentProcess();
            return !string.Equals(process.ProcessName,"sunshine",StringComparison.OrdinalIgnoreCase) || process.SessionId!=self.SessionId;
        }
        catch (ArgumentException) { return true; }
    }
}


