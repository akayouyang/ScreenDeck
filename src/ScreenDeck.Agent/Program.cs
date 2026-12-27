using ScreenDeck.Sunshine;
using ScreenDeck.Core;
using ScreenDeck.Agent;
using ScreenDeck.Display;
using Serilog;

Log.Logger = new LoggerConfiguration().WriteTo.File(
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ScreenDeck", "agent-.log"), rollingInterval:RollingInterval.Day,
        retainedFileCountLimit:7, shared:true).CreateLogger();

try
{
    if (args is ["sun-session"]) return await SunshineSession.Watch();
    if (args is ["sun-do"] or ["sun-undo"]) return await SunshineHook.Run(args[0]=="sun-do");
    if (args is ["sun-status"])
    {
        var files=SunshineFiles.Detect();
        var data=File.ReadAllBytes(files.Apps);
        var same=data.SequenceEqual(AppCatalog.Edit(data,Environment.ProcessPath!,"install"));
        Console.WriteLine($"Configuration {files.Root} output={files.Output():B} integrated={same}");
        return 0;
    }
    if (args is ["sun-plan",_,_] or ["sun-plan","rollback",_,_])
    {
        var files=SunshineFiles.Detect();
        if (args[1] is "install" or "repair") _=files.Output();
        var change=CatalogChange.Stage(files,Environment.ProcessPath!,args[1],args[2],args.Length==4 ? args[3] : null);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(change));
        return 0;
    }
    if (args is ["background",var requestedMode,"--temporary"])
    {
        Console.SetOut(TextWriter.Null);
        Console.SetError(TextWriter.Null);
        return await Guard.Launch("hold",DisplayProfile.Parse(requestedMode));
    }
    if (args is ["guard",var mode,var pid,var spec]) return await Guard.Supervise(mode,int.Parse(pid),DisplayProfile.Parse(spec));
    if (args is ["worker",var test,var id,var parent,var setting]) return await Guard.Worker(test,Guid.Parse(id),int.Parse(parent),DisplayProfile.Parse(setting));
    var profiles=new ProfileStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ScreenDeck","display.json"));
    if (args is ["profile",var selection]) profiles.Save(DisplayProfile.Parse(selection));
    if (args is ["profile"] or ["profile",_])
    {
        Console.WriteLine($"Selected {profiles.Load()} | standard={DisplayProfile.Standard} vivo={DisplayProfile.Pad5}");
        return 0;
    }
    if (args is ["status-json"])
    {
        var snapshot=await HostStatus.Sample(Resident.Stamp,MonitorPath.Active);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(snapshot));
        return 0;
    }
    if (args is ["stop-if",var stopId])return await Resident.RequestStop(Guid.Parse(stopId));
    if (args is ["status"])
    {
        Console.WriteLine($"ready={Resident.IsReady()} pending={Guard.Journal.IsPending} present={Driver.Present}");
        Session.Print(MonitorPath.Active());
        return 0;
    }
    if (args is ["stop"]) return await Resident.RequestStop();
    if (args is ["inspect-modes","--temporary"]) return await Guard.Launch("inspect-modes",DisplayProfile.Pad5);
    if (args is ["start" or "hold" or "trial" or "trial-validate",_,"--temporary"] or ["start" or "hold","--temporary"])
    {
        var profile=args.Length==3 ? DisplayProfile.Parse(args[1]) : profiles.Load();
        return args[0]=="start" ? await Resident.Start(profile) : await Guard.Launch(args[0],profile);
    }
    if (args is ["trial" or "trial-validate" or "trial-crash" or "trial-timeout","--temporary"]) return await Guard.Launch(args[0]);
    if (args is ["drill-crash" or "drill-timeout"]) return await Guard.Launch(args[0]);
    var journal = Guard.Journal;
    if (args is ["backup"])
    {
        var snap = await new Recovery(new DisplayConfig(),journal,()=>Driver.Present).Prepare(false);
        Console.WriteLine(journal.FileName(snap.Id));
        foreach (var output in snap.Baseline.Paths.OrderByDescending(p=>p.Active).DistinctBy(p=>p.Path))
            Console.WriteLine(snap.Baseline.Describe(output));
        Console.WriteLine("VALIDATED");
        return 0;
    }
    if (args is ["verify",var backupId])
    {
        var requested = Guid.Parse(backupId);
        var original = LayoutJournal.Load(journal.FileName(requested));
        if (original.Id != requested) throw new IOException("Snapshot ID mismatch");
        var api = new DisplayConfig();
        var live = api.Read();
        api.Validate(LayoutPlanner.Restore(original.Baseline,live));
        var match = LayoutPlanner.Matches(original.Baseline,live);
        Console.WriteLine($"VALIDATED id={requested} matches={match} pending={journal.IsPending}");
        return match ? 0 : 6;
    }
    if (args is ["recover",var transaction])
    {
        using var exclusive = new Mutex(false,@"Local\ScreenDeck.Vdd",out bool owned);
        if (!owned) throw new IOException("Agent running");
        var owner=Guid.Parse(transaction);
        bool applied;
        try{
            applied=await new Recovery(new DisplayConfig(),journal,()=>Driver.Present).Restore(owner,true);
        }catch{
            Log.Warning("RESTORE_UNCONFIRMED {Owner}",owner);
            throw;
        }
        Log.Information("RESTORED manual=True applied={Applied} id={Owner}",applied,owner);
        Console.WriteLine($"RESTORED applied={applied}");
        return 0;
    }
    if (journal.IsPending)
    {
        Console.Error.WriteLine($"Pending restore {LayoutJournal.Load(journal.Pending).Id}");
        if (args is not ["probe"]) return 5;
    }
    if (args is not (["probe"] or ["test-normal"] or ["test-watchdog"]))
    {
        Console.Error.WriteLine("ScreenDeck.Agent probe | backup | verify <id> | recover <id> | drill-crash | drill-timeout | trial[-validate|-crash|-timeout] --temporary | profile [preset] | start/hold [preset] --temporary | status | status-json | stop | stop-if <id> | inspect-modes --temporary | test-normal | test-watchdog");
        return 2;
    }
    using var gate = new Mutex(false, @"Local\ScreenDeck.Vdd", out bool first);
    if (!first && args[0] != "probe") throw new IOException("Agent already running");
    var status = Driver.Status;
    Console.WriteLine($"Driver {status} present={Driver.Present}");
    Session.Print(MonitorPath.Active());
    if (status != DriverStatus.Ready) return 3;
    using var driver = Driver.Open();
    int version = driver.Version;
    Console.WriteLine($"Open OK, VDD version response {version}");
    if (version < 0) return 4;
    if (args[0] == "probe") return 0;
    using var quit = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.Cancel(); };
    await Session.Run(driver, args[0], quit.Token);
    return 0;
}
catch(Exception ex)
{
    Log.Error(ex, "Agent failed");
    Console.Error.WriteLine(ex);
    return 1;
}
finally { Log.CloseAndFlush(); }

