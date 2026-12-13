using System.Globalization;
using ZSets.Core.Applying;
using ZSets.Core.Policies;

namespace ZSets.Core.Power;

/// <summary>
/// A zSets power plan installed into Windows as a real plan (ADR-0020), as kept in <c>service.json</c>. zSets never
/// activates it; the user does, like any other plan.
/// </summary>
public sealed record InstalledPowerPlan
{
    /// <summary>The zSets plan name, or for an imported file the name the user gave it.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>GUID of the Windows plan.</summary>
    public Guid Scheme { get; set; }

    /// <summary>When it was installed or last rewritten (UTC).</summary>
    public DateTime InstalledAtUtc { get; set; }

    /// <summary>
    /// What zSets wrote, as <c>subgroup-guid/setting-guid</c> to value (AC and DC): read back to tell whether the plan
    /// was changed outside zSets. Empty for an imported file.
    /// </summary>
    public IReadOnlyDictionary<string, uint> Written { get; set; } = new Dictionary<string, uint>();

    /// <summary>True for a <c>.pow</c> file installed whole: zSets does not know what its settings do.</summary>
    public bool Imported { get; set; }
}

/// <summary>State of an installed plan, compared with what zSets wrote.</summary>
public enum InstalledPlanState
{
    /// <summary>The plan is there with the values zSets wrote.</summary>
    Ok,

    /// <summary>A value zSets wrote was changed in Windows (Control Panel, <c>powercfg</c>, another tool).</summary>
    ChangedOutside,

    /// <summary>The plan was deleted in Windows.</summary>
    Gone,
}

/// <summary>What an install did.</summary>
/// <param name="Plan">The record to keep in <c>service.json</c>.</param>
/// <param name="Skipped">Settings that do not exist on this PC and were left out.</param>
/// <param name="Updated">True when an installed plan was rewritten in place.</param>
public sealed record InstallOutcome(InstalledPowerPlan Plan, IReadOnlyList<string> Skipped, bool Updated);

/// <summary>
/// Installs zSets power plans into Windows and takes them away (ADR-0020). An installed plan is a copy of Balanced
/// named <c>zSets · &lt;name&gt;</c> with the plan's settings written for AC and DC. Settings the plan no longer has go
/// back to Balanced's values when it is rewritten.
/// </summary>
/// <param name="power">The power calls.</param>
/// <param name="now">The clock.</param>
public sealed class PowerPlanInstaller(IPowerControl power, Func<DateTime>? now = null)
{
    /// <summary>Start of every name zSets gives a Windows plan it installs.</summary>
    public const string NamePrefix = "zSets · ";

    private readonly Func<DateTime> _now = now ?? (() => DateTime.UtcNow);

    /// <summary>The Windows name of an installed plan.</summary>
    /// <param name="name">The zSets plan name.</param>
    /// <param name="imported">True for a <c>.pow</c> file installed whole.</param>
    /// <returns>The name.</returns>
    public static string WindowsName(string name, bool imported = false) => NamePrefix + (imported ? "imported " : string.Empty) + name;

    /// <summary>Installs a plan, or rewrites it in place when it is installed already.</summary>
    /// <param name="plan">The plan (valid).</param>
    /// <param name="existing">The record of the installed plan with that name, if any.</param>
    /// <param name="force">Rewrite even when the installed plan was changed outside zSets.</param>
    /// <returns>What was done.</returns>
    /// <exception cref="PolicyException">Windows refused, or the installed plan was changed outside zSets.</exception>
    public InstallOutcome Install(PowerPlan plan, InstalledPowerPlan? existing, bool force = false)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (existing is { Imported: true })
        {
            throw new PolicyException($"'{plan.Name}' is installed as an imported file; uninstall it first.");
        }

        if (existing is not null)
        {
            var state = Check(existing);
            if (state == InstalledPlanState.ChangedOutside && !force)
            {
                throw new PolicyException(
                    $"'{WindowsName(plan.Name)}' was changed outside zSets; install again with --force to overwrite it.");
            }

            if (state != InstalledPlanState.Gone)
            {
                return Write(plan, existing.Scheme, existing.Written, updated: true);
            }
        }

