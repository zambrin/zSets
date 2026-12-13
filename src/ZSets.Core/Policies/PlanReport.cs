using System.Globalization;
using System.Text;
using ZSets.Core.Topology;

namespace ZSets.Core.Policies;

/// <summary>Formats a <see cref="PolicyPlan"/> as the text of <c>zsets plan</c>.</summary>
public static class PlanReport
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Formats a plan.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>Multi-line text.</returns>
    public static string Format(PolicyPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var p = plan.Profile;
        var sb = new StringBuilder();

        sb.AppendLine(Inv, $"Profile     {p.Name} · policy {p.Policy}");
        if (!string.IsNullOrWhiteSpace(p.Description))
        {
            sb.AppendLine(Inv, $"            {p.Description}");
        }

        sb.AppendLine("Game        " + string.Join(", ", p.Executables) + ": " +
            (plan.GameProcesses.Count == 0
                ? "not running"
                : "running as " + string.Join(", ", plan.GameProcesses.Select(g => string.Create(Inv, $"{g.Name} (PID {g.Id}, session {g.SessionId})")))));
        sb.AppendLine("Chain       " + DescribeChain(plan));
        sb.AppendLine();

        sb.AppendLine(Inv, $"{(plan.SteersGame ? "Game cores" : "Kept free"),-11} {Describe(plan.Game)}");
        if (plan.Background is { } bg)
        {
            sb.AppendLine(Inv, $"{"Background",-11} {Describe(bg)}");
            var b = p.Background;
            sb.AppendLine($"            EcoQoS {(b.EcoQoS ? "on" : "off")} · priority {b.Priority} · scope {b.Scope}" +
                (b.IncludeServices ? " · services included" : string.Create(Inv, $" · session {plan.SessionId} only")));
        }
        else
        {
            sb.AppendLine("Background  untouched (Game policy)");
        }

        sb.AppendLine("Power plan  " + DescribePower(p.Power));
        sb.AppendLine();
        var byProcess = plan.Actions.GroupBy(a => a.Process).ToList();
        sb.AppendLine(Inv, $"Actions on {byProcess.Count} process(es):");
        if (byProcess.Count == 0)
        {
            sb.AppendLine("  (none)");
        }

        foreach (var group in byProcess)
        {
            var what = string.Join(" · ", group.Select(Describe));
            sb.AppendLine(Inv, $"  {group.Key.Name,-32} {group.Key.Id,7}  {what}");
        }

        sb.AppendLine();
        sb.AppendLine(Inv, $"Left alone: {plan.Skipped.Count} process(es)");
        foreach (var reason in plan.Skipped.GroupBy(s => s.Reason).OrderBy(g => g.Key))
        {
            var names = reason.Select(s => s.Process.Name).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
            var shown = reason.Key is SkipReason.OtherSession or SkipReason.NotListed
                ? string.Empty
                : ": " + string.Join(", ", names);
            sb.AppendLine(Inv, $"  {Reason(reason.Key),-28} {reason.Count(),4}{shown}");
        }

        if (plan.Warnings.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Warnings:");
            foreach (var w in plan.Warnings)
            {
                sb.AppendLine(Inv, $"  ! {w}");
            }
        }

        return sb.ToString();
    }

    /// <summary>Describes the game chain in one line.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>Text such as <c>steam.exe (launcher) → cs2.exe · 1 child · 9 launcher helpers</c>.</returns>
    public static string DescribeChain(PolicyPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.Profile.Chain.Enabled)
        {
            return "off (only the game's executables)";
        }

        var chain = plan.Chain;
        if (chain.Members.Count == 0)
        {
            return "none (game not running)";
        }

        string Names(ChainRole role) => string.Join(", ", chain.Members.Where(m => m.Role == role)
            .Select(m => string.Create(Inv, $"{m.Process.Name} ({m.Process.Id})")));
        int Count(ChainRole role) => chain.Members.Count(m => m.Role == role);

        var top = new List<string>();
        if (Count(ChainRole.Launcher) > 0)
        {
            top.Add(Names(ChainRole.Launcher) + " [launcher]");
        }

        if (Count(ChainRole.Ancestor) > 0)
        {
            top.Add(Names(ChainRole.Ancestor));
        }

        top.Add(Names(ChainRole.Game));
        var text = string.Create(Inv, $"{chain.Members.Count} process(es): {string.Join(" → ", top)}");
        if (Count(ChainRole.Descendant) is var children and > 0)
        {
            text += string.Create(Inv, $" · {children} child process(es)");
        }

        if (Count(ChainRole.LauncherChild) is var helpers and > 0)
        {
            text += string.Create(Inv, $" · {helpers} launcher helper(s)");
        }

        return text;
    }

    /// <summary>Describes an assignment: counts, cores, logical processors and CPU Set IDs.</summary>
    /// <param name="assignment">The assignment.</param>
    /// <returns>One line.</returns>
    public static string Describe(CoreAssignment assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        var cores = string.Join(" ", assignment.Cores.Select(TopologyReport.Label));
        var lps = Ranges(assignment.LogicalProcessors.Select(lp => (int)lp.Ref.Index));
        var ids = Ranges(assignment.CpuSetIds.Select(id => (int)id), hex: true);
        return string.Create(Inv,
            $"{assignment.LogicalProcessorCount} logical processors on {assignment.PhysicalCoreCount} cores [{cores}] · logical {lps} · CPU Set IDs {ids}");
    }

    /// <summary>Compresses numbers into ranges: <c>0-15</c>, <c>0, 2, 4</c>.</summary>
    /// <param name="values">Numbers.</param>
    /// <param name="hex">Print as <c>0x</c> hexadecimal.</param>
    /// <returns>Text.</returns>
    public static string Ranges(IEnumerable<int> values, bool hex = false)
    {
        var sorted = values.Distinct().Order().ToList();
        var parts = new List<string>();
        for (var i = 0; i < sorted.Count;)
        {
            var j = i;
            while (j + 1 < sorted.Count && sorted[j + 1] == sorted[j] + 1)
            {
                j++;
            }

            parts.Add(j - i >= 2 ? $"{Fmt(sorted[i], hex)}-{Fmt(sorted[j], hex)}" : string.Join(", ", sorted[i..(j + 1)].Select(v => Fmt(v, hex))));
            i = j + 1;
        }

        return string.Join(", ", parts);
    }

    private static string Fmt(int value, bool hex) =>
        hex ? "0x" + value.ToString("X", Inv) : value.ToString(Inv);

    /// <summary>Describes one action in a few words.</summary>
    /// <param name="action">The action.</param>
    /// <returns>Short text.</returns>
    public static string Describe(PolicyAction action) => action switch
    {
        SetDefaultCpuSetsAction a => string.Create(Inv, $"CPU Set → {a.Side.ToString().ToUpperInvariant()} ({a.CpuSetIds.Count})"),
        SetEcoQoSAction => "EcoQoS",
        SetPriorityAction a => a.Priority.ToString(),
        _ => action.GetType().Name,
    };

    private static string Reason(SkipReason reason) => reason switch
    {
        SkipReason.Kernel => "kernel (PID 0/4)",
        SkipReason.Game => "game (Inverse: not opened)",
        SkipReason.GameChain => "game chain (Inverse: left free)",
        SkipReason.NeverTouch => "never-touch (built-in)",
        SkipReason.ProfileNeverTouch => "never-touch (profile)",
        SkipReason.OtherSession => "other session (services)",
        SkipReason.NotListed => "not listed in profile",
        SkipReason.ProcessSetRule => "Process Sets rule (rule wins)",
        SkipReason.GameOfProfile => "game of an enabled profile",
        _ => reason.ToString(),
    };

    /// <summary>Describes a profile's power section in one line.</summary>
    /// <param name="power">The section.</param>
    /// <returns>Text.</returns>
    public static string DescribePower(PowerRules power)
    {
        ArgumentNullException.ThrowIfNull(power);
        return power.Mode == PowerMode.Coexist
            ? "not touched (coexist with Windows)"
            : power.Plan is { } plan
                ? $"zSets power plan {plan} while the game runs"
                : "zSets session plan while the game runs: " + string.Join(", ", power.Settings.Select(s => string.Create(Inv, $"{s.Key}={s.Value}")));
    }
}
