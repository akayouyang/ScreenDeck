using Microsoft.Win32;
using ScreenDeck.Core;
using System.Runtime.InteropServices;

namespace ScreenDeck.Display;

public static class DisplayModes
{
    [StructLayout(LayoutKind.Explicit,Size=220)]
    struct DevModeW
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(168)] public uint Depth;
        [FieldOffset(172)] public uint Width;
        [FieldOffset(176)] public uint Height;
        [FieldOffset(180)] public uint Flags;
        [FieldOffset(184)] public uint Rate;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern bool EnumDisplaySettingsW(string device,uint index,ref DevModeW mode);

    public static IEnumerable<DisplayProfile> Enumerate(MonitorPath display)
    {
        if(!display.Parsec || string.IsNullOrEmpty(display.Source))yield break;
        for(uint i=0;i<4096;i++)
        {
            var mode=new DevModeW{Size=(ushort)Marshal.SizeOf<DevModeW>()};
            if(!EnumDisplaySettingsW(display.Source,i,ref mode))yield break;
            if(mode.Depth==32 && (mode.Flags&2)==0)
                yield return new(mode.Width,mode.Height,mode.Rate);
        }
    }

    // Parsec VDD exposes exactly five configurable slots, numbered 0..4.
    public static bool ValidSlot(string name)=>name is "0" or "1" or "2" or "3" or "4";

    public static void ReadSlots(ModeCatalog target)
    {
        using var vdd=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Parsec\vdd",false);
        if(vdd==null)return;
        foreach(var name in vdd.GetSubKeyNames())
        {
            if(!ValidSlot(name))continue;
            using var slot=vdd.OpenSubKey(name,false);
            if(slot?.GetValue("width") is int w && slot.GetValue("height") is int h && slot.GetValue("hz") is int f)
                target.Add(new((uint)w,(uint)h,(uint)f),false);
        }
    }
}
