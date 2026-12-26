using ScreenDeck.Core;

namespace ScreenDeck.Display;

// Add just one independent source. The original active paths retain mode timings,
// positions and priority. A panel that was inactive before hotplug stays inactive.
public static class Extension
{
    public static Layout WithoutVdd(Layout layout) =>
        layout with { Paths=layout.Paths.Where(p=>!p.IsVdd).ToArray() };

    public static IEnumerable<Layout> Candidates(Layout saved, Layout live,
        DisplayProfile? request=null, uint rotation=1)
    {
        var profile=(request ?? DisplayProfile.Standard).Checked();
        if (rotation is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(rotation));
        var inventory=WithoutVdd(live);
        var original = LayoutPlanner.Restore(saved,inventory);
        var virtualPaths = live.Paths.Where(p=>p.IsVdd).ToArray();
        if (virtualPaths.Select(p=>p.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=1)
            throw new IOException("Expected exactly one connected Parsec target");
        var rightmost = original.Active.Select(original.Desktop)
            .MaxBy(m=>checked(m.X+(int)m.A));
        int x = checked(rightmost.X+(int)rightmost.A);
        bool Occupied(Source s) => original.Paths.Any(o=>o.Route.Source.Adapter==s.Adapter && o.Route.Source.Id==s.Id);
        foreach (var p in virtualPaths.OrderBy(o=>Occupied(o.Route.Source)).ThenByDescending(p=>p.Active))
        {
            var s = p.Route.Source;
            var physical=original;
            if (Occupied(s))
            {
                // Some drivers report only the cloned source for an indirect display.
                // Reserve that endpoint and remap the physical group as a unit.
                var options=inventory with { Paths=inventory.Paths.Where(o=>
                    o.Route.Source.Adapter!=s.Adapter || o.Route.Source.Id!=s.Id).ToArray() };
                if (!LayoutPlanner.SameInventory(saved,options)) continue;
                try { physical=LayoutPlanner.Restore(saved,options); }
                catch (IOException) { continue; }
            }
            s = s with { Mode=(uint)physical.Modes.Length, Status=0 };
            // No target signal supplied for the VDD. Windows derives it from the
            // requested source mode + refresh rate. No SDC_ALLOW_CHANGES.
            var t = p.Route.Target with { Mode=uint.MaxValue, Rotation=rotation, Scaling=1,
                HzN=profile.Hz, HzD=1, Scan=1, Status=0 };
            yield return new([..physical.Paths,p with { Route=new(s,t,1u | (p.Route.Flags & 8u)) }],
                [..physical.Modes,Mode.Desktop(s,profile.Width,profile.Height,x,rightmost.Y)]);
        }
    }

    // Accept a drag only after initial activation. Keep the validated route and
    // timings in the plan, never copy volatile CCD indices out of the live view.
    public static bool TryFollowMove(Layout baseline,Layout plan,Layout live,out Layout next)
    {
        next=plan;
        if(Verified(baseline,plan,live))return true;
        var candidates=live.Active.Where(p=>p.IsVdd).ToArray();
        if(candidates.Length!=1)return false;
        var v=candidates[0];
        var original=plan.Active.Single(p=>p.IsVdd);
        var src=original.Route.Source;
        var actual=v.Route.Source;
        if(actual.Mode>=live.Modes.Length || actual.Adapter!=src.Adapter || actual.Id!=src.Id ||
           v.Route.Target.Adapter!=original.Route.Target.Adapter || v.Route.Target.Id!=original.Route.Target.Id ||
           v.Route.Target.Available==0)return false;
        var pos=live.Desktop(v);
        if(pos.Kind!=1 || pos.Adapter!=actual.Adapter || pos.Id!=actual.Id || (pos.X==0 && pos.Y==0))return false;
        var modes=plan.Modes.ToArray();
        modes[src.Mode]=plan.Desktop(original) with {X=pos.X,Y=pos.Y};
        var moved=plan with {Modes=modes};
        if(!Verified(baseline,moved,live))return false;
        foreach(var p in baseline.Active.Select(baseline.Desktop))
            if(pos.X<(long)p.X+p.A && p.X<(long)pos.X+pos.A &&
               pos.Y<(long)p.Y+p.B && p.Y<(long)pos.Y+pos.B)return false;
        next=moved;
        return true;
    }

    public static bool Verified(Layout baseline, Layout plan, Layout live)
    {
        if (!LayoutPlanner.Matches(baseline,WithoutVdd(live))) return false;
        var vdd=live.Active.Where(p=>p.IsVdd).ToArray();
        if (vdd.Length!=1 || live.Paths.Where(p=>p.IsVdd).Any(p=>p.Path!=vdd[0].Path)) return false;
        var v=vdd[0];
        var expected=plan.Active.Single(p=>p.IsVdd);
        var t=v.Route.Target;
        if (!v.Path.Equals(expected.Path,StringComparison.OrdinalIgnoreCase) ||
            live.Active.Any(p=>!p.IsVdd && p.Route.Source.Adapter==v.Route.Source.Adapter &&
                p.Route.Source.Id==v.Route.Source.Id) || v.Route.Source.Mode>=live.Modes.Length)
            return false;
        var m=live.Desktop(v);
        var goal=plan.Desktop(expected);
        return (m.X,m.Y,m.A,m.B)==(goal.X,goal.Y,goal.A,goal.B) && t.Rotation==expected.Route.Target.Rotation &&
            t.HzD!=0 && Math.Abs((double)t.HzN/t.HzD-expected.Route.Target.HzN)<0.01;
    }
}
