namespace ScreenDeck.Core;

public enum SizeGoal { Span,Reading }
public sealed record SizeEstimate(DisplayProfile Mode,double PixelRatio,double? LogicalRatio,
    int? Scale,bool WindowsListed)
{
    public double? WidthRatio {get;init;}
    public double? HeightRatio {get;init;}
    public double Error(SizeGoal goal)
    {
        if(goal==SizeGoal.Reading && !LogicalRatio.HasValue)return double.PositiveInfinity;
        double factor=goal==SizeGoal.Span?1:LogicalRatio.GetValueOrDefault()/PixelRatio;
        return Math.Max(Math.Abs((WidthRatio??PixelRatio)*factor-1),
                        Math.Abs((HeightRatio??PixelRatio)*factor-1));
    }
}

public static class ModeAdvisor
{
    public static SizeEstimate Estimate(uint width,uint height,int? hostPercent,DockProfile panel,
        DisplayProfile tablet,bool windows=false)
    {
        panel.Check();
        tablet.Checked();
        if(width==0 || height==0)throw new ArgumentOutOfRangeException(nameof(width));
        var (tw,th)=DockProfile.VivoSize(tablet);
        double x=tw*width/(panel.WidthMm*(double)tablet.Width);
        double y=th*height/(panel.HeightMm*(double)tablet.Height);
        // A ratio of 1 means a fixed-size raster spans the same physical distance.
        double ratio=Math.Sqrt(x*y);
        int? scale=tablet.IsHd?200:tablet==DisplayProfile.Seamless?125:null;
        return new(tablet,ratio,hostPercent>0 && scale.HasValue?ratio*scale.Value/hostPercent.Value:null,scale,windows){WidthRatio=x,HeightRatio=y};
    }

    public static SizeEstimate? Best(SizeGoal goal,uint width,uint height,int? hostPercent,DockProfile panel,
        bool portrait,ModeCatalog catalog)
    {
        return catalog.Modes.Where(p=>p.IsTabletPreset() && (p.Width<p.Height)==portrait && catalog.Known(p))
            .Select(p=>Estimate(width,height,hostPercent,panel,p,catalog.WindowsListed(p)))
            .Where(r=>goal==SizeGoal.Span || r.LogicalRatio.HasValue)
            .Where(r=>goal!=SizeGoal.Span || r.Scale==hostPercent && hostPercent.HasValue)
            .Where(r=>r.Error(goal)<=.05)
            .OrderBy(r=>goal==SizeGoal.Reading?-(double)r.Mode.Width:r.Error(goal))
            .ThenByDescending(r=>r.WindowsListed)
            .ThenBy(r=>r.Error(goal)).FirstOrDefault();
    }
}
