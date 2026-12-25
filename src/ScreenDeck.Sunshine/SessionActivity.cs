namespace ScreenDeck.Sunshine;

// Consume only records appended after this application's Do. Losing the log
// must never be interpreted as a client leaving.
public sealed class SessionActivity
{
    public int Clients { get; private set; }
    public bool Reliable { get; private set; }=true;
    public bool ConnectedOnce { get; private set; }
    bool teardown;
    long? idleAt;

    public void Observe(string line,long now)
    {
        if (!Reliable) return;
        var marker=line.IndexOf("]: Info: ",StringComparison.Ordinal);
        if (marker<0 || !line.StartsWith('[')) return;
        string msg=line[(marker+9)..].Trim();
        if (msg.StartsWith("Sunshine version:") || msg.StartsWith("Executing Do Cmd:"))
        {
            Reliable=false;
            return;
        }
        if (msg=="CLIENT CONNECTED")
        {
            Clients++;
            ConnectedOnce=true;
            teardown=false;
            idleAt=null;
        }
        else if (msg=="CLIENT DISCONNECTED" || msg.EndsWith(": Ping Timeout",StringComparison.Ordinal))
        {
            if (Clients==0) { Reliable=false; return; }
            Clients--;
        }
        else if (msg=="Async encoder teardown complete" && ConnectedOnce) teardown=true;
        else if (msg.StartsWith("New streaming session started [",StringComparison.Ordinal))
        {
            teardown=false;
            idleAt=null;
        }
        // Sunshine probes several encoders during resume, even before a
        // client joins. Allow negotiation time without disarming cleanup
        // indefinitely if the client cancels during the probe.
        else if (msg.StartsWith("Creating encoder [",StringComparison.Ordinal) && idleAt.HasValue)
            idleAt=now;
        if (Clients==0 && teardown) idleAt??=now;
    }
    public bool Expired(long now) => Reliable && Clients==0 && teardown && idleAt is long when && now-when>=15000;
}
