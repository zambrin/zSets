using ZSets.Core.Policies;
using ZSets.Core.Power;

namespace ZSets.Core.Tests.Power;

public sealed class PowerPlanTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "zsets-plans-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static PowerPlan Plan(string name = "mine", Dictionary<string, uint>? settings = null, Dictionary<string, uint>? experimental = null) => new()
    {
        Name = name,
        Settings = settings ?? new Dictionary<string, uint> { ["HETEROPOLICY"] = 4 },
        Experimental = experimental ?? [],
    };

    [Fact]
    public void Boost_is_shipped_with_the_measured_settings()
    {
        Assert.Contains("boost", PowerPlanCatalog.ShippedNames);
        var boost = new PowerPlanCatalog().Get("boost");

        Assert.Equal(4u, boost.Settings["HETEROPOLICY"]);
        Assert.Equal(0u, boost.Settings["2a737441-1930-4402-8d77-b2bebba308a3/48e6b7a6-50f5-4782-a5d4-53bb8f07e226"]);
        Assert.Empty(boost.Experimental);
        Assert.Equal(2, boost.Resolve().Count);
    }

    [Fact]
    public void Idle_disable_is_only_allowed_in_the_experimental_block()
    {
        PowerPlan.Validate(Plan(experimental: new() { ["IDLEDISABLE"] = 1 }));

        var inSettings = Assert.Throws<PolicyException>(() => PowerPlan.Validate(Plan(settings: new() { ["IDLEDISABLE"] = 1 })));
        Assert.Contains("experimental", inSettings.Message, StringComparison.Ordinal);
        Assert.Throws<PolicyException>(() => PowerPlan.Validate(Plan(experimental: new() { ["HETEROPOLICY"] = 4 })));
        Assert.Throws<PolicyException>(() => PowerPlan.Validate(Plan(experimental: new() { ["54533251-82be-4824-96c1-47b60b740d00/5d76a2ca-e8c0-402f-a133-2158492d58ad"] = 1, ["IDLEDISABLE"] = 1 })));
    }

    [Theory]
    [InlineData("")]
    [InlineData("../evil")]
    [InlineData("a b")]
    [InlineData("c:\\x")]
    public void Names_are_plain(string name) =>
        Assert.Throws<PolicyException>(() => PowerPlan.Validate(Plan(name)));

    [Fact]
    public void Out_of_range_unknown_and_empty_are_refused()
    {
        Assert.Throws<PolicyException>(() => PowerPlan.Validate(Plan(settings: new() { ["HETEROPOLICY"] = 9 })));
        Assert.Throws<PolicyException>(() => PowerPlan.Validate(Plan(settings: new() { ["NOPE"] = 1 })));
        Assert.Throws<PolicyException>(() => PowerPlan.Validate(Plan(settings: [])));
        Assert.Throws<PolicyException>(() => PowerPlanJson.Deserialize("""{"name":"x","settings":{"HETEROPOLICY":4},"typo":1}"""));
    }

    [Fact]
    public void Saved_plans_round_trip_and_shipped_names_are_protected()
    {
        var catalog = new PowerPlanCatalog(_folder);
        catalog.Save(Plan("boost-noidle", experimental: new() { ["IDLEDISABLE"] = 1 }));

        var back = catalog.Get("boost-noidle");
        Assert.Equal(1u, back.Experimental["IDLEDISABLE"]);
        Assert.Equal(["boost", "boost-noidle"], catalog.All().Select(p => p.Name));
        Assert.Throws<PolicyException>(() => catalog.Save(Plan("Boost")));
        Assert.Throws<PolicyException>(() => catalog.Delete("boost"));
        Assert.True(catalog.Delete("boost-noidle"));
        Assert.False(catalog.Delete("boost-noidle"));
        Assert.Null(catalog.Find("../boost"));
        Assert.Throws<PolicyException>(() => new PowerPlanCatalog().Save(Plan()));
    }

    [Fact]
    public void A_profile_names_a_plan_or_lists_settings_not_both()
    {
        var shipped = BuiltInProfiles.Find("cs2-game-power")!;
        Assert.Equal("boost", shipped.Power.Plan);
        Assert.Equal(new PowerPlanCatalog().Get("boost").Resolve(), shipped.Power.Resolve());

        var both = new PowerRules { Mode = PowerMode.Session, Plan = "boost", Settings = new Dictionary<string, uint> { ["HETEROPOLICY"] = 4 } };
        var problem = Assert.Throws<PolicyException>(() => ProfileValidator.Validate(new Profile { Name = "x", Executables = ["x.exe"], Power = both }));
        Assert.Contains("not both", problem.Message, StringComparison.Ordinal);
        Assert.Throws<PolicyException>(() => ProfileValidator.Validate(new Profile { Name = "x", Executables = ["x.exe"], Power = new PowerRules { Plan = "boost" } }));
        Assert.Throws<PolicyException>(() => new PowerRules { Mode = PowerMode.Session, Plan = "missing" }.Resolve());
        Assert.DoesNotContain("\"plan\"", ProfileJson.Serialize(BuiltInProfiles.Find("cs2-game")!), StringComparison.Ordinal);
    }
}
