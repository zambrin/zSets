using ZSets.Core.Policies;
using ZSets.Core.Power;

namespace ZSets.Core.Tests.Power;

public sealed class PowerProfileTests
{
    private static string Json(string power) => $$"""
        { "schemaVersion": 1, "name": "t", "executables": ["cs2.exe"], "policy": "Game", "power": {{power}} }
        """;

    [Fact]
    public void Default_is_coexist_with_no_settings()
    {
        var profile = ProfileJson.Deserialize("""{ "schemaVersion": 1, "name": "t", "executables": ["cs2.exe"] }""");

        Assert.Equal(PowerMode.Coexist, profile.Power.Mode);
        Assert.Empty(profile.Power.Settings);
    }

    [Fact]
    public void Session_settings_by_alias_and_by_guid_pair_are_read()
    {
        var profile = ProfileJson.Deserialize(Json("""
            { "mode": "Session", "settings": { "cpmincores1": 100, "54533251-82be-4824-96c1-47b60b740d00/36687f9e-e3a5-4dbf-b1dc-15eb381c6864": 0 } }
            """));

        Assert.Equal(PowerMode.Session, profile.Power.Mode);
        Assert.Equal(2, profile.Power.Settings.Count);
    }

    [Theory]
    [InlineData("""{ "mode": "Session", "settings": {} }""", "power.settings is empty")]
    [InlineData("""{ "mode": "Coexist", "settings": { "CPMINCORES1": 100 } }""", "only apply with power.mode Session")]
    [InlineData("""{ "mode": "Session", "settings": { "NOPE": 1 } }""", "'NOPE' is not a known alias")]
    [InlineData("""{ "mode": "Session", "settings": { "CPMINCORES1": 101 } }""", "out of range 0..100")]
    [InlineData("""{ "mode": "Session", "settings": { "CPMINCORES1": 100, "cpmincores1": 50 } }""", "names CPMINCORES1 twice")]
    public void Invalid_power_sections_are_rejected(string power, string problem)
    {
        var ex = Assert.Throws<PolicyException>(() => ProfileJson.Deserialize(Json(power)));

        Assert.Contains(problem, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Shipped_power_profile_sets_heteropolicy_4_only_while_the_game_runs()
    {
        var profile = BuiltInProfiles.Find("cs2-game-power")!;

        Assert.Equal(PowerMode.Session, profile.Power.Mode);
        Assert.Equal(4u, profile.Power.Settings["HETEROPOLICY"]);
        Assert.Single(profile.Power.Settings);
        string[] sessionProfiles = ["cs2-game-power-epp0", "cs2-game-power-hetero4", "cs2-isolate"];
        string[] otherSessionProfiles = ["cs2-game-power", "cs2-game-power-skip0", "cs2-game-power-steer1", "cs2-game-power-steer4"];
        Assert.All(sessionProfiles, n => Assert.Equal(PowerMode.Session, BuiltInProfiles.Find(n)!.Power.Mode));
        Assert.All(sessionProfiles, n => Assert.Equal(100u, BuiltInProfiles.Find(n)!.Power.Settings["CPMINCORES1"]));
        Assert.All(otherSessionProfiles, n => Assert.Equal(4u, BuiltInProfiles.Find(n)!.Power.Settings["HETEROPOLICY"]));
        const string steeringMode = "48672f38-7a9a-4bb2-8bf8-3d85be19de4e/2bfc24f9-5ea2-4801-8213-3dbae01aa39d";
        Assert.Equal(1u, BuiltInProfiles.Find("cs2-game-power-steer1")!.Power.Settings[steeringMode]);
        Assert.Equal(4u, BuiltInProfiles.Find("cs2-game-power-steer4")!.Power.Settings[steeringMode]);
        Assert.All(BuiltInProfiles.Names.Except(sessionProfiles).Except(otherSessionProfiles), n => Assert.Equal(PowerMode.Coexist, BuiltInProfiles.Find(n)!.Power.Mode));
    }

    [Fact]
    public void Known_aliases_are_unique_and_in_the_processor_subgroup()
    {
        Assert.Equal(PowerSettings.Known.Count, PowerSettings.Known.Select(k => k.Alias).Distinct().Count());
        Assert.Equal(PowerSettings.Known.Count, PowerSettings.Known.Select(k => k.Id).Distinct().Count());
        Assert.All(PowerSettings.Known, k => Assert.Equal(PowerSettings.ProcessorSubgroup, k.Id.Subgroup));
    }

    [Fact]
    public void Plan_report_shows_the_power_section()
    {
        Assert.Equal("not touched (coexist with Windows)", PlanReport.DescribePower(new PowerRules()));
        Assert.Contains("HETEROPOLICY=4", PlanReport.DescribePower(BuiltInProfiles.Find("cs2-game-power")!.Power), StringComparison.Ordinal);
    }
}
