using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScreenDeck.Core;

public enum DockEdge { Left,Right,Top,Bottom }
public enum EdgeAnchor { Start,Center,End }

public sealed record DockProfile(
    [property:JsonRequired] DockEdge Edge,
    [property:JsonRequired] EdgeAnchor Anchor,
    [property:JsonRequired] int OffsetMm,
    [property:JsonRequired] int WidthMm,
    [property:JsonRequired] int HeightMm)
{
    public static DockProfile Default => new(DockEdge.Left,EdgeAnchor.End,0,600,340);
    [JsonIgnore] public bool Vertical => Edge is DockEdge.Left or DockEdge.Right;
    public DockProfile Check()
    {
        if(!Enum.IsDefined(Edge) || !Enum.IsDefined(Anchor) || OffsetMm is < -2000 or > 2000 ||
           WidthMm is < 100 or > 3000 || HeightMm is < 100 or > 3000)
            throw new InvalidDataException("布局参数超出范围。");
        return this;
    }
    public static double Align(double delta,EdgeAnchor anchor)=>anchor switch {
        EdgeAnchor.Start=>0,EdgeAnchor.Center=>delta/2,EdgeAnchor.End=>delta,
        _=>throw new InvalidDataException("未知对齐方式。")};

    // Physical and desktop coordinates share an anchor, but have different units.
    public (double X,double Y) Place(double w,double h,double tw,double th)
    {
        Check();
        double along=Vertical?Align(h-th,Anchor)+OffsetMm*h/HeightMm:
                              Align(w-tw,Anchor)+OffsetMm*w/WidthMm;
        return Edge switch {
            DockEdge.Left=>(-tw,along), DockEdge.Right=>(w,along),
            DockEdge.Top=>(along,-th), _=>(along,h)};
    }

    public (int X,int Y) Desktop(uint width,uint height,DisplayProfile mode)
    {
        mode.Checked();
        var (x,y)=Place(width,height,mode.Width,mode.Height);
        int px=checked((int)Math.Round(x)),py=checked((int)Math.Round(y));
        if(width==0 || height==0 || (Vertical ? py>=height || (long)py+mode.Height<=0
                                            : px>=width || (long)px+mode.Width<=0))
            throw new InvalidDataException("两屏须有公共边。");
        return (px,py);
    }

    // Editor geometry must work both on the desk and in Windows. Keep Desktop
    // independent so existing sessions retain their original placement rules.
    public (int X,int Y,double ContactMm,int ContactPixels) PreviewDesktop(uint width,uint height,DisplayProfile mode)
    {
        static double Overlap(double start,double length,double limit) =>
            Math.Max(0,Math.Min(limit,start+length)-Math.Max(0,start));

        var (px,py)=Desktop(width,height,mode);
        var (tw,th)=VivoSize(mode);
        var (x,y)=Place(WidthMm,HeightMm,tw,th);
        double contact=Vertical?Overlap(y,th,HeightMm):Overlap(x,tw,WidthMm);
        if(contact<=0)throw new InvalidDataException("实体屏边缘没有交集，请减小偏移。");
        // Use rounded desktop coordinates, not a scaled physical length.
        int pixels=(int)(Vertical?Overlap(py,mode.Height,height):Overlap(px,mode.Width,width));
        return (px,py,contact,pixels);
    }

    public static (double W,double H) VivoSize(DisplayProfile mode)
    {
        const double diagonal=12.95*25.4;
        double unit=diagonal/Math.Sqrt(13);
        return mode.Width<mode.Height?(2*unit,3*unit):(3*unit,2*unit);
    }

    // Derive the nearest anchor and signed mm offset from a Windows drag.
    public DockProfile Capture(uint width,uint height,DisplayProfile tablet,int x,int y)
    {
        Check();
        tablet.Checked();
        if(width==0 || height==0)throw new InvalidDataException("主屏尺寸无效。");
        DockEdge edge;
        if((long)x+tablet.Width==0)edge=DockEdge.Left;
        else if(x==width)edge=DockEdge.Right;
        else if((long)y+tablet.Height==0)edge=DockEdge.Top;
        else if(y==height)edge=DockEdge.Bottom;
        else throw new InvalidDataException("请先将虚拟屏贴靠至主屏的一条边。");
        var v=edge is DockEdge.Left or DockEdge.Right;
        double span=v?height:width,extent=v?tablet.Height:tablet.Width;
        double start=v?y:x;
        if(start>=span || start+extent<=0)throw new InvalidDataException("两屏须有公共边。");
        var anchor=Enum.GetValues<EdgeAnchor>().MinBy(a=>Math.Abs(start-Align(span-extent,a)));
        var result=(this with {Edge=edge,Anchor=anchor,
            OffsetMm=(int)Math.Round((start-Align(span-extent,anchor))*(v?HeightMm:WidthMm)/span)}).Check();
        result.Desktop(width,height,tablet);
        return result;
    }

    // A drop refers to the tablet center, in mm relative to the panel origin.
    public DockProfile Snap(double x,double y,DisplayProfile mode)
    {
        var (tw,th)=VivoSize(mode);
        double dx=x-WidthMm/2d,dy=y-HeightMm/2d;
        var edge=Math.Abs(dx)/(WidthMm+tw)>=Math.Abs(dy)/(HeightMm+th)?
            (dx<0?DockEdge.Left:DockEdge.Right):(dy<0?DockEdge.Top:DockEdge.Bottom);
        bool vertical=edge is DockEdge.Left or DockEdge.Right;
        double a=vertical?HeightMm:WidthMm,b=vertical?th:tw;
        double start=Math.Clamp((vertical?y:x)-b/2,1-b,a-1);
        var anchor=Enum.GetValues<EdgeAnchor>().MinBy(k=>Math.Abs(start-Align(a-b,k)));
        double diff=start-Align(a-b,anchor);
        return this with {Edge=edge,Anchor=anchor,OffsetMm=Math.Abs(diff)<=5?0:(int)Math.Round(diff)};
    }
}

