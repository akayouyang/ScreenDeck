using ScreenDeck.Core;
using ScreenDeck.Display;
using System.ComponentModel;
using System.Diagnostics;

namespace ScreenDeck.Agent;

internal static class Trial
{
    static readonly DockStore Placements=new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ScreenDeck"));

    static Layout Select(DisplayConfig api,Layout baseline,Layout live,DisplayProfile profile)
    {
        bool automatic=Environment.GetEnvironmentVariable(SunshineHook.OwnerVariable)!=null;
        foreach (var route in Extension.Candidates(baseline,live,profile))
        {
            var candidate=automatic?LiveMode.AlignTablet(route,profile,Placements):route;
            var output = candidate.Active.Single(p=>p.IsVdd);
            try
            {
                api.Validate(candidate);
                Console.WriteLine($"VALIDATED {candidate.Describe(output)} adapter={output.Route.Source.Adapter.Low}");
                Show(candidate);
                return candidate;
            }
            catch (Win32Exception e)
            {
                Console.WriteLine($"Rejected source {output.Route.Source.Id}: {e.NativeErrorCode}");
            }
        }
        throw new IOException("No independent route accepted by Windows");
    }

    static void Show(Layout layout)
    {
        foreach (var p in layout.Active)
            Console.WriteLine(layout.Describe(p));
    }

    public static async Task<int> Run(string mode,Snapshot snap,Process parent,DisplayProfile profile,EventWaitHandle? stop)
    {
        if (mode is not ("trial" or "trial-crash" or "trial-timeout" or "trial-validate" or "inspect-modes" or "hold"))
            throw new ArgumentException("Unknown trial");
        var api = new DisplayConfig();
        var recovery = new Recovery(api,Guard.Journal,()=>Driver.Present);
        var baseline = snap.Baseline;
        if (Driver.Status!=DriverStatus.Ready || Driver.Present!=0 ||
            !LayoutPlanner.Matches(baseline,api.Read()) || parent.HasExited)
            throw new IOException("Cannot start trial; baseline or guard changed");
        bool Owns() => !parent.HasExited && stop?.WaitOne(0)!=true &&
            LayoutJournal.Load(Guard.Journal.Pending).Id==snap.Id &&
            (Environment.GetEnvironmentVariable(SunshineHook.OwnerVariable)==null || SunshineHook.Owns(snap.Id));
        var hotplug=new Hotplug(baseline,()=>Driver.Present,Owns,Console.WriteLine);
        for (int attempt=1;attempt<=2;attempt++)
        {
            if (!Owns() || Driver.Status!=DriverStatus.Ready || Driver.Present!=0 ||
                !LayoutPlanner.Matches(baseline,api.Read()))
                throw new IOException("Cannot plug into a changed desktop");
            using var driver=Driver.Open();
            if (driver.Version<0) throw new IOException("VDD version unavailable");
            using var lease=new DisplayLease(driver);
            Console.WriteLine($"ADD attempt={attempt} index={lease.Index}");
#if SCREENDECK_EARLY_LOSS_DRILL
            if (attempt==1 && mode=="hold")
            {
                Console.WriteLine("DRILL suspending first heartbeat");
                lease.SuspendForWatchdogTest();
            }
#endif
            Layout plugged;
            try { plugged=await hotplug.Wait(recovery,lease); }
            catch
            {
                // If enumeration is ambiguous, rely on the watchdog, never remove a reused index.
                lease.Abandon();
                throw;
            }
            if (plugged.Paths.Any(p=>p.IsVdd))
                return await Extend(mode,snap,parent,profile,stop,api,recovery,lease,plugged);
            lease.Abandon();
            if (mode!="hold" || attempt!=1 || !LayoutPlanner.Matches(baseline,plugged))
                throw new IOException("Virtual display disappeared before mode selection");
            // No writes are allowed between attempts. Recheck after the old heartbeat stops.
            var restored=await recovery.Stable(l=>Driver.Present==0 && LayoutPlanner.Matches(baseline,l));
            if (!hotplug.CanRetry(restored)) throw new IOException("Unsafe to retry hotplug");
            Console.WriteLine($"EARLY-LOSS baseline verified id={snap.Id} retry=1");
        }
        throw new IOException("Hotplug attempts exhausted");
    }

