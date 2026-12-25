namespace ScreenDeck.Core;

public interface IVdd
{
    int Add();
    void Ping();
    void Remove(int index);
}

// One agent owns at most one index. No enumeration-based deletion.
public sealed class DisplayLease : IDisposable
{
    readonly IVdd driver;
    readonly ManualResetEventSlim stop = new();
    readonly Thread worker;
    readonly TaskCompletionSource<Exception> fault = new(TaskCreationOptions.RunContinuationsAsynchronously);
    int disposed;
    long pulses, maxGap;
    public long Pulses => Interlocked.Read(ref pulses);
    public long MaxGapMs => Interlocked.Read(ref maxGap);
    public int Index { get; }
    public Task<Exception> Fault => fault.Task;
    public DisplayLease(IVdd driver)
    {
        this.driver = driver;
        worker = new Thread(KeepAlive) { IsBackground = true, Name = "Parsec heartbeat" };
        Index = driver.Add();
        if (Index < 0) throw new IOException("VDD add failed");
        try { worker.Start(); }
        catch { driver.Remove(Index); throw; }
    }

    void KeepAlive()
    {
        try
        {
            long previous = Environment.TickCount64;
            while (!stop.IsSet)
            {
                driver.Ping();
                var now = Environment.TickCount64;
                Interlocked.Increment(ref pulses);
                if (now - previous > MaxGapMs) Interlocked.Exchange(ref maxGap, now - previous);
                previous = now;
                if (stop.Wait(30)) break;
            }
        }
        catch (Exception e) { fault.TrySetResult(e); }
    }

    public void SuspendForWatchdogTest()
    {
        stop.Set();
        worker.Join();
    }

    // When ownership is uncertain, leave cleanup to the driver watchdog.
    // The caller must verify restoration separately before another add.
    public void Abandon()
    {
        if (Interlocked.Exchange(ref disposed,1)!=0) return;
        SuspendForWatchdogTest();
        stop.Dispose();
    }

    // Only after DisplayConfig confirms independent watchdog cleanup.
    public void MarkExpired()
    {
        if (worker.IsAlive) throw new InvalidOperationException();
        if (Interlocked.Exchange(ref disposed, 1) == 0) stop.Dispose();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        SuspendForWatchdogTest();
        stop.Dispose();
        driver.Remove(Index);
    }
}


