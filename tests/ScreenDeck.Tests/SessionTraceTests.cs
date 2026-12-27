using ScreenDeck.Core;
using Xunit;

namespace ScreenDeck.Tests;

public class SessionTraceTests
{
    readonly Guid id=Guid.NewGuid(),other=Guid.NewGuid();
    static SessionTrace Read(params string[] lines)=>SessionTrace.Parse(lines.Select((s,i)=>
        $"2026-01-12 13:03:{i:00}.123 +08:00 [INF] {s}"));

    [Fact]
    public void CorrelatesOnlyCurrentSession(){
        var t=Read($"SESSION {other} managed x",$"CLIENTS {other} 2",$"SESSION {id} managed x","EXTENDED",
            $"CLIENTS {other} 2",$"CLIENTS {id} 1",$"RESTORED applied=True id={other}");
        Assert.Equal(1,t.Clients);
        Assert.False(t.Restored);
        Assert.Equal(3,t.Events.Length);
        Assert.Contains("未知",t.Connection(other,true));
        Assert.Empty(t.Connection(id,false));
        Assert.Contains("1 个",t.Connection(id,true));
    }

    [Fact]
    public void IncompleteEvidenceIsUnknown(){
        Assert.Empty(Read($"CLIENTS {id} 1","EXTENDED").Events);
        var t=Read($"SESSION {id} managed x","EXTENDED",$"CLIENTS {id} 1","Cannot determine disconnect. Waiting for explicit Quit App");
        Assert.Null(t.Clients);
        Assert.Contains("未知",t.Connection(id,true));
    }

    [Fact]
    public void ClientRequestBelongsToTheLiveSessionAndIsNotMeasuredFps(){
        var t=Read($"SESSION {id} managed x",$"STREAM_REQUEST {id} 2064 3096 60 14500",
            $"STREAM_REQUEST {other} 1920 1080 60 10");
        Assert.Equal(new StreamRequest(2064,3096,60,14500),t.Request);
        Assert.Null(t.VideoNote(other,DisplayProfile.Seamless));
        Assert.DoesNotContain("黑边",t.VideoNote(id,DisplayProfile.Seamless)!);
        Assert.Contains("黑边",t.VideoNote(id,DisplayProfile.MatchedLandscape)!);
        Assert.Contains("请求",t.Summary);
        Assert.Null((t with {Restored=true}).VideoNote(id,DisplayProfile.Seamless));
    }
    [Theory]
    [InlineData("0 1080 60 3")]
    [InlineData("2064 3096 0 3")]
    [InlineData("1920 1080 60 private")]
    [InlineData("1920 1080 60 3 injected")]
    public void IgnoreInvalidRequest(string value){
        var t=Read($"SESSION {id} managed x",$"STREAM_REQUEST {id} {value}");
        Assert.Null(t.Request);
        Assert.DoesNotContain(value,t.Summary);
    }

    [Fact]
    public void RestoreAndPrivacy(){
        var t=Read($"SESSION {id} managed x","ARMED PRIVATE","EARLY-LOSS PRIVATE","SCALE verified PRIVATE",
            $"CLIENTS {id} 1",$"CLIENTS {id} 0",$"RESTORED applied=True id={id}",$"CLIENTS {id} 1");
        Assert.True(t.Restored);
        Assert.Null(t.Clients);
        Assert.Contains("复核后重试",t.Summary);
        Assert.DoesNotContain("PRIVATE",t.Summary);
        Assert.DoesNotContain(id.ToString(),t.Summary);
    }
}
