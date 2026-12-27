using System.Globalization;

namespace ScreenDeck.Core;

// Provenance matters: a configured driver slot does not imply Windows can activate it.
public sealed class ModeCatalog
{
    readonly HashSet<DisplayProfile> configured=[];
    readonly HashSet<DisplayProfile> reported=[];
    public bool WindowsListed(DisplayProfile p)=>reported.Contains(p);
    public bool Known(DisplayProfile p)=>configured.Contains(p)||reported.Contains(p);
    public bool MissingTabletMode(DisplayProfile? p)=>p!=null && p.IsTabletPreset() && !Known(p);
    public bool NeedsLandscapeCheck(DisplayProfile? profile)=>
        profile==DisplayProfile.Pad5Landscape && !configured.Contains(profile) && !reported.Contains(profile);
    public void Add(DisplayProfile mode,bool windows)
    {
        try {mode.Checked();} catch(ArgumentOutOfRangeException){return;}
        (windows?reported:configured).Add(mode);
    }
    public IEnumerable<DisplayProfile> Modes=>new[]{DisplayProfile.Pad5,DisplayProfile.Standard,
        DisplayProfile.MatchedLandscape,DisplayProfile.MatchedPortrait}
        .Concat(reported.Concat(configured).OrderByDescending(m=>m.Width*m.Height)).Distinct();
    public uint[] Rates(uint w,uint h)=>Modes.Where(m=>m.Width==w && m.Height==h)
        .Select(m=>m.Hz).Distinct().Order().ToArray();
    public string Source(DisplayProfile p)=>reported.Contains(p)?"Windows 已列出":
        NeedsLandscapeCheck(p)?"未找到匹配的横屏模式":MissingTabletMode(p)?"未检测到驱动模式":
        configured.Contains(p)?"Parsec 已配置":p==DisplayProfile.Standard || p==DisplayProfile.Pad5?"内置预设":"自定义，待系统校验";
    public static bool TryRead(string size,string rate,out DisplayProfile? profile)
    {
        profile=null;
        var parts=size.Replace('×','x').Replace('X','x').Split('x',StringSplitOptions.TrimEntries);
        static bool Number(string s,out uint value)=>uint.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out value);
        if(parts.Length!=2 || !Number(parts[0],out var width) || !Number(parts[1],out var height) || !Number(rate.Trim(),out var hz))return false;
        try {profile=new DisplayProfile(width,height,hz).Checked();return true;}
        catch(ArgumentOutOfRangeException){return false;}
    }
}
