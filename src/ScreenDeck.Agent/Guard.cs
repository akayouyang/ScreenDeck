using ScreenDeck.Core;
using System.Diagnostics;
using ScreenDeck.Display;
using Serilog;

namespace ScreenDeck.Agent;

// A detached console guard owns the rollback journal and supervises only its own child.
// The command-line launcher can disappear without taking the rollback code with it.
internal static class Guard
{
    static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ScreenDeck","layouts");
    internal static LayoutJournal Journal => new(Root);

    static Process Start(string[] arguments, Action<string>? observe=null)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException();
        if (!Path.GetFileName(exe).Equals("ScreenDeck.Agent.exe",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Launch the x64 ScreenDeck.Agent.exe apphost");
        var info = new ProcessStartInfo(exe) { UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardOutput=true, RedirectStandardError=true };
        foreach (var arg in arguments) info.ArgumentList.Add(arg);
        var child = Process.Start(info) ?? throw new IOException("Cannot start guard/worker");
        child.OutputDataReceived += (_,e)=>{ if(e.Data != null) { observe?.Invoke(e.Data); Relay(e.Data); } };
        child.ErrorDataReceived += (_,e)=>{ if(e.Data != null) { observe?.Invoke(e.Data); Relay(e.Data); } };
        child.BeginOutputReadLine();
        child.BeginErrorReadLine();
        return child;
    }

    static void Relay(string message)
    {
        Log.Information("{Message}",message);
        try { Console.WriteLine(message); } catch (IOException) { /* Launcher exited */ }
    }

    public static async Task<int> Launch(string mode,DisplayProfile? profile=null)
    {
        using var launcher = Process.GetCurrentProcess();
        using var cancel = new EventWaitHandle(false,EventResetMode.ManualReset,
            @"Local\ScreenDeck.Stop." + launcher.Id);
        ConsoleCancelEventHandler stop = (_,e)=>{e.Cancel=true; cancel.Set();};
        bool interactive=Environment.GetEnvironmentVariable(SunshineHook.OwnerVariable)==null;
        if (interactive) Console.CancelKeyPress += stop;
        try
        {
            using var guard = Start(["guard",mode,launcher.Id.ToString(),(profile ?? DisplayProfile.Standard).ToString()]);
            await guard.WaitForExitAsync();
            return guard.ExitCode;
        }
        finally { if (interactive) Console.CancelKeyPress -= stop; }
    }

    public static async Task<int> Supervise(string mode,int launcherId,DisplayProfile profile)
    {
        using var launcher = Process.GetProcessById(launcherId);
        using var cancel = EventWaitHandle.OpenExisting(@"Local\ScreenDeck.Stop." + launcherId);
        using var gate = new Mutex(false,@"Local\ScreenDeck.Vdd",out bool first);
        if (!first) throw new IOException("Agent already running");
        bool resident=mode=="hold";
        bool drill = mode is "drill-crash" or "drill-timeout";
        if (!resident && !drill && mode is not ("trial" or "trial-crash" or "trial-timeout" or "trial-validate" or "inspect-modes"))
            throw new ArgumentException("Unknown test");
        var journal = drill ? new LayoutJournal(Path.Combine(Root,"drills")) : Journal;
        if (Journal.IsPending || journal.IsPending) throw new IOException("Unfinished recovery");
        using var control=resident ? new Resident() : null;
        var api = new DisplayConfig();
        var recovery = new Recovery(api,journal,()=>Driver.Present);
        Guid? owner=resident && Guid.TryParse(Environment.GetEnvironmentVariable(SunshineHook.OwnerVariable),out var token) ? token : null;
        int server=owner.HasValue ? int.Parse(Environment.GetEnvironmentVariable(SunshineHook.ServerVariable)!) : 0;
        var snap = await recovery.Prepare(true,owner);
        int result = 1;
        try
        {
            using var ended=owner.HasValue ? new EventWaitHandle(false,EventResetMode.ManualReset,SunshineSession.EventName(snap.Id)) : null;
            using var shutdown=new CancellationTokenSource();
            Task? reaping=null;
            if (owner.HasValue) SunshineHook.Record(snap.Id);
            Relay($"SESSION {snap.Id} {(owner.HasValue?"managed":"local")} {profile}");
            Relay($"ARMED {journal.FileName(snap.Id)}");
            if (launcher.HasExited || cancel.WaitOne(0)) return 1;
            if (control?.Stop.WaitOne(0)==true) return 0;
            int ready = 0;
            long lastHealthy=Environment.TickCount64;
            using var worker = Start(["worker",mode,snap.Id.ToString("N"),Environment.ProcessId.ToString(),profile.ToString()],
                line=>
                {
                    if (line=="EXTENDED" || (drill && line=="DRILL read-only worker"))
                    {
                        Interlocked.Exchange(ref lastHealthy,Environment.TickCount64);
                        Interlocked.Exchange(ref ready,1);
                        control?.Ready.Set();
                    }
                    if (line.StartsWith("HEALTH ",StringComparison.Ordinal))
                        Interlocked.Exchange(ref lastHealthy,Environment.TickCount64);
                });
            int limit = mode=="drill-timeout" ? 2000 : 25000;
            var clock = Stopwatch.StartNew();
            bool timedOut = false;
            bool aborted = false;
            long? stopRequested=null;
            long nextServerCheck=0;
            try
            {
                while (!worker.WaitForExit(100))
                {
                    aborted = launcher.HasExited || cancel.WaitOne(0);
                    long now=Environment.TickCount64;
                    if (ended?.WaitOne(0)==true && reaping==null)
                        reaping=SunshineSession.Reap(snap.Id,control!.Stop,shutdown.Token);
                    if (server!=0 && now>=nextServerCheck)
                    {
                        if (SunshineHook.ServerGone(server)){
                            if(!control!.Stop.WaitOne(0))Relay($"SERVER_GONE {snap.Id}");
                            control.Stop.Set();
                        }
                        nextServerCheck=now+2000;
                    }
                    timedOut = resident && Volatile.Read(ref ready)==1
                        ? now-Interlocked.Read(ref lastHealthy)>12000
                        : clock.ElapsedMilliseconds >= limit;
                    if (resident && (aborted || control!.Stop.WaitOne(0)))
                    {
                        control!.Stop.Set();
                        stopRequested ??= now;
                        if (now-stopRequested.Value>6000) break;
                    }
                    else if (aborted) break;
                    if (timedOut) break;
                }
            }
            finally
            {
                if (!worker.HasExited)
                {
                    Relay($"STOP worker={worker.Id} timeout={timedOut} aborted={aborted}");
                    worker.Kill();
                }
                if (!worker.WaitForExit(5000)) throw new TimeoutException("Worker did not terminate");
                worker.WaitForExit();
                shutdown.Cancel();
                if (reaping!=null)
                    try {await reaping;} catch (OperationCanceledException) {}
            }
            Relay($"EXIT {worker.ExitCode}");
            control?.Ready.Reset();
            if ((!aborted || resident) && (mode is "trial-validate" or "inspect-modes" || ready==1))
                result = mode switch
                {
                    "drill-crash" or "trial-crash" => worker.ExitCode==73 ? 0 : 1,
                    "drill-timeout" or "trial-timeout" => timedOut && worker.ExitCode!=0 ? 0 : 1,
                    _ => worker.ExitCode
                };
        }
        finally
        {
            bool applied;
            try{
                applied=await recovery.Restore(snap.Id,!drill && mode is not ("trial-validate" or "inspect-modes"));
            }catch{
                Relay($"RESTORE_UNCONFIRMED {snap.Id}");
                throw;
            }
            Relay($"RESTORED applied={applied} id={snap.Id}");
            if (owner.HasValue) SunshineSession.RemoveCursor(snap.Id);
        }
        return result;
    }

    public static async Task<int> Worker(string mode, Guid id, int guardPid, DisplayProfile profile)
    {
        using var parent = Process.GetProcessById(guardPid);
        if (parent.MainModule?.FileName != Environment.ProcessPath || parent.HasExited)
            throw new IOException("Missing recovery supervisor");
        if (mode is "drill-crash" or "drill-timeout")
        {
            if (LayoutJournal.Load(new LayoutJournal(Path.Combine(Root,"drills")).Pending).Id != id)
                throw new IOException("Unknown drill");
            Console.WriteLine("DRILL read-only worker");
            if (mode=="drill-crash") Environment.Exit(73);
            await Task.Delay(60000);
            return 1;
        }
        var snap = LayoutJournal.Load(Journal.Pending);
        if (snap.Id != id) throw new IOException("Unknown trial");
        using var gate = Mutex.OpenExisting(@"Local\ScreenDeck.Vdd");
        using var stop=mode=="hold" ? Resident.OpenStop() : null;
        return await Trial.Run(mode,snap,parent,profile,stop);
    }
}


