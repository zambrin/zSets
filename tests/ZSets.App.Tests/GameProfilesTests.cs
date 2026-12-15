using ZSets.App.ViewModels;
using ZSets.Core.Policies;

namespace ZSets.App.Tests;

public sealed class GameProfilesTests
{
    [Theory]
    [InlineData("cs2.exe", "cs2-zsets")]
    [InlineData(@"C:\Games\Apex\r5apex.exe", "r5apex-zsets")]
    [InlineData("Baldur's Gate 3.EXE", "baldur-s-gate-3-zsets")]
    [InlineData("  weird__name!!.exe", "weird__name-zsets")]
    [InlineData("ÜberGame.exe", "bergame-zsets")]
    public void A_name_comes_from_the_exe(string exe, string expected) =>
        Assert.Equal(expected, GameProfiles.NameFor(exe, []));

    [Fact]
    public void A_taken_name_gets_a_number() =>
        Assert.Equal("cs2-zsets-3", GameProfiles.NameFor("cs2.exe", ["CS2-ZSETS", "cs2-zsets-2"]));

    [Fact]
    public void A_name_without_letters_still_works() =>
        Assert.Equal("game-zsets", GameProfiles.NameFor("!!!.exe", []));

    [Fact]
    public void A_long_name_stays_within_the_limit()
    {
        var name = GameProfiles.NameFor(new string('a', 100) + ".exe", [new string('a', 54) + "-zsets"]);

        Assert.True(name.Length <= 64);
        ProfileStore.CheckName(name);
        Assert.EndsWith("-zsets-2", name, StringComparison.Ordinal);
    }

    [Fact]
    public void A_new_profile_is_the_template_for_the_exe()
    {
        var template = new Profile
        {
            Name = "cs2-game-power",
            Description = "CS2 words",
            Executables = ["cs2.exe"],
            Policy = PolicyKind.Game,
            Power = new PowerRules { Mode = PowerMode.Session, Plan = "boost" },
        };

        var profile = GameProfiles.NewFor(template, @"D:\Games\Apex\r5apex.exe", "Apex Legends", ["cs2-game-power"]);

        Assert.Equal("r5apex-zsets", profile.Name);
        Assert.Equal(["r5apex.exe"], profile.Executables);
        Assert.Equal("Apex Legends (made in the zSets app)", profile.Description);
        Assert.Equal(PolicyKind.Game, profile.Policy);
        Assert.Equal("boost", profile.Power.Plan);
        Assert.Equal("cs2-game-power", template.Name);
    }

    [Fact]
    public void A_copy_gets_a_free_name()
    {
        var copy = GameProfiles.CopyOf(new Profile { Name = "cs2-game", Executables = ["cs2.exe"] }, ["cs2-game", "cs2-game-copy"]);

        Assert.Equal("cs2-game-copy-2", copy.Name);
        Assert.Equal(["cs2.exe"], copy.Executables);
    }
}
