using ScreenDeck.Core;
using Xunit;

namespace ScreenDeck.Tests;

public class LeaseTests
{
    sealed class Device(int id = 3, bool pingFails = false, bool removeFails = false) : IVdd
    {
        public List<int> Removed { get; } = [];
        public int Pulses;
        public int Add() => id;
        public void Ping()
        {
            if (pingFails) throw new IOException("ping");
            Interlocked.Increment(ref Pulses);
        }
        public void Remove(int index)
        {
            if (removeFails) throw new IOException("remove");
            Removed.Add(index);
        }
    }

    [Fact]
    public void NegativeIndexNeverRemoved()
    {
        var d = new Device(-1);
        Assert.Throws<IOException>(() => new DisplayLease(d));
        Assert.Empty(d.Removed);
    }

    [Fact]
    public void OwnsOnlyReturnedIndexAndStopsPinging()
    {
        var d = new Device(0);
        using var lease = new DisplayLease(d);
        Assert.True(SpinWait.SpinUntil(() => d.Pulses >= 3, 2000));
        lease.Dispose();
        lease.Dispose();
        Assert.Equal(d.Pulses,lease.Pulses);
        Assert.True(lease.MaxGapMs > 0);
        Assert.Equal(new[]{0}, d.Removed);
    }

    [Fact]
    public async Task HeartbeatFailureSignalled()
    {
        var d = new Device(pingFails:true);
        using (var lease = new DisplayLease(d))
            Assert.IsType<IOException>(await lease.Fault.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(new[]{3}, d.Removed);
    }

    [Fact]
    public void RemoveErrorPropagates()
    {
        var lease = new DisplayLease(new Device(removeFails:true));
        Assert.Throws<IOException>(lease.Dispose);
    }

    [Fact]
    public void ExpiredIndexIsNotRemoved()
    {
        var d = new Device();
        using (var lease = new DisplayLease(d))
        {
            lease.SuspendForWatchdogTest();
            lease.MarkExpired();
        }
        Assert.Empty(d.Removed);
    }
}

