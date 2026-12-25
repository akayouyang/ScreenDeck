using ScreenDeck.Sunshine;
using Xunit;
namespace ScreenDeck.Tests;

public class SessionActivityTests
{
    readonly SessionActivity activity=new();
    void Line(string message,long ms=0)=>activity.Observe($"[2026-12-25 16:16:13.000]: Info: {message}",ms);

    [Fact]
    public void RequiresEncoderTeardownAndGrace()
    {
        Line("CLIENT CONNECTED");
        Line("CLIENT DISCONNECTED",100);
        Assert.False(activity.Expired(50000));
        Line("Async encoder teardown complete",50001);
        Assert.False(activity.Expired(65000));
        Assert.True(activity.Expired(65001));
    }

    [Fact]
    public void VivoReconnectWithEncoderProbesAndFinalDisconnect()
    {
        // Relative milliseconds from the 19:10:00 vivo Pad5 Pro trace.
        Line("CLIENT CONNECTED",8246);
        Line("Creating encoder [hevc_nvenc]",9810);
        Line("CLIENT DISCONNECTED",35429);
        Line("Async encoder teardown complete",35457);
        Line("Creating encoder [h264_nvenc]",36745);
        Line("Creating encoder [av1_nvenc]",41800);
        Line("New streaming session started [active sessions: 1]",42033);
        Line("CLIENT CONNECTED",42246);
        Line("Creating encoder [hevc_nvenc]",43509);
        Assert.Equal(1,activity.Clients);
        Line("CLIENT DISCONNECTED",49068);
        Line("Async encoder teardown complete",49108);
        Assert.False(activity.Expired(50457));
        Assert.False(activity.Expired(64107));
        Assert.True(activity.Expired(64108));
    }

    [Fact]
    public void AbandonedProbeCannotLeaveTheDisplayRunningForever()
    {
        Line("CLIENT CONNECTED");
        Line("CLIENT DISCONNECTED",100);
        Line("Async encoder teardown complete",120);
        Line("Creating encoder [hevc_nvenc]",15000);
        Assert.False(activity.Expired(15120));
        Assert.True(activity.Expired(30000));
    }

    [Fact]
    public void AcceptedResumeProtectsClientDuringHandshake()
    {
        Line("CLIENT CONNECTED");
        Line("CLIENT DISCONNECTED",100);
        Line("Async encoder teardown complete",120);
        Line("New streaming session started [active sessions: 1]",15000);
        Assert.False(activity.Expired(15120));
    }

    [Fact]
    public void ResumeCancelsTimer()
    {
        Line("CLIENT CONNECTED");
        Line("CLIENT DISCONNECTED");
        Line("Async encoder teardown complete");
        Line("CLIENT CONNECTED",14000);
        Assert.False(activity.Expired(20000));
        Line("CLIENT DISCONNECTED",21000);
        Assert.False(activity.Expired(60000));
    }

    [Fact]
    public void MultiClientAndUnknownStateFailClosed()
    {
        Line("CLIENT CONNECTED");
        Line("CLIENT CONNECTED");
        Line("CLIENT DISCONNECTED");
        Line("Async encoder teardown complete");
        Assert.False(activity.Expired(50000));
        Line("CLIENT DISCONNECTED");
        Line("CLIENT DISCONNECTED");
        Assert.False(activity.Reliable);
        Assert.False(activity.Expired(50000));
    }

    [Fact]
    public void NewLaunchCannotReuseOldEvidence()
    {
        Line("CLIENT CONNECTED");
        Line("client: Ping Timeout");
        Line("Async encoder teardown complete");
        Assert.True(activity.Expired(16000));
        Line("Executing Do Cmd: [other]");
        Assert.False(activity.Expired(30000));
    }
}
