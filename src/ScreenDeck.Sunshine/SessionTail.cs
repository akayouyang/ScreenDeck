using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ScreenDeck.Sunshine;

// Re-open the current log path for each poll. A long-lived handle can point
// at a rotated file and miss a reconnect in its replacement.
public sealed class SessionTail
{
    const int MaxBatch=512*1024, MaxLine=64*1024;
    static readonly UTF8Encoding Strict=new(false,true);
    sealed record Cursor(long Position,long Created,string Anchor,bool SkipFragment);
    readonly string path;
    Cursor cursor;
    SessionTail(string file,Cursor initial){path=file;cursor=initial;}
    static FileStream Open(string file)=>new(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
    static string Anchor(FileStream stream,long position){
        Span<byte> sample=stackalloc byte[(int)Math.Min(position,256)];
        stream.Position=position-sample.Length;
        stream.ReadExactly(sample);
        return Convert.ToHexString(SHA256.HashData(sample));
    }
    public static string Mark(string path){
        using var stream=Open(path);
        long length=stream.Length;
        bool fragment=false;
        if(length!=0){
            stream.Position=length-1;
            fragment=stream.ReadByte()!='\n';
        }
        return JsonSerializer.Serialize(new Cursor(length,File.GetCreationTimeUtc(stream.SafeFileHandle).Ticks,
            Anchor(stream,length),fragment));
    }
    public static SessionTail Resume(string file,string marker){
        if(marker.Length>512)throw new IOException("Invalid session cursor");
        try{
            var saved=JsonSerializer.Deserialize<Cursor>(marker);
            if(saved==null || saved.Position<0 || saved.Created<=0 || saved.Anchor?.Length!=64)
                throw new IOException("Invalid session cursor");
            return new(file,saved);
        }catch(JsonException ex){throw new IOException("Unreadable session cursor",ex);}
    }
    void Verify(FileStream stream){
        if(stream.Length<cursor.Position || File.GetCreationTimeUtc(stream.SafeFileHandle).Ticks!=cursor.Created ||
           Anchor(stream,cursor.Position)!=cursor.Anchor)
            throw new IOException("Sunshine log truncated or replaced");
    }

    // Only a fully consumed batch permits a disconnect decision. Leave partial
    // UTF-8 records unread so that the next poll can decode them in one piece.
    public bool Poll(Action<string> observe)
    {
        using var stream=Open(path);
        Verify(stream);
        long start=cursor.Position;
        int count=(int)Math.Min(MaxBatch,stream.Length-start);
        if(count<0)throw new IOException("Sunshine log shortened");
        if(count==0){
            using var current=Open(path);
            Verify(current);
            return !cursor.SkipFragment && current.Length==start;
        }
        byte[] buffer=new byte[count];
        stream.Position=start;
        stream.ReadExactly(buffer);
        int first=0;
        bool skip=cursor.SkipFragment;
        for(int i=0;i<buffer.Length;i++){
            if(i-first>MaxLine)throw new IOException("Sunshine log record too long");
            if(buffer[i]!='\n')continue;
            if(!skip){
                try{observe(Strict.GetString(buffer,first,i-first).TrimEnd('\r'));}
                catch(DecoderFallbackException ex){throw new IOException("Invalid Sunshine log encoding",ex);}
            }
            first=i+1;
            skip=false;
        }
        Verify(stream);
        long next=start+first;
        cursor=new Cursor(next,cursor.Created,Anchor(stream,next),skip);
        // Recheck the path even when the handle stayed readable across rotation.
        using var latest=Open(path);
        Verify(latest);
        return latest.Length==next && !skip;
    }
}