    static async Task<int> Extend(string mode,Snapshot snap,Process parent,DisplayProfile profile,
        EventWaitHandle? stop,DisplayConfig api,Recovery recovery,DisplayLease lease,Layout plugged)
    {
        var baseline=snap.Baseline;
        Console.WriteLine($"PLUGGED index={lease.Index}");
        Show(plugged);
        var aware=api.VirtualInventory();
        Console.WriteLine($"Virtual-aware inventory reports {aware.Paths.Count(p=>p.IsVdd)} VDD routes");
        Console.WriteLine($"REQUEST {profile}");
        var plan=Select(api,baseline,aware,profile);
        if (mode is "trial-validate" or "inspect-modes") return 0;
        if (stop?.WaitOne(0)==true) return 1;
        if (lease.Fault.IsCompleted) throw await lease.Fault;
        if (parent.HasExited || Driver.Present!=1 ||
            !LayoutPlanner.Matches(plugged,api.Read()) || LayoutJournal.Load(Guard.Journal.Pending).Id!=snap.Id)
            throw new IOException("Guard or topology changed during validation");
        Console.WriteLine($"PRE-APPLY pulses={lease.Pulses} maxGapMs={lease.MaxGapMs}");
        api.Apply(plan);
        // Query the same view used to apply the virtual-mode-aware paths.
        string? previous=null;
        bool Confirm(Layout l)
        {
            if (lease.Fault.IsCompletedSuccessfully)
                throw new InvalidOperationException("VDD heartbeat failed",lease.Fault.Result);
            var count=Driver.Present;
            var summary=string.Join(" | ",l.Active.Select(p=>l.Describe(p)+$" scale={p.Route.Target.Scaling} scan={p.Route.Target.Scan}"));
            var state=$"PnP={count} physical={LayoutPlanner.Matches(baseline,Extension.WithoutVdd(l))} connected={l.Connected.Length} {summary}";
            if (state!=previous) Console.WriteLine($"{state} pulses={lease.Pulses} maxGapMs={lease.MaxGapMs}");
            previous=state;
            return count==1 && Extension.Verified(baseline,plan,l);
        }
        Layout extended;
        try { extended = await recovery.Stable(Confirm,read:api.VirtualInventory); }
        catch
        {
            Console.WriteLine($"FAILED pulses={lease.Pulses} maxGapMs={lease.MaxGapMs} present={Driver.Present}");
            if (Driver.Present==0 && !api.Read().Paths.Any(p=>p.IsVdd))
            {
                lease.SuspendForWatchdogTest();
                lease.MarkExpired();
            }
            throw;
        }
        Show(extended);
        Session.Print(MonitorPath.Active());
        bool managed=Environment.GetEnvironmentVariable(SunshineHook.OwnerVariable)!=null;
        using var changes=mode=="hold"? new ModePipe(snap.Id) : null;
        var settling=new Recovery(api,Guard.Journal,()=>Driver.Present,180,3000);
        bool Owned()=>!parent.HasExited && stop?.WaitOne(0)==false && Driver.Present==1 &&
            !lease.Fault.IsCompleted && LayoutJournal.Load(Guard.Journal.Pending).Id==snap.Id &&
            SunshineHook.Owns(snap.Id)==managed;
        async Task Check(Layout expected)
        {
            await settling.Stable(l=>Owned() && Extension.Verified(baseline,expected,l),read:api.VirtualInventory);
        }
        async Task ConfirmTablet(Layout expected)
        {
            await Check(expected);
            if(!managed)return;
            var desktop=expected.Desktop(expected.Active.Single(p=>p.IsVdd));
            var preset=new DisplayProfile(desktop.A,desktop.B,144);
            if(preset.IsHd || preset==DisplayProfile.Seamless){
                await TabletScale.Ensure(expected,preset,()=>Owned() &&
                    Extension.Verified(baseline,expected,api.VirtualInventory()));
                await Check(expected);
            }
        }
        if(managed)await ConfirmTablet(plan);

        async Task<bool> Switch(DisplayProfile target)
        {
            if(managed)
            {
                var screen=MonitorPath.Active().SingleOrDefault(s=>s.Parsec);
                if(!Owned() || !target.IsTabletPreset() || screen==null ||
                   !DisplayModes.Enumerate(screen).Contains(target))return false;
            }
            Console.WriteLine($"HEALTH changing={target} id={snap.Id} pulses={lease.Pulses}");
            var result=await LiveMode.Change(baseline,plan,target,api,api.VirtualInventory,Owned,ConfirmTablet,alignTablet:managed,store:Placements);
            plan=result.Plan;
            Console.WriteLine($"MODE id={snap.Id} request={target} applied={result.Applied} {result.Detail}");
            return result.Applied;
        }
        Console.WriteLine("EXTENDED");
        if (mode=="trial-crash") Environment.Exit(73);
        var timer=Stopwatch.StartNew();
        long healthAt=0, lastPulse=lease.Pulses;
        while (mode=="hold" || timer.Elapsed.TotalSeconds < (mode=="trial-timeout" ? 45 : 4))
        {
            if (lease.Fault.IsCompleted) throw await lease.Fault;
            if (Driver.Present==0)
            {
                lease.SuspendForWatchdogTest();
                lease.MarkExpired();
                throw new IOException("Monitor disappeared. Dropped stale lease");
            }
            if (parent.HasExited || Driver.Present!=1)
                throw new IOException("Lost recovery guard or device");
            Layout updated;
            // A Windows Settings drag can briefly expose a partially rebuilt
            // CCD inventory. Never apply a mode or accept pipe commands then.
            for(int retry=0;;retry++){
                try{
                    if(Extension.TryFollowMove(baseline,plan,api.VirtualInventory(),out updated))break;
                }catch(Win32Exception) when(retry<4){}
                if(retry>=4 || mode!="hold" || !Owned())
                    throw new IOException("Display identity, mode or physical layout changed");
                await Task.Delay(150);
            }
            if(!ReferenceEquals(plan,updated)){
                plan=updated;
                var position=plan.Desktop(plan.Active.Single(p=>p.IsVdd));
                Console.WriteLine($"MOVED virtual display ({position.X},{position.Y})");
            }
            if (stop?.WaitOne(0)==true) break;
            if (changes!=null) await changes.Poll(Switch);
            if (mode=="hold" && timer.ElapsedMilliseconds-healthAt>=3000)
            {
                long pulses=lease.Pulses;
                if (pulses<=lastPulse) throw new IOException("No VDD heartbeat progress");
                Console.WriteLine($"HEALTH elapsedMs={timer.ElapsedMilliseconds} pulses={pulses} maxGapMs={lease.MaxGapMs}");
                healthAt=timer.ElapsedMilliseconds;
                lastPulse=pulses;
            }
            await Task.Delay(mode=="hold" ? 750 : 350);
        }
        return 0;
    }
}
