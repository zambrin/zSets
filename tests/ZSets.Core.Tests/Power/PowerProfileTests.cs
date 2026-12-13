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
    [InlineData("""{ "mode": "Session", "settings": {} }""", "has neither power.plan nor power.settings")]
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
        Assert.Equal("boost", profile.Power.Plan);
        var settings = profile.Power.Resolve().ToDictionary(s => PowerSettings.Name(s.Id), s => s.Value);
        Assert.Equal(4u, settings["HETEROPOLICY"]);
        Assert.Equal(2, settings.Count);
        Assert.Equal(0u, settings["2a737441-1930-4402-8d77-b2bebba308a3/48e6b7a6-50f5-4782-a5d4-53bb8f07e226"]);
        string[] sessionProfiles = ["cs2-game-power-epp0", "cs2-game-power-hetero4", "cs2-isolate"];
        string[] otherSessionProfiles = ["cs2-game-power-skip0", "cs2-game-power-steer1", "cs2-game-power-steer4", "cs2-game-power-hpcpu", "cs2-game-power-links", "cs2-game-power-noidle"];
        Assert.All(sessionProfiles, n => Assert.Equal(PowerMode.Session, BuiltInProfiles.Find(n)!.Power.Mode));
        Assert.All(sessionProfiles, n => Assert.Equal(100u, BuiltInProfiles.Find(n)!.Power.Settings["CPMINCORES1"]));
        Assert.All(otherSessionProfiles, n => Assert.Equal(4u, BuiltInProfiles.Find(n)!.Power.Settings["HETEROPOLICY"]));
        const string steeringMode = "48672f38-7a9a-4bb2-8bf8-3d85be19de4e/2bfc24f9-5ea2-4801-8213-3dbae01aa39d";
        Assert.Equal(1u, BuiltInProfiles.Find("cs2-game-power-steer1")!.Power.Settings[steeringMode]);
        Assert.Equal(4u, BuiltInProfiles.Find("cs2-game-power-steer4")!.Power.Settings[steeringMode]);
        Assert.Equal(15u, BuiltInProfiles.Find("cs2-game-power-hpcpu")!.Power.Settings["54533251-82be-4824-96c1-47b60b740d00/4d2b0152-7d5c-498b-88e2-34345392a2c5"]);
        Assert.Equal(100u, BuiltInProfiles.Find("cs2-game-power-hpcpu")!.Power.Settings["PROCTHROTTLEMIN1"]);
        Assert.Equal(0u, BuiltInProfiles.Find("cs2-game-power-links")!.Power.Settings["501a4d13-42af-4429-9fd1-a8218c268e20/ee12f906-d277-404b-b6da-e5fa1a576df5"]);
        Assert.Equal(1u, BuiltInProfiles.Find("cs2-game-power-noidle")!.Power.Settings["54533251-82be-4824-96c1-47b60b740d00/5d76a2ca-e8c0-402f-a133-2158492d58ad"]);
        Assert.All(BuiltInProfiles.Names.Except(sessionProfiles).Except(otherSessionProfiles).Except(["cs2-game-power"]), n => Assert.Equal(PowerMode.Coexist, BuiltInProfiles.Find(n)!.Power.Mode));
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
        Assert.Contains("HETEROPOLICY=4", PlanReport.DescribePower(BuiltInProfiles.Find("cs2-game-power-hetero4")!.Power), StringComparison.Ordinal);
        Assert.Equal("zSets power plan boost while the game runs", PlanReport.DescribePower(BuiltInProfiles.Find("cs2-game-power")!.Power));
    }
}
