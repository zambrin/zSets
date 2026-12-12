using ZSets.Core.Policies;
using static ZSets.Core.Tests.Policies.PolicyFixtures;

namespace ZSets.Core.Tests.Policies;

public sealed class ProfileJsonTests
{
    public static TheoryData<string> ShippedProfiles()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Profiles"), "*.json").Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileName(file));
        }

        return data;
    }

    private static Profile LoadShipped(string file) =>
        ProfileJson.Deserialize(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Profiles", file)));

    [Theory]
    [MemberData(nameof(ShippedProfiles))]
    public void Shipped_profiles_parse_and_plan_on_the_i7_14700K(string file)
    {
        var profile = LoadShipped(file);

        Assert.Equal(Path.GetFileNameWithoutExtension(file), profile.Name);
        var plan = Plan(profile);
        Assert.True(plan.Game.LogicalProcessorCount > 0);
    }

    [Fact]
    public void Shipped_profiles_cover_every_policy()
    {
        var policies = ShippedProfiles().Select(row => LoadShipped(row.Data).Policy).Distinct().Order();
        Assert.Equal(Enum.GetValues<PolicyKind>(), policies);
    }

    [Fact]
    public void Shipped_cs2_profiles_give_the_expected_logical_processor_counts()
    {
        Assert.Equal(16, Plan(LoadShipped("cs2-game.json")).Game.LogicalProcessorCount);
        Assert.Equal(8, Plan(LoadShipped("cs2-game-nosmt.json")).Game.LogicalProcessorCount);
        Assert.Equal(12, Plan(LoadShipped("cs2-inverse.json")).Background!.LogicalProcessorCount);
        var p2e = Plan(LoadShipped("example-p-plus-2e.json"));
        Assert.Equal(24, p2e.Game.LogicalProcessorCount);
        Assert.Equal(4, p2e.Background!.LogicalProcessorCount);
    }

    [Fact]
    public void Minimal_profile_gets_safe_defaults()
    {
        var profile = ProfileJson.Deserialize("""{ "name": "min", "executables": ["game.exe"] }""");

        Assert.Equal(PolicyKind.Inverse, profile.Policy);
        Assert.True(profile.GameCores.PerformanceCores);
        Assert.Equal(SmtUse.AllThreads, profile.GameCores.Smt);
        Assert.True(profile.Background.EcoQoS);
        Assert.Equal(BackgroundPriority.BelowNormal, profile.Background.Priority);
        Assert.False(profile.Background.IncludeServices);
        Assert.Empty(profile.NeverTouch);
        Assert.True(profile.Chain.Enabled);
        Assert.True(profile.Chain.IncludeLauncherTree);
        Assert.Empty(profile.Chain.Launchers);
    }

    [Fact]
    public void Chain_section_is_read()
    {
        var profile = ProfileJson.Deserialize("""
            { "name": "c", "executables": ["game.exe"],
              "chain": { "enabled": false, "launchers": ["MyStore*"], "includeLauncherTree": false } }
            """);

        Assert.False(profile.Chain.Enabled);
        Assert.False(profile.Chain.IncludeLauncherTree);
        Assert.Equal(["MyStore*"], profile.Chain.Launchers);
        Assert.Equal(profile.Chain.Launchers, ProfileJson.Deserialize(ProfileJson.Serialize(profile)).Chain.Launchers);
    }

    [Theory]
    [InlineData("""["game"]""", "matches the game executable")]
    [InlineData("""["explorer"]""", "shell process")]
    [InlineData("""[" "]""", "empty entries")]
    public void Bad_chain_launchers_are_rejected(string launchers, string message)
    {
        var ex = Assert.Throws<PolicyException>(() => ProfileJson.Deserialize(
            $$"""{ "name": "c", "executables": ["game.exe"], "chain": { "launchers": {{launchers}} } }"""));

        Assert.Contains(message, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Round_trips()
    {
        var profile = LoadShipped("example-p-plus-2e.json");
        var again = ProfileJson.Deserialize(ProfileJson.Serialize(profile));

        Assert.Equal(profile.GameCores, again.GameCores);
        Assert.Equal(profile.Background.EfficiencyClusters, again.Background.EfficiencyClusters);
        Assert.Equal(profile.Executables, again.Executables);
        Assert.Contains("\"policy\": \"InverseAndGame\"", ProfileJson.Serialize(profile), StringComparison.Ordinal);
    }

    [Fact]
    public void Enum_values_are_case_insensitive()
    {
        var profile = ProfileJson.Deserialize("""{ "name": "x", "executables": ["g.exe"], "policy": "inverseandgame" }""");
        Assert.Equal(PolicyKind.InverseAndGame, profile.Policy);
    }

    [Theory]
    [InlineData("""{ "name": "x", "executables": ["g.exe"], "polcy": "Game" }""", "polcy")]
    [InlineData("""{ "name": "x" }""", "executables")]
    [InlineData("""{ "name": "x", "executables": [] }""", "executables is empty")]
    [InlineData("""{ "name": "x", "executables": ["audiodg.exe"] }""", "never-touch")]
    [InlineData("""{ "name": "x", "executables": ["*.exe"] }""", "wildcard")]
    [InlineData("""{ "name": "x", "executables": ["g.exe"], "neverTouch": ["g*"] }""", "neverTouch entry")]
    [InlineData("""{ "name": "x", "executables": ["g.exe"], "schemaVersion": 2 }""", "schemaVersion 2")]
    [InlineData("""{ "name": "x", "executables": ["g.exe"], "gameCores": { "performanceCores": false } }""", "selects no cores")]
    [InlineData("""{ "name": "x", "executables": ["g.exe"], "background": { "efficiencyClusters": 0 } }""", "1 or more")]
    [InlineData("""{ "name": "x", "executables": ["g.exe"], "background": { "scope": "Listed" } }""", "Listed")]
    [InlineData("""{ "name": "x", "executables": ["g.exe"], "policy": "Turbo" }""", "Invalid profile JSON")]
    [InlineData("not json", "Invalid profile JSON")]
    public void Rejects_bad_profiles_with_a_useful_message(string json, string expected)
    {
        var ex = Assert.Throws<PolicyException>(() => ProfileJson.Deserialize(json));
        Assert.Contains(expected, ex.Message, StringComparison.Ordinal);
    }
}

public sealed class BuiltInProfilesTests
{
    [Fact]
    public void Every_file_in_the_profiles_folder_is_embedded()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Profiles"), "*.json")
            .Select(Path.GetFileNameWithoutExtension)
            .Order(StringComparer.Ordinal);
        Assert.Equal(files, BuiltInProfiles.Names);
        Assert.Contains("cs2-inverse", BuiltInProfiles.Names);
    }

    [Fact]
    public void Loads_by_name_and_returns_null_for_unknown_names()
    {
        Assert.Equal(PolicyKind.InverseAndGame, BuiltInProfiles.Find("cs2-inverse-game")?.Policy);
        Assert.True(BuiltInProfiles.Find("cs2-game-power-skip0")?.GameCores.SkipFirstCore);
        Assert.False(BuiltInProfiles.Find("cs2-game-power")?.GameCores.SkipFirstCore);
        Assert.Null(BuiltInProfiles.Find("nope"));
    }
}
