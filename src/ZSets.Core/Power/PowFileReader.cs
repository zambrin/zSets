using ZSets.Core.Applying;
using ZSets.Core.Policies;

namespace ZSets.Core.Power;

/// <summary>A setting zSets knows, as a <c>.pow</c> file sets it, next to Balanced's value.</summary>
/// <param name="Key">Alias, or <c>subgroup-guid/setting-guid</c>.</param>
/// <param name="Description">What it does.</param>
/// <param name="AC">Value plugged in.</param>
/// <param name="DC">Value on battery.</param>
/// <param name="BalancedAC">Balanced's value plugged in, or null when Balanced has none.</param>
/// <param name="Experimental">True for settings that go in a plan's <c>experimental</c> block.</param>
public sealed record PowFileSetting(string Key, string Description, uint AC, uint DC, uint? BalancedAC, bool Experimental)
{
    /// <summary>True when the file's AC value differs from Balanced.</summary>
    public bool Differs => BalancedAC != AC;
}

/// <summary>What a <c>.pow</c> file holds, as far as zSets can tell.</summary>
/// <param name="FileName">The plan's name inside the file.</param>
/// <param name="Known">Settings zSets knows, in the order of <see cref="PowerSettings.Recognized"/>.</param>
/// <param name="OtherChanged">How many other settings differ from Balanced (zSets does not manage them).</param>
/// <param name="Suggested">
/// A zSets plan with the known settings that differ from Balanced (AC values), or null when none does.
/// </param>
public sealed record PowFileReport(string FileName, IReadOnlyList<PowFileSetting> Known, int OtherChanged, PowerPlan? Suggested);

/// <summary>
/// Reads a <c>.pow</c> file (ADR-0020) by letting Windows import it under a fresh GUID, reading it back with the same
/// calls as every other plan, and deleting it again. Nothing stays installed and nothing is activated.
/// </summary>
public static class PowFileReader
{
    /// <summary>Reads a file.</summary>
    /// <param name="power">The power calls.</param>
    /// <param name="path">The file.</param>
    /// <param name="name">Name for the suggested plan; the file's own name is used when null.</param>
    /// <returns>The report.</returns>
    /// <exception cref="PolicyException">Windows refused the file.</exception>
    public static PowFileReport Read(IPowerControl power, string path, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(power);
        var scheme = Guid.NewGuid();
        var imported = power.ImportScheme(path, scheme);
        if (imported.Status != ControlStatus.Ok)
        {
            throw new PolicyException($"Windows could not import the file as a power plan (error {imported.ErrorCode}).");
        }

        try
        {
            var fileName = power.GetSchemeName(scheme).Value ?? string.Empty;
            var known = new List<PowFileSetting>();
            foreach (var id in PowerSettings.Recognized)
            {
                var ac = power.ReadValue(scheme, id, PowerSource.AC);
                var dc = power.ReadValue(scheme, id, PowerSource.DC);
                if (ac.Status != ControlStatus.Ok)
                {
                    continue;
                }

                var stock = power.ReadValue(PowerSettings.BalancedScheme, id, PowerSource.AC);
                known.Add(new PowFileSetting(
                    PowerSettings.Name(id),
                    PowerSettings.Describe(id),
                    ac.Value,
                    dc.Status == ControlStatus.Ok ? dc.Value : ac.Value,
                    stock.Status == ControlStatus.Ok ? stock.Value : null,
                    PowerSettings.Experimental.Contains(id)));
            }

            var recognized = PowerSettings.Recognized.ToHashSet();
            var listed = power.ListSettings(scheme);
            var other = 0;
            foreach (var id in listed.Value ?? [])
            {
                if (!recognized.Contains(id) && DiffersFromBalanced(power, scheme, id))
                {
                    other++;
                }
            }

            return new PowFileReport(fileName, known, other, Suggest(known, PlanName(name ?? fileName), fileName));
        }
        finally
        {
            power.DeleteScheme(scheme);
        }
    }

    /// <summary>Turns any text into a valid plan name (letters, digits, <c>-</c>, <c>_</c>, at most 64).</summary>
    /// <param name="text">The text.</param>
    /// <returns>The name; <c>imported</c> when nothing is left.</returns>
    public static string PlanName(string? text)
    {
        var chars = (text ?? string.Empty).Trim().Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray();
        var name = new string(chars).Trim('-');
        while (name.Contains("--", StringComparison.Ordinal))
        {
            name = name.Replace("--", "-", StringComparison.Ordinal);
        }

        name = name.Length > 64 ? name[..64].TrimEnd('-') : name;
        return name.Length == 0 ? "imported" : name;
    }

    private static PowerPlan? Suggest(IReadOnlyList<PowFileSetting> known, string name, string fileName)
    {
        var changed = known.Where(k => k.Differs).ToList();
        if (changed.Count == 0)
        {
            return null;
        }

        var plan = new PowerPlan
        {
            Name = name,
            Description = string.IsNullOrEmpty(fileName) ? "Imported from a .pow file" : $"Imported from '{fileName}'",
            Settings = changed.Where(k => !k.Experimental).ToDictionary(k => k.Key, k => k.AC),
            Experimental = changed.Where(k => k.Experimental).ToDictionary(k => k.Key, k => k.AC),
        };

        // A value outside zSets' range makes the plan invalid: then it is not suggested.
        try
        {
            PowerPlan.Validate(plan);
            return plan;
        }
        catch (PolicyException)
        {
            return null;
        }
    }

    private static bool DiffersFromBalanced(IPowerControl power, Guid scheme, PowerSettingId id)
    {
        foreach (var source in new[] { PowerSource.AC, PowerSource.DC })
        {
            var mine = power.ReadValue(scheme, id, source);
            var stock = power.ReadValue(PowerSettings.BalancedScheme, id, source);
            if (mine.Status == ControlStatus.Ok && (stock.Status != ControlStatus.Ok || stock.Value != mine.Value))
            {
                return true;
            }
        }

        return false;
    }
}
