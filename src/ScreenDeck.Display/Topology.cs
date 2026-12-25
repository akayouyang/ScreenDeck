namespace ScreenDeck.Display;

public static class Topology
{
    public static bool IsExtension(MonitorPath[] baseline, MonitorPath[] current) =>
        baseline.Length > 0 && !baseline.Any(m => m.Parsec) &&
        current.Length == baseline.Length + 1 &&
        baseline.All(current.Contains) &&
        current.Count(m => m.Parsec) == 1 &&
        current.Any(m => m.Parsec && (m.X != 0 || m.Y != 0)
            && !baseline.Any(b => b.Source == m.Source));
}
