using ZSets.Core.Policies;
using ZSets.Core.ProcessSets;

namespace ZSets.Core.Tests.ProcessSets;

public sealed class ProcessSetRuleTests
{
    [Theory]
    [InlineData("\"efficiency\"", CoreTarget.Efficiency)]
    [InlineData("\"performance\"", CoreTarget.Performance)]
    [InlineData("{\"performanceCores\": false, \"efficiencyClusters\": 1}", CoreTarget.Custom)]
    public void Cores_read_as_a_word_or_a_layout(string cores, CoreTarget target)
    {
        var rule = ProcessSetJson.Deserialize($"{{\"app\": \"obs64\", \"cores\": {cores}}}");

        Assert.Equal(target, rule.Cores.Target);
        Assert.True(rule.Children);
        Assert.True(rule.Enabled);
        Assert.Equal(rule, ProcessSetJson.Deserialize(ProcessSetJson.Serialize(rule)) with { Cores = rule.Cores });
        Assert.Equal(target, ProcessSetJson.Deserialize(ProcessSetJson.Serialize(rule)).Cores.Target);
    }

    [Fact]
    public void Custom_layout_round_trips()
    {
        var rule = new ProcessSetRule { App = "chrome", Cores = ProcessSetCores.Custom(new GameCores { PerformanceCores = false, EfficiencyClusters = 2 }) };

        var back = ProcessSetJson.Deserialize(ProcessSetJson.Serialize(rule));

        Assert.Equal(2, back.Cores.Layout!.EfficiencyClusters);
        Assert.False(back.Cores.Layout.PerformanceCores);
    }

    [Theory]
    [InlineData("{\"app\": \"\"}", "needs an app name")]
    [InlineData("{\"app\": \"C:\\\\obs\\\\obs64.exe\"}", "not a path")]
    [InlineData("{\"app\": \"audiodg\"}", "always leaves this app alone")]
    [InlineData("{\"app\": \"obs64\", \"cores\": \"fast\"}", "Unknown cores")]
    [InlineData("{\"app\": \"obs64\", \"cores\": {\"performanceCores\": false}}", "no cores")]
    [InlineData("{\"app\": \"obs64\", \"path\": \"x\"}", "Invalid Process Sets rule JSON")]
    public void Bad_rules_are_refused(string json, string message)
    {
        var ex = Assert.Throws<PolicyException>(() => ProcessSetJson.Deserialize(json));

        Assert.Contains(message, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void IsFor_ignores_case_and_exe()
    {
        Assert.True(new ProcessSetRule { App = "OBS64" }.IsFor("obs64.exe"));
        Assert.False(new ProcessSetRule { App = "obs64" }.IsFor("obs"));
    }
}