        var scheme = Guid.NewGuid();
        Must(power.DuplicateScheme(PowerSettings.BalancedScheme, scheme), "copy the Balanced plan");
        try
        {
            Must(power.SetSchemeName(scheme, WindowsName(plan.Name)), "name the plan");
            return Write(plan, scheme, new Dictionary<string, uint>(), updated: false);
        }
        catch
        {
            power.DeleteScheme(scheme);
            throw;
        }
    }

    /// <summary>Installs a <c>.pow</c> file whole, as <c>zSets · imported &lt;name&gt;</c>.</summary>
    /// <param name="path">The file.</param>
    /// <param name="name">The name the user gave it.</param>
    /// <returns>The record to keep.</returns>
    /// <exception cref="PolicyException">Windows refused the file.</exception>
    public InstalledPowerPlan InstallWhole(string path, string name)
    {
        var scheme = Guid.NewGuid();
        Must(power.ImportScheme(path, scheme), "import the file");
        try
        {
            Must(power.SetSchemeName(scheme, WindowsName(name, imported: true)), "name the plan");
        }
        catch
        {
            power.DeleteScheme(scheme);
            throw;
        }

        return new InstalledPowerPlan { Name = name, Scheme = scheme, InstalledAtUtc = _now(), Imported = true };
    }

    /// <summary>
    /// Takes an installed plan away. When it is the active plan, Balanced is activated first, since Windows refuses to
    /// delete the active plan.
    /// </summary>
    /// <param name="plan">The record.</param>
    /// <returns>A line saying what was done.</returns>
    /// <exception cref="PolicyException">Windows refused.</exception>
    public string Uninstall(InstalledPowerPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var display = WindowsName(plan.Name, plan.Imported);
        var switched = false;
        var active = power.GetActiveScheme();
        if (active.Status == ControlStatus.Ok && active.Value == plan.Scheme)
        {
            Must(power.SetActiveScheme(PowerSettings.BalancedScheme), "activate Balanced");
            switched = true;
        }

        var deleted = power.DeleteScheme(plan.Scheme);
        if (deleted.Status == ControlStatus.Gone)
        {
            return $"'{display}' was already gone from Windows.";
        }

        Must(deleted, "delete the plan");
        return switched ? $"Removed '{display}' from Windows; it was active, so Balanced is active now." : $"Removed '{display}' from Windows.";
    }

    /// <summary>Compares an installed plan with what zSets wrote.</summary>
    /// <param name="plan">The record.</param>
    /// <returns>The state.</returns>
    public InstalledPlanState Check(InstalledPowerPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (power.GetSchemeName(plan.Scheme).Status == ControlStatus.Gone)
        {
            return InstalledPlanState.Gone;
        }

        foreach (var (key, value) in plan.Written)
        {
            if (!PowerSettings.TryResolve(key, out var id, out _))
            {
                continue;
            }

            foreach (var source in Sources)
            {
                var read = power.ReadValue(plan.Scheme, id, source);
                if (read.Status == ControlStatus.Ok && read.Value != value)
                {
                    return InstalledPlanState.ChangedOutside;
                }
            }
        }

        return InstalledPlanState.Ok;
    }

    private static readonly PowerSource[] Sources = [PowerSource.AC, PowerSource.DC];

    private InstallOutcome Write(PowerPlan plan, Guid scheme, IReadOnlyDictionary<string, uint> before, bool updated)
    {
        var written = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        var skipped = new List<string>();
        var wanted = plan.Resolve();
        foreach (var (id, value) in wanted)
        {
            if (power.ReadValue(scheme, id, PowerSource.AC).Status == ControlStatus.Gone)
            {
                skipped.Add(PowerSettings.Name(id));
                continue;
            }

            foreach (var source in Sources)
            {
                Must(power.WriteValue(scheme, id, source, value), $"write {PowerSettings.Name(id)}");
            }

            written[id.ToString()] = value;
        }

        // Settings an earlier version of the plan wrote go back to Balanced's values.
        foreach (var key in before.Keys.Where(k => !written.ContainsKey(k)))
        {
            if (!PowerSettings.TryResolve(key, out var id, out _) || wanted.Any(w => w.Id == id))
            {
                continue;
            }

            foreach (var source in Sources)
            {
                var stock = power.ReadValue(PowerSettings.BalancedScheme, id, source);
                if (stock.Status == ControlStatus.Ok)
                {
                    Must(power.WriteValue(scheme, id, source, stock.Value), $"reset {PowerSettings.Name(id)}");
                }
            }
        }

        var record = new InstalledPowerPlan { Name = plan.Name, Scheme = scheme, InstalledAtUtc = _now(), Written = written };
        return new InstallOutcome(record, skipped, updated);
    }

    private static void Must(ControlResult result, string what)
    {
        if (result.Status != ControlStatus.Ok)
        {
            throw new PolicyException(string.Create(
                CultureInfo.InvariantCulture, $"Windows refused to {what} ({result.Status}, error {result.ErrorCode})."));
        }
    }
}
