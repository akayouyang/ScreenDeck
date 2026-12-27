namespace ScreenDeck.Core;

// Integer presets allow strictly less than 0.01 Hz of timing drift.
// Compare rational timings without rounding a measured rate to a preset.
public static class RefreshRate
{
    public static bool Matches(uint numerator,uint denominator,uint expected) =>
        denominator!=0 && Math.Abs((decimal)numerator-(decimal)expected*denominator)*100 < denominator;

    public static bool Matches(double measured,uint expected) =>
        measured>expected-0.01 && measured<expected+0.01;
}
