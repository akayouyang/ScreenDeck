using ScreenDeck.Core;
using Xunit;

namespace ScreenDeck.Tests;

public class HandoffTests
{
    [Theory]
    [InlineData(143.999, HealthCode.Running)]
    [InlineData(143.98, HealthCode.Mismatch)]
    [InlineData(144.02, HealthCode.Mismatch)]
    public void DiagnosisChecksMeasuredRateEvenWhenRoundedModeMatches(double rate, HealthCode expected)
    {
        var mode = DisplayProfile.Seamless;
        var check = new ConnectionCheck(true, true, 1, true, true, true, true, true, mode, mode, 125)
            { MeasuredHz = rate };
        Assert.Equal(expected, check.Code());
        Assert.Equal(HealthCode.DpiUnknown, (check with { Scale = null, MeasuredHz = 144 }).Code());
    }

    [Fact]
    public void EqualAreaDoesNotHideAxisDistortion()
    {
        var estimate = new SizeEstimate(DisplayProfile.Seamless, 1, 1, 125, true)
            { WidthRatio = 1.25, HeightRatio = .8 };
        Assert.Equal(.25, estimate.Error(SizeGoal.Span), 6);
        Assert.Equal(.25, estimate.Error(SizeGoal.Reading), 6);
    }

    [Fact]
    public void LongSessionKeepsFirstIssueAndLatestRecoveryWarning()
    {
        var id = Guid.NewGuid();
        var messages = new[] { $"SESSION {id} managed x", "EARLY-LOSS secret-path" }
            .Concat(Enumerable.Repeat("MOVED virtual", 16))
            .Append($"RESTORE_UNCONFIRMED {id}");
        var trace = SessionTrace.Parse(messages.Select((m,i) => $"2026-01-12 13:03:{i:00}.123 [INF] {m}"));
        Assert.Equal(10, trace.Events.Length);
        Assert.Contains("虚拟屏提前消失", trace.Events[1]);
        Assert.Contains("未确认恢复成功", trace.Events[^1]);
        Assert.DoesNotContain("secret-path", trace.Summary);
        Assert.False(trace.Restored);
    }
}
