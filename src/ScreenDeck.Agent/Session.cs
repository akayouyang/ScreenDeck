using ScreenDeck.Core;
using ScreenDeck.Display;
using ScreenDeck.Sunshine;
using Serilog;
using System.Text.Json;
using System.Diagnostics;

namespace ScreenDeck.Agent;

internal static class Session
{
    public static void Print(MonitorPath[] paths)
    {
        foreach (var monitor in paths)
            Console.WriteLine($"{JsonSerializer.Serialize(monitor)} predicted={OutputIdentity.Predict(monitor.Path):B}");
    }

    static async Task<MonitorPath[]> Until(Func<MonitorPath[],bool> check, string error)
    {
        var clock = Stopwatch.StartNew();
        MonitorPath[]? last = null;
        int stable = 0;
        while (clock.Elapsed < TimeSpan.FromSeconds(12))
        {
            try
            {
                var current = MonitorPath.Active();
                if (last == null || !current.SequenceEqual(last))
                    Log.Information("Sample {Present} Parsec, {Count} active", Driver.Present, current.Length);
                if (last == null || !current.SequenceEqual(last)) stable = 0;
                last = current;
                if (check(current) && ++stable >= 5) return current;
            }
            catch (System.ComponentModel.Win32Exception e) { stable = 0; Log.Debug(e, "Display transition"); }
            await Task.Delay(150);
        }
        Print(MonitorPath.Active());
        throw new TimeoutException(error);
    }

    public static async Task Run(Driver driver, string mode, CancellationToken token)
    {
        var baseline = MonitorPath.Active();
        if (Driver.Present != 0 || baseline.Length == 0 || baseline.Any(p => p.Parsec))
            throw new IOException("No safe baseline or existing Parsec monitor");
        Log.Information("Begin {Mode} with {@Baseline}", mode, baseline);
        try
        {
            using var lease = new DisplayLease(driver);
            Log.Information("Created index {Index}", lease.Index);
            var active = await Until(p => Driver.Present == 1 && (Topology.IsExtension(baseline,p) ||
                (mode != "hold" && baseline.All(p.Contains))),
                "No independent Parsec display with unchanged baseline");
            Print(active);
            Console.WriteLine($"READY index={lease.Index} present={Driver.Present} extended={Topology.IsExtension(baseline,active)}");
            var duration = mode == "hold" ? Timeout.Infinite : 4000;
            var delay = Task.Delay(duration, token);
            if (await Task.WhenAny(lease.Fault, delay) == lease.Fault) throw await lease.Fault;
            if (!token.IsCancellationRequested && Driver.Present != 1) throw new IOException("Lost PnP monitor during heartbeat");
            if (mode == "test-watchdog" && !token.IsCancellationRequested)
            {
                lease.SuspendForWatchdogTest();
                var timer = Stopwatch.StartNew();
                await Until(p => Driver.Present == 0 && baseline.SequenceEqual(p), "Watchdog did not restore baseline");
                lease.MarkExpired();
                Console.WriteLine($"WATCHDOG restored in {timer.ElapsedMilliseconds} ms with handle open");
            }
        }
        finally
        {
            await Until(p => Driver.Present == 0 && baseline.SequenceEqual(p), "Baseline mismatch after cleanup");
            Log.Information("Baseline restored");
            Console.WriteLine("RESTORED");
        }
    }
}




