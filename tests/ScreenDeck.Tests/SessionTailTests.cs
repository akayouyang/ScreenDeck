using System.Text;
using ScreenDeck.Sunshine;
using Xunit;

namespace ScreenDeck.Tests;

public class SessionTailTests:IDisposable
{
    readonly DirectoryInfo folder=Directory.CreateTempSubdirectory("ScreenDeck-Tail-");
    string Log=>Path.Combine(folder.FullName,"service.log");
    const string Prefix="[2026-01-01 10:00:00.000]: Info: ";
    public void Dispose()=>folder.Delete(true);
    SessionTail Begin(string initial="history\n"){
        File.WriteAllText(Log,initial);
        return SessionTail.Resume(Log,SessionTail.Mark(Log));
    }

    [Fact]
    public void NoHistoricalEvidenceAndNoRepeatedRecords(){
        var tail=Begin(Prefix+"CLIENT CONNECTED\n");
        var data=new List<string>();
        Assert.True(tail.Poll(data.Add));
        Assert.Empty(data);
        File.AppendAllText(Log,"one\r\ntwo\n");
        Assert.True(tail.Poll(data.Add));
        Assert.True(tail.Poll(data.Add));
        Assert.Equal(["one","two"],data);
    }

    [Fact]
    public void IgnoreOldPartialRecordWithoutStoringPrivateText(){
        File.WriteAllText(Log,"PRIVATE\nold fragment");
        var marker=SessionTail.Mark(Log);
        Assert.DoesNotContain("PRIVATE",marker);
        var tail=SessionTail.Resume(Log,marker);
        var seen=new List<string>();
        Assert.False(tail.Poll(seen.Add));
        File.AppendAllText(Log,"continued\nnew\n");
        Assert.True(tail.Poll(seen.Add));
        Assert.Equal(["new"],seen);
    }

    [Fact]
    public void ReconnectCannotExpireWhileLineIsSplit(){
        var tail=Begin();
        var activity=new SessionActivity();
        File.AppendAllText(Log,Prefix+"CLIENT CONNECTED\n"+Prefix+"CLIENT DISCONNECTED\n"+
            Prefix+"Async encoder teardown complete\n"+Prefix+"CLIENT CON");
        Assert.False(tail.Poll(line=>activity.Observe(line,1)));
        Assert.True(activity.Expired(16000));
        Assert.False(tail.Poll(line=>activity.Observe(line,16000)));
        File.AppendAllText(Log,"NECTED\n");
        Assert.True(tail.Poll(line=>activity.Observe(line,16001)));
        Assert.False(activity.Expired(16002));
        Assert.Equal(1,activity.Clients);
    }

    [Fact]
    public void SplitUnicodeSurvives(){
        var tail=Begin("");
        var seen=new List<string>();
        var bytes=Encoding.UTF8.GetBytes("终端\n");
        for(int i=0;i<bytes.Length;i++){
            using(var stream=File.Open(Log,FileMode.Append))stream.WriteByte(bytes[i]);
            Assert.Equal(i==bytes.Length-1,tail.Poll(seen.Add));
        }
        Assert.Equal(["终端"],seen);
    }

    [Fact]
    public void TruncateRegrowAndReplacementCannotInventAnExit(){
        var tail=Begin();
        File.WriteAllText(Log,"new log with stale messages\n");
        Assert.Throws<IOException>(()=>tail.Poll(_=>throw new Exception()));
        tail=Begin();
        File.Move(Log,Log+".previous");
        File.WriteAllText(Log,"replacement\n");
        Assert.Throws<IOException>(()=>tail.Poll(_=>throw new Exception()));
        tail=Begin();
        File.WriteAllText(Log,"");
        Assert.Throws<IOException>(()=>tail.Poll(_=>throw new Exception()));
    }

    [Fact]
    public void NewDataDuringObservationDefersDecision(){
        var tail=Begin();
        File.AppendAllText(Log,"end\n");
        Assert.False(tail.Poll(_=>File.AppendAllText(Log,"resume\n")));
        Assert.True(tail.Poll(line=>Assert.Equal("resume",line)));
    }

    [Fact]
    public void BacklogMustBeFullyConsumed(){
        var tail=Begin();
        File.AppendAllText(Log,string.Concat(Enumerable.Repeat(new string('A',1023)+"\n",600)));
        int count=0;
        Assert.False(tail.Poll(_=>count++));
        Assert.True(tail.Poll(_=>count++));
        Assert.Equal(600,count);
    }

    [Fact]
    public void CorruptMarkerAndOversizedLineFailClosed(){
        var tail=Begin();
        Assert.Throws<IOException>(()=>SessionTail.Resume(Log,"1234"));
        Assert.Throws<IOException>(()=>SessionTail.Resume(Log,"{}"));
        File.AppendAllText(Log,new string('x',70000));
        Assert.Throws<IOException>(()=>tail.Poll(_=>{}));
    }
}
