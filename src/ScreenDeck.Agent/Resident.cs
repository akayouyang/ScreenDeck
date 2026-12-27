using System.Runtime.InteropServices;
using System.Text;
using System.Diagnostics;
using ScreenDeck.Core;
using ScreenDeck.Display;

namespace ScreenDeck.Agent;

// The guard owns both events. Named objects are scoped to this interactive session.
internal sealed class Resident : IDisposable
{
    const string StopName = @"Local\ScreenDeck.Resident.Stop";
    const string ReadyName = @"Local\ScreenDeck.Resident.Ready";
    public EventWaitHandle Stop { get; } = new(false,EventResetMode.ManualReset,StopName);
    public EventWaitHandle Ready { get; } = new(false,EventResetMode.ManualReset,ReadyName);

    public static EventWaitHandle OpenStop() => EventWaitHandle.OpenExisting(StopName);
    public void Dispose() { Ready.Dispose(); Stop.Dispose(); }

    public static bool IsReady()
    {
        if (!EventWaitHandle.TryOpenExisting(ReadyName,out var ready)) return false;
        using (ready) return ready.WaitOne(0);
    }

    internal static SessionStamp Stamp(){
        var journal=Guard.Journal;
        Guid? pending=journal.IsPending?LayoutJournal.Load(journal.Pending).Id:null;
        return new(IsReady(),pending,Driver.Present,pending.HasValue && SunshineHook.Owns(pending.Value));
    }

    public static async Task<int> RequestStop(Guid? expected=null,bool sunshine=false)
    {
        if (!EventWaitHandle.TryOpenExisting(StopName,out var signal))
        {
            Console.WriteLine("No resident session");
            return Guard.Journal.IsPending ? 5 : 0;
        }
        var journal=Guard.Journal;
        using(signal){
            // Recheck after acquiring the event handle so an old UI selection
            // cannot stop a replacement session.
            if(expected.HasValue && !Stamp().CanStop(expected.Value,sunshine))
                throw new IOException("会话已切换，未发送停止请求。");
            signal.Set();
        }
        var timeout=Stopwatch.StartNew();
        while (timeout.Elapsed.TotalSeconds<45)
        {
            if (!Mutex.TryOpenExisting(@"Local\ScreenDeck.Vdd",out var gate))
            {
                if (journal.IsPending || Driver.Present!=0)
                    throw new IOException("Stop incomplete. Check recovery status");
                Console.WriteLine("STOPPED");
                return 0;
            }
            gate.Dispose();
            await Task.Delay(200);
        }
        throw new TimeoutException("No confirmed shutdown");
    }

    [DllImport("ScreenDeck.Native.dll", CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int sd_start_detached(StringBuilder command,out int pid);

    public static async Task<int> Start(DisplayProfile profile)
    {
        if (Guard.Journal.IsPending || IsReady()) throw new IOException("Session or rollback already active");
        var exe=Environment.ProcessPath!;
        if (!Path.GetFileName(exe).Equals("ScreenDeck.Agent.exe",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Use the ScreenDeck.Agent.exe apphost");
        // A background process must not inherit the caller's PowerShell pipeline.
        // The child logs via Serilog and never writes into these pipes.
        using var startGate=new Mutex(false,@"Local\ScreenDeck.Start",out var first);
        if (!first) throw new IOException("A resident session is already starting");
        if (EventWaitHandle.TryOpenExisting(StopName,out var existing))
        {
            existing.Dispose();
            throw new IOException("A resident session is already running");
        }
        var command=new StringBuilder($"\"{exe}\" background {profile.Checked()} --temporary");
        int error=sd_start_detached(command,out int pid);
        if (error!=0) throw new System.ComponentModel.Win32Exception(error);
        using var launcher=Process.GetProcessById(pid);
        var wait=Stopwatch.StartNew();
        while (!launcher.HasExited)
        {
            if (wait.Elapsed.TotalSeconds>50)
            {
                if (EventWaitHandle.TryOpenExisting(StopName,out var signal))
                    using (signal) signal.Set();
                throw new TimeoutException("Start timed out. Check recovery status");
            }
            if (IsReady())
            {
                Console.WriteLine($"EXTENDED {profile} launcher={launcher.Id}");
                return 0;
            }
            await Task.Delay(200);
        }
        // GetProcessById does not guarantee an exit code after the native handle closes.
        throw new IOException($"Launcher {pid} exited before readiness. See ScreenDeck agent log");
    }
}


