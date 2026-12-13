using ZSets.Core.Power;

namespace ZSets.Core.Policies;

/// <summary>Checks a profile on its own, before any topology is known.</summary>
public static class ProfileValidator
{
    /// <summary>Lists every problem in a profile.</summary>
    /// <param name="profile">The profile.</param>
    /// <returns>Problems, empty when the profile is valid.</returns>
    public static IReadOnlyList<string> Problems(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var problems = new List<string>();

        if (profile.SchemaVersion != Profile.CurrentSchemaVersion)
        {
            problems.Add($"schemaVersion {profile.SchemaVersion} is not supported (expected {Profile.CurrentSchemaVersion}).");
        }

        if (string.IsNullOrWhiteSpace(profile.Name))
        {
            problems.Add("name is empty.");
        }

        if (profile.Executables.Count == 0)
        {
            problems.Add("executables is empty: name at least one game executable, such as cs2.exe.");
        }

        foreach (var exe in profile.Executables)
        {
            if (string.IsNullOrWhiteSpace(exe))
            {
                problems.Add("executables has an empty entry.");
            }
            else if (exe.Contains('*', StringComparison.Ordinal))
            {
                problems.Add($"executable '{exe}' has a wildcard; name the game's executable exactly.");
            }
            else if (NeverTouchList.Find(exe) is { } entry)
            {
                problems.Add($"executable '{exe}' is on the built-in never-touch list ({entry.Category}: {entry.Pattern}).");
            }
            else if (ProcessNamePattern.FirstMatch(profile.NeverTouch, exe) is { } own)
            {
                problems.Add($"executable '{exe}' matches the profile's own neverTouch entry '{own}'.");
            }
        }

        if (profile.GameCores.EfficiencyClusters < 0)
        {
            problems.Add("gameCores.efficiencyClusters cannot be negative.");
        }

        if (!profile.GameCores.PerformanceCores && profile.GameCores.EfficiencyClusters <= 0)
        {
            problems.Add("gameCores selects no cores: turn on performanceCores or give efficiencyClusters.");
        }

        if (profile.Background.EfficiencyClusters is < 1)
        {
            problems.Add("background.efficiencyClusters must be 1 or more, or null for every free core.");
        }

        if (profile.Background.Scope == BackgroundScope.Listed && profile.Background.Processes.Count == 0)
        {
            problems.Add("background.scope is Listed but background.processes is empty.");
        }

        if (profile.NeverTouch.Any(string.IsNullOrWhiteSpace) || profile.Background.Processes.Any(string.IsNullOrWhiteSpace))
        {
            problems.Add("neverTouch and background.processes cannot have empty entries.");
        }

        if (profile.Chain.Launchers.Any(string.IsNullOrWhiteSpace))
        {
            problems.Add("chain.launchers cannot have empty entries.");
        }

        foreach (var launcher in profile.Chain.Launchers.Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            if (profile.Executables.Where(e => !string.IsNullOrWhiteSpace(e)).FirstOrDefault(e => ProcessNamePattern.Matches(launcher, e)) is { } exe)
            {
                problems.Add($"chain.launchers entry '{launcher}' matches the game executable '{exe}'.");
            }

            if (ProcessNamePattern.FirstMatch(GameChain.Boundaries, launcher.Replace("*", string.Empty, StringComparison.Ordinal)) is { } boundary)
            {
                problems.Add($"chain.launchers entry '{launcher}' names the shell process '{boundary}', which never joins a chain.");
            }
        }

        PowerProblems(profile.Power, problems);
        return problems;
    }

    private static void PowerProblems(PowerRules power, List<string> problems)
    {
        if (power.Mode == PowerMode.Coexist)
        {
            if (power.Settings.Count > 0 || power.Plan is not null)
            {
                problems.Add("power.settings and power.plan only apply with power.mode Session; remove them or set the mode.");
            }

            return;
        }

        if (power.Plan is not null)
        {
            if (power.Settings.Count > 0)
            {
                problems.Add("power.plan and power.settings together: name a zSets power plan or list settings, not both.");
            }

            if (!PowerPlan.IsValidName(power.Plan))
            {
                problems.Add($"power.plan '{power.Plan}' is not a plan name (letters, digits, '-' and '_').");
            }

            return;
        }

        if (power.Settings.Count == 0)
        {
            problems.Add("power.mode is Session but has neither power.plan nor power.settings: name a plan (such as boost) or settings.");
        }

        var seen = new HashSet<PowerSettingId>();
        foreach (var (key, value) in power.Settings)
        {
            if (!PowerSettings.TryResolve(key, out var id, out var known))
            {
                problems.Add($"power.settings key '{key}' is not a known alias ({string.Join(", ", PowerSettings.Known.Select(k => k.Alias))}) nor subgroup-guid/setting-guid.");
                continue;
            }

            if (!seen.Add(id))
            {
                problems.Add($"power.settings names {PowerSettings.Name(id)} twice.");
            }

            if (known is not null && (value < known.Min || value > known.Max))
            {
                problems.Add($"power.settings {known.Alias} = {value} is out of range {known.Min}..{known.Max}.");
            }
        }
    }

    /// <summary>Throws when the profile has problems.</summary>
    /// <param name="profile">The profile.</param>
    /// <exception cref="PolicyException">The profile is invalid; the message lists every problem.</exception>
    public static void Validate(Profile profile)
    {
        var problems = Problems(profile);
        if (problems.Count > 0)
        {
            throw new PolicyException(
                $"Profile '{profile.Name}' is invalid:{Environment.NewLine}  - {string.Join($"{Environment.NewLine}  - ", problems)}");
        }
    }
}
