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

    [Fact]
    public void Balanced_lists_its_settings()
    {
        var listed = _power.ListSettings(PowerSettings.BalancedScheme);

        Assert.True(listed.IsOk, $"{listed.Status} {listed.ErrorCode}");
        Assert.Contains(PowerSettings.Known.Single(k => k.Alias == "PERFEPP").Id, listed.Value!);
        Assert.True(listed.Value!.Count > 20, $"only {listed.Value.Count} settings");
    }

    [Fact]
    public void A_pow_export_of_Balanced_reads_back_and_leaves_nothing_behind()
    {
        var file = Path.Combine(Path.GetTempPath(), $"zsets-ci-{Guid.NewGuid():N}.pow");
        var export = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powercfg", $"/export \"{file}\" {PowerSettings.BalancedScheme}")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
        })!;
        export.WaitForExit();
        Assert.SkipUnless(File.Exists(file), "powercfg /export did not write a file on this runner.");
        try
        {
            PowFileReport report;
            try
            {
                report = PowFileReader.Read(_power, file, "ci-import");
            }
            catch (PolicyException ex) when (ex.Message.Contains("error 5)", StringComparison.Ordinal))
            {
                Assert.Skip("Importing power plans needs rights this runner does not have: " + ex.Message);
                return;
            }

            Assert.Equal(0, report.OtherChanged);
            Assert.Null(report.Suggested);
            Assert.Contains(report.Known, k => k.Key == "PERFEPP");
            Assert.All(report.Known, k => Assert.False(k.Differs, k.Key));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void A_plan_is_installed_checked_and_uninstalled()
    {
        var installer = new PowerPlanInstaller(_power);
        var before = _power.GetActiveScheme().Value;
        var plan = new PowerPlan { Name = "ci-install", Settings = new Dictionary<string, uint> { ["PERFEPP"] = 17 } };
        InstallOutcome? outcome = null;
        try
        {
            try
            {
                outcome = installer.Install(plan, existing: null);
            }
            catch (PolicyException ex) when (ex.Message.Contains("AccessDenied", StringComparison.Ordinal))
            {
                Assert.Skip("Creating power plans needs rights this runner does not have: " + ex.Message);
            }

            var scheme = outcome!.Plan.Scheme;
            Assert.Equal("zSets · ci-install", _power.GetSchemeName(scheme).Value);
            Assert.Equal(before, _power.GetActiveScheme().Value);
            Assert.Equal(InstalledPlanState.Ok, installer.Check(outcome.Plan));

            _power.WriteValue(scheme, PowerSettings.Known.Single(k => k.Alias == "PERFEPP").Id, PowerSource.DC, 33);
            Assert.Equal(InstalledPlanState.ChangedOutside, installer.Check(outcome.Plan));

            installer.Uninstall(outcome.Plan);
            Assert.Equal(InstalledPlanState.Gone, installer.Check(outcome.Plan));
        }
        finally
        {
            _power.SetActiveScheme(before);
            if (outcome is not null)
            {
                _power.DeleteScheme(outcome.Plan.Scheme);
            }
        }
    }
}
