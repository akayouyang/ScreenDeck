namespace ScreenDeck.Display;

public static class LayoutPlanner
{
    static bool SameId(string a,string b) => string.Equals(a,b,StringComparison.OrdinalIgnoreCase);

    public static void CheckBaseline(Layout layout)
    {
        var active = layout.Active;
        if (layout.Paths.Any(p=>p.IsVdd) || active.Length == 0 ||
            active.DistinctBy(p=>p.Path,StringComparer.OrdinalIgnoreCase).Count() != active.Length)
            throw new InvalidDataException("Expected unique physical baseline without Parsec");
        var origins = new HashSet<(Adapter,uint)>();
        foreach (var p in active)
        {
            var s = p.Route.Source;
            var t = p.Route.Target;
            if (string.IsNullOrWhiteSpace(p.Path) || s.Mode >= layout.Modes.Length ||
                t.Mode >= layout.Modes.Length || t.Available == 0)
                throw new InvalidDataException("Incomplete CCD path");
            var m = layout.Desktop(p);
            var signal = layout.Modes[t.Mode];
            if (m.Kind != 1 || m.Adapter != s.Adapter || m.Id != s.Id || m.A == 0 || m.B == 0 ||
                signal.Kind != 2 || signal.Adapter != t.Adapter || signal.Id != t.Id)
                throw new InvalidDataException("Invalid mode reference");
            if (m.X == 0 && m.Y == 0) origins.Add((s.Adapter,s.Id));
        }
        if (origins.Count != 1) throw new InvalidDataException("Ambiguous primary");
    }

    public static bool SameInventory(Layout saved, Layout live) =>
        saved.Connected.SequenceEqual(live.Connected);

    // Compare visible geometry, clone groups and timing without depending on volatile GDI names.
    public static bool Matches(Layout saved, Layout live)
    {
        if (!SameInventory(saved,live) || live.Active.Length != saved.Active.Length) return false;
        foreach (var p in saved.Active)
        {
            var found = live.Active.Where(o=>SameId(p.Path,o.Path)).ToArray();
            if (found.Length != 1 || p.Route.Source.Mode >= saved.Modes.Length) return false;
            var q = found[0];
            if (q.Route.Source.Mode >= live.Modes.Length) return false;
            var a = saved.Desktop(p);
            var b = live.Desktop(q);
            var t = p.Route.Target;
            var u = q.Route.Target;
            if (a.Kind!=1 || b.Kind!=1 || u.Available==0) return false;
            if ((a.A,a.B,a.C,a.X,a.Y,t.Rotation,t.Scaling,t.Scan) !=
                (b.A,b.B,b.C,b.X,b.Y,u.Rotation,u.Scaling,u.Scan) ||
                (ulong)t.HzN*u.HzD != (ulong)u.HzN*t.HzD || (t.HzD==0) != (u.HzD==0))
                return false;
            if (!Group(saved,p).SequenceEqual(Group(live,q))) return false;
        }
        return true;
    }

    static IEnumerable<string> Group(Layout layout,Output p) => layout.Active
        .Where(o=>o.Route.Source.Adapter==p.Route.Source.Adapter && o.Route.Source.Id==p.Route.Source.Id)
        .Select(o=>o.Path.ToUpperInvariant()).Order(StringComparer.Ordinal);

    // Bind only against connected targets. Keep the original source id within this adapter
    // where possible, otherwise relocate the entire clone group to a common available source.
    public static Layout Restore(Layout saved, Layout live)
    {
        CheckBaseline(saved);
        if (!SameInventory(saved,live)) throw new IOException("Physical inventory changed; refusing replay");
        var routes = new List<Output>();
        var modes = new List<Mode>();
        var assigned = new Dictionary<(Adapter,uint),Source>();
        foreach (var p in saved.Active)
        {
            var old = p.Route.Source;
            var key = (old.Adapter,old.Id);
            if (!assigned.TryGetValue(key,out var source))
            {
                var group = Group(saved,p).ToArray();
                var candidates = live.Paths.Select(o=>o.Route.Source)
                    .Where(s=>!assigned.Values.Any(a=>a.Id==s.Id && a.Adapter==s.Adapter))
                    .Where(s=>group.All(id=>live.Paths.Any(o=>SameId(id,o.Path) &&
                        o.Route.Source.Id==s.Id && o.Route.Source.Adapter==s.Adapter)))
                    .OrderByDescending(s=>s.Adapter==old.Adapter && s.Id==old.Id).ToArray();
                if (candidates.Length==0) throw new IOException("No compatible source for saved monitor group");
                source = candidates[0] with { Mode=(uint)modes.Count, Status=0 };
                modes.Add(saved.Desktop(p) with { Adapter=source.Adapter, Id=source.Id });
                assigned.Add(key,source);
            }
            var match = live.Paths.Single(o=>SameId(o.Path,p.Path) &&
                o.Route.Source.Id==source.Id && o.Route.Source.Adapter==source.Adapter);
            var t = p.Route.Target with { Adapter=match.Route.Target.Adapter, Id=match.Route.Target.Id,
                Status=0, Mode=(uint)modes.Count };
            modes.Add(saved.Modes[p.Route.Target.Mode] with { Adapter=t.Adapter, Id=t.Id });
            routes.Add(p with { Route=new(source,t,1u | (match.Route.Flags & 8u)) });
        }
        return new(routes.ToArray(),modes.ToArray());
    }
}


