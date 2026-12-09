using ZSets.Core.Policies;
using static ZSets.Core.Tests.Policies.PolicyFixtures;

namespace ZSets.Core.Tests.Policies;

public sealed class PlanReportTests
{
    [Fact]
    public void Reports_cores_counts_actions_and_skips()
    {
        var text = PlanReport.Format(Plan(Profile(PolicyKind.InverseAndGame)));

        Assert.Contains("Game cores  16 logical processors on 8 cores [P0 P1 P2 P3 P4 P5 P6 P7] · logical 0-15 · CPU Set IDs 0x100-0x10F", text, StringComparison.Ordinal);
        Assert.Contains("Background  12 logical processors on 12 cores", text, StringComparison.Ordinal);
        Assert.Contains("logical 16-27", text, StringComparison.Ordinal);
        Assert.Contains("CPU Set → GAME (16)", text, StringComparison.Ordinal);
        Assert.Contains("CPU Set → BACKGROUND (12) · EcoQoS · BelowNormal", text, StringComparison.Ordinal);
        Assert.Contains("never-touch (built-in)", text, StringComparison.Ordinal);
        Assert.Contains("audiodg.exe", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Inverse_report_says_which_cores_are_kept_free()
    {
        var text = PlanReport.Format(Plan(Profile(PolicyKind.Inverse, new GameCores { Smt = SmtUse.OneThreadPerCore })));

        Assert.Contains("Kept free   8 logical processors on 8 cores", text, StringComparison.Ordinal);
        Assert.Contains("logical 0, 2, 4, 6, 8, 10, 12, 14", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new[] { 0, 1, 2, 3 }, "0-3")]
    [InlineData(new[] { 0, 2, 4 }, "0, 2, 4")]
    [InlineData(new[] { 0, 1, 5, 6, 7 }, "0, 1, 5-7")]
    public void Ranges(int[] values, string expected) => Assert.Equal(expected, PlanReport.Ranges(values));
}
