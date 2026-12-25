using System.IO.Pipes;

namespace ScreenDeck.Core;

// One request per connection. The name expires with the recovery transaction.
public sealed class ModePipe : IDisposable
{
    static string Name(Guid id)=>"ScreenDeck.Mode."+id.ToString("N");
    readonly NamedPipeServerStream pipe;
    Task connected;
    public ModePipe(Guid id)
    {
        pipe=new(Name(id),PipeDirection.InOut,1,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        connected=pipe.WaitForConnectionAsync();
    }

    public async Task Poll(Func<DisplayProfile,Task<bool>> change)
    {
        if(!connected.IsCompleted)return;
        await connected;
        try
        {
            byte[] data=new byte[12];
            using var read=new CancellationTokenSource(1000);
            try {await pipe.ReadExactlyAsync(data,read.Token);}
            catch(Exception e) when(e is IOException or OperationCanceledException){return;}
            var mode=new DisplayProfile(BitConverter.ToUInt32(data),BitConverter.ToUInt32(data,4),BitConverter.ToUInt32(data,8));
            try {mode.Checked();} catch(ArgumentOutOfRangeException){return;}
            bool success=await change(mode);
            using var write=new CancellationTokenSource(1000);
            try
            {
                await pipe.WriteAsync(new byte[]{success?(byte)1:(byte)0},write.Token);
                await pipe.ReadAsync(data.AsMemory(0,1),write.Token);
            }
            catch(Exception e) when(e is IOException or OperationCanceledException){}
        }
        finally
        {
            pipe.Disconnect();
            connected=pipe.WaitForConnectionAsync();
        }
    }

    public static async Task<bool> Request(Guid id,DisplayProfile mode)
    {
        mode.Checked();
        using var client=new NamedPipeClientStream(".",Name(id),PipeDirection.InOut,
            PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        using var limit=new CancellationTokenSource(14000);
        await client.ConnectAsync(2500,limit.Token);
        byte[] data=[..BitConverter.GetBytes(mode.Width),..BitConverter.GetBytes(mode.Height),..BitConverter.GetBytes(mode.Hz)];
        await client.WriteAsync(data,limit.Token);
        var answer=new byte[1];
        await client.ReadExactlyAsync(answer,limit.Token);
        return answer[0]==1;
    }
    public void Dispose()=>pipe.Dispose();
}
