using System.ComponentModel;
using ScreenDeck.Core;

namespace ScreenDeck.Display;

public sealed record ModeResult(Layout Plan,bool Applied,string Detail);

public static class LiveMode
{
    // Keep the original validated physical routes and the virtual target/source.
    public static Layout Resize(Layout current,DisplayProfile request)
    {
        request.Checked();
        var virtualScreen=current.Active.Single(p=>p.IsVdd);
        var route=virtualScreen.Route;
        if(route.Source.Mode>=current.Modes.Length || route.Target.Mode!=uint.MaxValue ||
           current.Active.Any(p=>!p.IsVdd && p.Route.Source.Adapter==route.Source.Adapter &&
                                           p.Route.Source.Id==route.Source.Id))
            throw new InvalidDataException("Expected an independent virtual route");
        var modes=current.Modes.ToArray();
        var old=current.Desktop(virtualScreen);
        int x=old.X,y=old.Y;
        foreach(var p in current.Active.Where(p=>!p.IsVdd).Select(current.Desktop))
        {
            bool vertical=old.Y<(long)p.Y+p.B && p.Y<(long)old.Y+old.B;
            bool horizontal=old.X<(long)p.X+p.A && p.X<(long)old.X+old.A;
            if(vertical && (long)old.X+old.A==p.X)x=checked(p.X-(int)request.Width);
            if(horizontal && (long)old.Y+old.B==p.Y)y=checked(p.Y-(int)request.Height);
            if(vertical && ((long)old.X+old.A==p.X || old.X==(long)p.X+p.A))
                y=Math.Clamp(y,checked(p.Y-(int)request.Height+1),checked(p.Y+(int)p.B-1));
            if(horizontal && ((long)old.Y+old.B==p.Y || old.Y==(long)p.Y+p.B))
                x=Math.Clamp(x,checked(p.X-(int)request.Width+1),checked(p.X+(int)p.A-1));
        }
        modes[route.Source.Mode]=old with {X=x,Y=y,A=request.Width,B=request.Height};
        var updated=virtualScreen with {Route=route with {Target=route.Target with {HzN=request.Hz,HzD=1}}};
        return new(current.Paths.Select(p=>p==virtualScreen?updated:p).ToArray(),modes);
    }

    // Align to the bottom of the leftmost physical screen without overlapping any panel.
    public static Layout AlignTablet(Layout layout,DisplayProfile profile,DockStore? store=null)
    {
        var physical=layout.Active.Where(p=>!p.IsVdd).ToArray();
        if(store!=null && physical.Length==1 && profile.IsTabletPreset()){
            try{
                var p=physical[0];
                if(store.Load(p.Path,profile) is {} dock){
                    var host=layout.Desktop(p);
                    var (x,y)=dock.Desktop(host.A,host.B,profile);
                    var output=layout.Active.Single(v=>v.IsVdd);
                    var copy=layout.Modes.ToArray();
                    copy[output.Route.Source.Mode]=layout.Desktop(output) with {
                        X=checked(host.X+x),Y=checked(host.Y+y)};
                    return layout with {Modes=copy};
                }
            }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or OverflowException){
                Console.WriteLine("PLACEMENT fallback "+ex.GetType().Name);
            }
        }
        if(!profile.IsHd && profile!=DisplayProfile.Seamless)return layout;
        var panel=layout.Active.Where(p=>!p.IsVdd).Select(layout.Desktop).MinBy(m=>m.X);
        var screen=layout.Active.Single(p=>p.IsVdd);
        var modes=layout.Modes.ToArray();
        var mode=layout.Desktop(screen);
        modes[screen.Route.Source.Mode]=mode with {
            X=checked(panel.X-(int)mode.A),Y=checked(panel.Y+(int)panel.B-(int)mode.B)};
        return layout with {Modes=modes};
    }

    public static async Task<ModeResult> Change(Layout baseline,Layout current,DisplayProfile request,
        IDisplaySystem api,Func<Layout> read,Func<bool> owns,Func<Layout,Task> confirm,bool alignTablet=false,DockStore? store=null)
    {
        void Guard(bool requireCurrent)
        {
            if(!owns())throw new InvalidOperationException("Session ownership lost");
            var actual=read();
            var target=current.Active.Single(p=>p.IsVdd);
            if(!LayoutPlanner.Matches(baseline,Extension.WithoutVdd(actual)) ||
               actual.Active.Count(p=>p.IsVdd)!=1 ||
               actual.Paths.Where(p=>p.IsVdd).Any(p=>!p.Path.Equals(target.Path,StringComparison.OrdinalIgnoreCase)) ||
               (requireCurrent && !Extension.Verified(baseline,current,actual)))
                throw new InvalidOperationException("Unexpected desktop change");
        }
        Guard(true);
        var next=Resize(current,request);
        if(alignTablet)next=AlignTablet(next,request,store);
        try { api.Validate(next); }
        catch(Win32Exception ex)
        {
            Guard(true);
            return new(current,false,$"Windows rejected the mode ({ex.NativeErrorCode})");
        }
        Guard(true);
        try
        {
            api.Apply(next);
            await confirm(next);
            return new(next,true,"OK");
        }
        catch(Exception ex) when(ex is Win32Exception or TimeoutException or IOException)
        {
            Guard(false);
            if(!Extension.Verified(baseline,current,read())) {
                api.Validate(current);
                Guard(false);
                api.Apply(current);
            }
            await confirm(current);
            return new(current,false,"Previous mode restored: "+ex.Message);
        }
    }
}
