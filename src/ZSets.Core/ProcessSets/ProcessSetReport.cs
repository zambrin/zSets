using System.Globalization;
using System.Text;
using ZSets.Core.Policies;
using ZSets.Core.Watching;

namespace ZSets.Core.ProcessSets;

/// <summary>Turns Process Sets plans into the service status and into text for <c>zsets sets</c>.</summary>
public static class ProcessSetReport
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The status of one planned rule.</summary>
    /// <param name="result">The rule's plan.</param>
    /// <param name="game">Cores of the running game session, or null.</param>
    /// <param name="gameName">Name of the running game's profile, for the warning.</param>
    /// <returns>The status.</returns>
    public static ProcessSetRuleStatus Status(ProcessSetRuleResult result, CoreAssignment? game, string? gameName)
    {
        ArgumentNullException.ThrowIfNull(result);
        var warnings = new List<string>();
        if (game is not null && result.Cores is { } cores && result.Processes.Count > 0
            && cores.LogicalProcessors.Any(lp => game.Contains(lp.Ref)))
        {
            warnings.Add($"shares cores with the game ({gameName})");
        }

        return new ProcessSetRuleStatus(
            result.Rule,
            result.Fits,
            result.Problem,
            result.Cores?.LogicalProcessorCount ?? 0,
            result.Cores?.CpuSetIds ?? [],
            [.. result.Processes.Select(p => new ServiceProcess(p.Id, p.Name, p.SessionId))],
            warnings);
    }

    /// <summary>The Process Sets part of the service status.</summary>
    /// <param name="rules">The rules.</param>
    /// <param name="plan">The last plan (empty while paused).</param>
    /// <param name="journalEntries">Entries in the Process Sets journal.</param>
    /// <param name="paused">True while the service is paused.</param>
    /// <param name="game">Cores of the running game session, or null.</param>
    /// <param name="gameName">Name of the running game's profile.</param>
    /// <returns>The status.</returns>
    public static ProcessSetsStatus Status(
        IReadOnlyList<ProcessSetRule> rules, ProcessSetPlan plan, int journalEntries, bool paused, CoreAssignment? game, string? gameName)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(plan);
        var byRule = plan.Rules.ToDictionary(r => r.Rule);
        return new ProcessSetsStatus(
            [.. rules.Select(rule => byRule.TryGetValue(rule, out var result)
                ? Status(result, game, gameName)
                : new ProcessSetRuleStatus(rule, true, paused ? "paused" : "not planned yet", 0, [], [], []))],
            journalEntries);
    }

    /// <summary>Text for <c>zsets sets list</c>.</summary>
    /// <param name="status">The Process Sets status.</param>
    /// <returns>Text.</returns>
    public static string Format(ProcessSetsStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        if (status.Rules.Count == 0)
        {
            return "No Process Sets rules. Add one with: zsets sets add <app> --cores efficiency" + Environment.NewLine;
        }

        var sb = new StringBuilder();
        foreach (var rule in status.Rules)
        {
            sb.Append(Format(rule));
        }

        sb.AppendLine(Inv, $"Journal: {status.JournalEntries} change(s) to undo");
        return sb.ToString();
    }

    /// <summary>Text for one rule (also the <c>zsets sets plan</c> preview).</summary>
    /// <param name="rule">The rule's status.</param>
    /// <returns>Text.</returns>
    public static string Format(ProcessSetRuleStatus rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var sb = new StringBuilder();
        var cores = rule.Fits && rule.LogicalProcessors > 0 ? $"{rule.Rule.Cores} ({rule.LogicalProcessors} logical processors)" : rule.Rule.Cores.ToString();
        sb.AppendLine(Inv, $"{rule.Rule.App} -> {cores}, children {(rule.Rule.Children ? "on" : "off")}{(rule.Rule.Power is { } power ? $", power plan {power}" : "")}{(rule.Problem is { } p ? $" · {p}" : "")}");
        if (rule.Processes.Count == 0)
        {
            sb.AppendLine("  not running");
        }

        foreach (var process in rule.Processes)
        {
            sb.AppendLine(Inv, $"  {process.Name} ({process.Id})");
        }

        foreach (var warning in rule.Warnings)
        {
            sb.AppendLine(Inv, $"  warning: {warning}");
        }

        return sb.ToString();
    }
}
