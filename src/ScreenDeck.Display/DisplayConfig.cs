using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace ScreenDeck.Display;

// CCD ABI. Virtual mode indices are unpacked at the interop boundary.
// LUID is two 32-bit words, including in x64 processes.
[StructLayout(LayoutKind.Sequential)]
public record struct Adapter(uint Low, int High);

[StructLayout(LayoutKind.Sequential)]
public record struct Source(Adapter Adapter, uint Id, uint Mode, uint Status);

[StructLayout(LayoutKind.Sequential)]
public record struct Target(Adapter Adapter, uint Id, uint Mode, uint Technology,
    uint Rotation, uint Scaling, uint HzN, uint HzD, uint Scan, int Available, uint Status);

[StructLayout(LayoutKind.Sequential)]
public record struct Route(Source Source, Target Target, uint Flags);

// DISPLAYCONFIG_MODE_INFO has a 48-byte union. Preserve every word, including signal timing.
[StructLayout(LayoutKind.Sequential)]
public record struct Mode(uint Kind, uint Id, Adapter Adapter, uint A, uint B, uint C,
    int X, int Y, uint F, uint G, uint H, uint I, uint J, uint K, uint L)
{
    public static Mode Desktop(Source s, uint width, uint height, int x, int y) =>
        new(1,s.Id,s.Adapter,width,height,4,x,y,0,0,0,0,0,0,0); // 32 bpp
}

public sealed record Output(string Path, string Label, Route Route)
{
    public bool IsVdd => Path.Contains("#PSCCDD0#", StringComparison.OrdinalIgnoreCase);
    public bool Active => (Route.Flags & 1) != 0;
}

public sealed record Layout(Output[] Paths, Mode[] Modes)
{
    [JsonIgnore] public Output[] Active => Paths.Where(p => p.Active).ToArray();
    [JsonIgnore] public string[] Connected => Paths.Select(p => p.Path.ToUpperInvariant())
        .Distinct().Order(StringComparer.Ordinal).ToArray();
    public Mode Desktop(Output output) => Modes[output.Route.Source.Mode];
    public string Describe(Output p)
    {
        if (!p.Active) return $"{p.Label} inactive";
        var m = Desktop(p);
        var t = p.Route.Target;
        return $"{p.Label} source={p.Route.Source.Id} {m.A}x{m.B} ({m.X},{m.Y}) {t.HzN}/{t.HzD} Hz rot={t.Rotation}";
    }
}

public interface IDisplaySystem
{
    Layout Read();
    void Validate(Layout plan);
    void Apply(Layout plan);
}

public sealed class DisplayConfig : IDisplaySystem
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct TargetName
    {
        public uint Type, Size;
        public Adapter Adapter;
        public uint Id, Flags, Technology;
        public ushort Manufacturer, Product;
        public uint Connector;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Label;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Path;
    }

    [DllImport("user32")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32")] static extern int QueryDisplayConfig(uint flags, ref uint n,
        [Out] Route[] paths, ref uint m, [Out] Mode[] modes, nint topology);
    [DllImport("user32")] static extern int DisplayConfigGetDeviceInfo(ref TargetName name);
    [DllImport("user32")] static extern int SetDisplayConfig(uint n, [In] Route[] paths,
        uint m, [In] Mode[] modes, uint flags);

    public DisplayConfig()
    {
        if (Marshal.SizeOf<Route>() != 72 || Marshal.SizeOf<Mode>() != 64 ||
            Marshal.SizeOf<TargetName>() != 420) throw new PlatformNotSupportedException("CCD ABI mismatch");
    }

    static void Check(int code)
    {
        if (code != 0) throw new Win32Exception(code);
    }

    public Layout Read() => Query(1);
    public Layout VirtualInventory() => Query(1 | 0x10);
    public static Route Decode(Route path)
    {
        if ((path.Flags & 8)==0) return path;
        static uint Index(uint packed) => (packed >> 16) == 0xffff ? uint.MaxValue : packed >> 16;
        return new(path.Source with { Mode=Index(path.Source.Mode) },
            path.Target with { Mode=Index(path.Target.Mode) },path.Flags);
    }

    public static Route Encode(Route path)
    {
        if ((path.Flags & 8)==0) return path;
        // Use explicit mode indices, no clone group or desktop image hint.
        static uint Packed(uint index) => index == uint.MaxValue ? uint.MaxValue :
            index < 0xffff ? (index << 16) | 0xffffu : throw new InvalidDataException("Mode index overflow");
        return new(path.Source with { Mode=Packed(path.Source.Mode) },
            path.Target with { Mode=Packed(path.Target.Mode) },path.Flags);
    }
    static Layout Query(uint AllPaths)
    {
        for (int retry = 0; retry < 6; retry++)
        {
            Check(GetDisplayConfigBufferSizes(AllPaths, out var n, out var m));
            var paths = new Route[n];
            var modes = new Mode[m];
            int code = QueryDisplayConfig(AllPaths, ref n, paths, ref m, modes, 0);
            if (code == 122) continue;
            Check(code);
            var result = new List<Output>();
            var names = new Dictionary<(Adapter,uint),TargetName>();
            foreach (var route in paths.Take((int)n))
            {
                var t = route.Target;
                if (t.Available == 0 && (route.Flags & 1) == 0) continue;
                if (!names.TryGetValue((t.Adapter,t.Id), out var name))
                {
                    name = new TargetName { Type=2, Size=420, Adapter=t.Adapter, Id=t.Id };
                    Check(DisplayConfigGetDeviceInfo(ref name));
                    if (string.IsNullOrWhiteSpace(name.Path))
                        throw new InvalidDataException($"Unnamed target {t.Adapter.Low}:{t.Id} flags={route.Flags} inventory={AllPaths}");
                    names[(t.Adapter,t.Id)] = name;
                }
                result.Add(new(name.Path,name.Label,(AllPaths & 0x10)!=0 ? Decode(route) : route));
            }
            return new(result.ToArray(), modes[..(int)m]);
        }
        throw new IOException("Display inventory changing");
    }

    static void Submit(Layout plan, bool apply)
    {
        const uint Supplied = 0x20, ValidateOnly = 0x40, ApplyNow = 0x80;
        var paths = plan.Paths.Select(p => Encode(p.Route)).ToArray();
        uint virtualAware=paths.Any(p=>(p.Flags & 8)!=0) ? 0x8000u : 0u;
        if (paths.Length == 0 || paths.Length != plan.Active.Length)
            throw new InvalidDataException("Expected active paths only");
        Check(SetDisplayConfig((uint)paths.Length,paths,(uint)plan.Modes.Length,plan.Modes,
            Supplied | virtualAware | (apply ? ApplyNow : ValidateOnly)));
    }

    public void Validate(Layout plan) => Submit(plan,false);
    public void Apply(Layout plan)
    {
        Validate(plan);
        Submit(plan,true);
    }
}



