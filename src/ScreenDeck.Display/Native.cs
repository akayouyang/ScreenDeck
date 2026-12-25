using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using ScreenDeck.Core;

namespace ScreenDeck.Display;

public enum DriverStatus
{
    Ready, Inaccessible, Unknown, UnknownProblem, Disabled, DriverError,
    RestartRequired, DisabledService, NotInstalled
}

public sealed class Driver : SafeHandleZeroOrMinusOneIsInvalid, IVdd
{
    const string Dll = "ScreenDeck.Native.dll";
    private Driver() : base(true) {}
    [DllImport(Dll)] static extern Driver sd_open();
    [DllImport(Dll)] static extern void sd_close(IntPtr handle);
    [DllImport(Dll)] static extern int sd_version(Driver handle);
    [DllImport(Dll)] static extern int sd_add(Driver handle);
    [DllImport(Dll)] static extern int sd_ping(Driver handle);
    [DllImport(Dll)] static extern int sd_remove(Driver handle, int index);
    [DllImport(Dll)] static extern DriverStatus sd_status();
    [DllImport(Dll)] static extern int sd_parsec_count();
    public static int Present => sd_parsec_count() is int n && n >= 0 ? n : throw new IOException("PnP query failed");
    public static DriverStatus Status => sd_status();
    public static Driver Open()
    {
        var d = sd_open();
        if (!d.IsInvalid) return d;
        d.Dispose();
        throw new IOException("Cannot open Parsec interface");
    }
    protected override bool ReleaseHandle() { sd_close(handle); return true; }
    public int Version => sd_version(this);
    public int Add() => sd_add(this);
    public void Ping()
    {
        if (sd_ping(this) == 0) throw new IOException("VDD update failed");
    }
    public void Remove(int index)
    {
        if (sd_remove(this,index) == 0) throw new IOException($"VDD remove failed for {index}");
    }
}

public sealed record MonitorPath(string Path, string Name, string Source, int X, int Y,
    uint Width, uint Height, uint Numerator, uint Denominator, uint Rotation)
{
    public bool Parsec => Path.Contains("#PSCCDD0#", StringComparison.OrdinalIgnoreCase)
                       || Name.StartsWith("Parsec", StringComparison.OrdinalIgnoreCase);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    delegate void Report(string path, string name, string source, int x, int y,
                         uint width, uint height, uint num, uint den, uint rotation);
    [DllImport("ScreenDeck.Native.dll")] static extern int sd_paths(Report report);
    public static MonitorPath[] Active()
    {
        var list = new List<MonitorPath>();
        var error = sd_paths((p,n,s,x,y,w,h,num,den,r) => list.Add(new(p,n,s,x,y,w,h,num,den,r)));
        if (error != 0) throw new System.ComponentModel.Win32Exception(error);
        return list.OrderBy(m => m.Path, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}