public sealed class DockStore(string root)
{
    sealed record Data(int Version,DockProfile Profile);
    string FileFor(string path,DisplayProfile mode)
    {
        if(string.IsNullOrWhiteSpace(path) || !mode.IsTabletPreset())throw new InvalidDataException("无法识别屏幕或预设。");
        var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
        return Path.Combine(root,"placement",hash+"-"+mode+".json");
    }

    public DockProfile? Load(string path,DisplayProfile mode)=>Read(FileFor(path,mode));
    public DockProfile? Previous(string path,DisplayProfile mode)=>Read(FileFor(path,mode)+".bak");

    // Keep unknown schemas intact, even through the explicit repair path.
    internal static void CheckPositionFields(JsonElement profile)
    {
        if(profile.ValueKind!=JsonValueKind.Object)return;
        HashSet<string> seen=[];
        foreach(var field in profile.EnumerateObject()){
            if(!seen.Add(field.Name) || field.Name is not ("Edge" or "Anchor" or "OffsetMm" or "WidthMm" or "HeightMm"))
                throw new InvalidDataException("位置字段重复或版本不兼容，原文件已保留。");
        }
    }
    static void CheckSchema(JsonElement root)
    {
        if(root.ValueKind!=JsonValueKind.Object)return;
        HashSet<string> seen=[];
        foreach(var field in root.EnumerateObject()){
            if(!seen.Add(field.Name) || field.Name is not ("Version" or "Profile"))
                throw new InvalidDataException("布局字段重复或版本不兼容，原文件已保留。");
            if(field.Name=="Profile")CheckPositionFields(field.Value);
            if(field.Name=="Version" && (field.Value.ValueKind!=JsonValueKind.Number ||
                !field.Value.TryGetInt32(out int version) || version!=1))
                throw new InvalidDataException("未知版本，仅允许预览，未改动文件。");
        }
    }

    static DockProfile? Read(string file)
    {
        if(!File.Exists(file))return null;
        try{
            using var source=File.OpenRead(file);
            if(source.Length>8192)throw new InvalidDataException("布局档案过大。");
            using var document=JsonDocument.Parse(source);
            CheckSchema(document.RootElement);
            var data=document.RootElement.Deserialize<Data>();
            if(data is not {Version:1,Profile:not null})throw new InvalidDataException("不支持此布局版本，原文件已保留。");
            return data.Profile.Check();
        }catch(JsonException ex){throw new InvalidDataException("布局档案损坏，原文件已保留。",ex);}
    }

    // Explicit repair preserves the unreadable file separately and keeps the backup.
    public void Repair(string path,DisplayProfile mode,DockProfile expected)
    {
        var file=FileFor(path,mode);
        if(Previous(path,mode)!=expected)throw new IOException("备份已变化，请重新预览。");
        try{
            Load(path,mode);
        }catch(InvalidDataException){
            if(new FileInfo(file).Length>8192)throw new InvalidDataException("文件过大，请手动核对。");
            // Never replace a newer-format profile from an older app.
            try{
                using var document=JsonDocument.Parse(File.ReadAllBytes(file));
                CheckSchema(document.RootElement);
            }catch(JsonException){ /* malformed JSON is eligible for explicit repair */ }
            Write(file,expected,file+".invalid-"+Guid.NewGuid().ToString("N"));
            return;
        }
        throw new IOException("当前档案已变化，请重新加载。");
    }

    public void Save(string path,DisplayProfile mode,DockProfile profile)
    {
        var file=FileFor(path,mode);
        Write(file,profile,Load(path,mode)==null?null:file+".bak");
    }

    static void Write(string file,DockProfile profile,string? backup)
    {
        var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        try{
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                JsonSerializer.Serialize(output,new Data(1,profile.Check()));
                output.Flush(true);
            }
            if(backup==null)File.Move(temp,file);
            else File.Replace(temp,file,backup);
        }finally{File.Delete(temp);}
    }
}
