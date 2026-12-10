using ZSets.Core.Applying;
using ZSets.Core.Policies;
using ZSets.Core.Power;
using ZSets.Win32;

namespace ZSets.Hardware.Tests;

/// <summary>
/// Exercises <see cref="Win32PowerControl"/> on real Windows. The session test creates, activates and deletes a
/// throwaway plan and always puts the runner's active plan back, so these run in CI.
/// </summary>
public sealed class PowerControlTests
{
    private readonly Win32PowerControl _power = new();

    public PowerControlTests() => Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");

    [Fact]
    public void Active_plan_has_a_name()
    {
        var active = _power.GetActiveScheme();

        Assert.True(active.IsOk, $"{active.Status} {active.ErrorCode}");
        Assert.False(string.IsNullOrWhiteSpace(_power.GetSchemeName(active.Value).Value));
    }

    [Fact]
    public void Every_known_alias_exists_on_this_Windows()
    {
        var active = _power.GetActiveScheme().Value;

        var missing = PowerSettings.Known
            .Where(k => _power.ReadValue(active, k.Id, PowerSource.AC).Status != ControlStatus.Ok)
            .Select(k => k.Alias)
            .ToList();

        Assert.True(missing.Count == 0, "Settings not found (wrong GUID?): " + string.Join(", ", missing));
    }

    [Fact]
    public void Unknown_plan_reads_as_gone()
    {
        Assert.Equal(ControlStatus.Gone, _power.GetSchemeName(Guid.NewGuid()).Status);
        Assert.Equal(ControlStatus.Gone, _power.DeleteScheme(Guid.NewGuid()).Status);
    }

    [Fact]
    public void Session_plan_is_created_with_its_settings_and_removed()
    {
        var before = _power.GetActiveScheme().Value;
        var store = new MemoryJournalStore();
        var journal = JournalSession.Start(store, "ci", Environment.ProcessId, TimeProvider.System);
        var profile = new Profile
        {
            Name = "ci-power",
            Executables = ["none.exe"],
            Power = new PowerRules { Mode = PowerMode.Session, Settings = new Dictionary<string, uint> { ["CPMINCORES1"] = 100, ["PERFEPP"] = 17 } },
        };
        var session = new PowerSession(_power, journal, profile, TimeProvider.System);
        try
        {
            var on = session.Update(gameRunning: true);
            if (on.Change == PowerChange.ActivateFailed && on.Message.Contains("access denied", StringComparison.Ordinal))
            {
                Assert.Skip("Creating power plans needs rights this runner does not have: " + on.Message);
            }

            Assert.Equal(PowerChange.Activated, on.Change);
            var created = session.Current!.SessionScheme;
            Assert.Equal(created, _power.GetActiveScheme().Value);
            Assert.Equal(17u, _power.ReadValue(created, PowerSettings.Known.Single(k => k.Alias == "PERFEPP").Id, PowerSource.AC).Value);
            Assert.StartsWith(PowerSession.SchemeNamePrefix, _power.GetSchemeName(created).Value, StringComparison.Ordinal);

            Assert.Equal(PowerChange.Deactivated, session.Update(gameRunning: false).Change);
            Assert.Equal(before, _power.GetActiveScheme().Value);
            Assert.Equal(ControlStatus.Gone, _power.GetSchemeName(created).Status);
            Assert.Empty(journal.Entries);
        }
        finally
        {
            if (session.Current is { } left)
            {
                PowerRestore.Undo(_power, left);
            }

            _power.SetActiveScheme(before);
        }
    }
}
