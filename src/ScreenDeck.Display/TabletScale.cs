using System.Runtime.InteropServices;
using ScreenDeck.Core;

namespace ScreenDeck.Display;

// Windows exposes relative scale steps through CCD. These two requests are
// undocumented. Check both support and effective DPI on the actual VDD.
public static class TabletScale
{
    [StructLayout(LayoutKind.Sequential)]
    struct Query { public int Kind,Size; public Adapter Adapter; public uint Id; public int Min,Current,Max; }
    [StructLayout(LayoutKind.Sequential)]
    struct Change { public int Kind,Size; public Adapter Adapter; public uint Id; public int Value; }
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref Query query);
    [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(ref Change change);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(long point,int flag);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int type,out uint x,out uint y);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);

    public static int? EffectivePercent(MonitorPath screen)
    {
        try{
            var dpi=Dpi(checked(screen.X+(int)screen.Width/2),checked(screen.Y+(int)screen.Height/2));
            return dpi==0?null:(int)Math.Round(dpi*100d/96);
        }catch(Exception ex) when(ex is IOException or EntryPointNotFoundException or DllNotFoundException or OverflowException){
            return null;
        }
    }

    static uint Dpi(int x,int y)
    {
        var old=SetThreadDpiAwarenessContext((IntPtr)(-4));
        if(old==0)throw new IOException("DPI context unavailable");
        try{
            var monitor=MonitorFromPoint((long)y<<32 | (uint)x,0);
            if(monitor==0 || GetDpiForMonitor(monitor,0,out uint a,out uint b)!=0 || a!=b)
                throw new IOException("Cannot read tablet DPI");
            return a;
        }finally{SetThreadDpiAwarenessContext(old);}
    }

    public static int RelativeStep(DisplayProfile preset,int min,int max)
    {
        int step=preset==DisplayProfile.Seamless?1:preset.IsHd?4:throw new IOException("Not a scaled preset");
        if(min>0 || min< -10 || max<0 || max>11 || min+step>max)
            throw new IOException("Windows 不支持此预设的缩放比例。");
        return min+step;
    }

    public static async Task Ensure(Layout layout,DisplayProfile preset,Func<bool> verified)
    {
        var panel=layout.Active.Single(p=>p.IsVdd);
        var s=panel.Route.Source;
        var m=layout.Desktop(panel);
        if(m.A!=preset.Width || m.B!=preset.Height || !preset.IsHd && preset!=DisplayProfile.Seamless ||
           layout.Active.Any(o=>!o.IsVdd && o.Route.Source.Adapter==s.Adapter && o.Route.Source.Id==s.Id))
            throw new IOException("Expected independent tablet display");
        uint Read()=>Dpi(checked(m.X+(int)m.A/2),checked(m.Y+(int)m.B/2));
        (int,int) Range(){
            Query q=new(){Kind=-3,Size=Marshal.SizeOf<Query>(),Adapter=s.Adapter,Id=s.Id};
            int err=DisplayConfigGetDeviceInfo(ref q);
            if(err!=0)throw new IOException($"Tablet scale query failed ({err})");
            return (q.Min,q.Max);
        }
        void Write(int step){
            Change c=new(){Kind=-4,Size=Marshal.SizeOf<Change>(),Adapter=s.Adapter,Id=s.Id,Value=step};
            int err=DisplayConfigSetDeviceInfo(ref c);
            if(err!=0)throw new IOException($"Tablet scale change failed ({err})");
        }
        await VerifyScale(preset,verified,Read,Range,Write,()=>Task.Delay(100));
        Console.WriteLine($"SCALE verified {preset} dpi={Read()} x={m.X} y={m.Y}");
    }

    public static async Task VerifyScale(DisplayProfile preset,Func<bool> verified,Func<uint> read,
        Func<(int Min,int Max)> range,Action<int> write,Func<Task> wait)
    {
        void Guard(){
            if(!verified())throw new IOException("Tablet session changed");
        }
        uint target=preset.IsHd?192u:preset==DisplayProfile.Seamless?120u:throw new IOException("Not a scaled preset");
        bool attempted=false;
        int matches=0;
        // Check two samples before writing. Windows may clamp effective DPI
        // without changing the stored HD preference when a smaller mode appears.
        for(int i=0;i<14;i++){
            Guard();
            if(read()==target){
                if(++matches>=2)return;
            }else{
                matches=0;
                if(i>=1 && !attempted){
                    var limits=range();
                    int step=RelativeStep(preset,limits.Min,limits.Max);
                    Guard();
                    write(step);
                    attempted=true;
                }
            }
            await wait();
        }
        throw new IOException("虚拟屏缩放未生效。");
    }
}
