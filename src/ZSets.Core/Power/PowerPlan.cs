using System.Text.Json;
using System.Text.Json.Serialization;
using ZSets.Core.Policies;

namespace ZSets.Core.Power;

/// <summary>
/// A zSets power plan (ADR-0020): a name and settings applied on top of the plan the user is on, while a game or app it
/// is attached to runs. <see cref="Experimental"/> holds settings that may not help and have side effects.
/// </summary>
public sealed record PowerPlan
{
    /// <summary>The newest schema this build reads.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Schema version of the file.</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Name: letters, digits, <c>-</c> and <c>_</c>.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>What the plan is for, in one line.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Alias (see <c>docs/power.md</c>) or <c>subgroup-guid/setting-guid</c> to value, written for AC and DC.</summary>
    public IReadOnlyDictionary<string, uint> Settings { get; set; } = new Dictionary<string, uint>();

    /// <summary>Experimental settings (today only <c>IDLEDISABLE</c>); empty unless the user turned them on.</summary>
    public IReadOnlyDictionary<string, uint> Experimental { get; set; } = new Dictionary<string, uint>();

    /// <summary>Every setting of the plan, resolved, ordinary ones first. The plan must be valid.</summary>
    /// <returns>Setting IDs and values.</returns>
    public IReadOnlyList<(PowerSettingId Id, uint Value)> Resolve() =>
        [.. Settings.Concat(Experimental).Select(kv =>
        {
            PowerSettings.TryResolve(kv.Key, out var id, out _);
            return (id, kv.Value);
        })];

    /// <summary>True when the name is one a plan may have.</summary>
    /// <param name="name">The name.</param>
    /// <returns>True when valid.</returns>
    public static bool IsValidName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length <= 64 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Throws when the plan has problems.</summary>
    /// <param name="plan">The plan.</param>
    /// <exception cref="PolicyException">The plan is invalid; the message lists every problem.</exception>
    public static void Validate(PowerPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var problems = new List<string>();
        if (plan.SchemaVersion is < 1 or > CurrentSchemaVersion)
        {
            problems.Add($"schemaVersion {plan.SchemaVersion} is not supported (this build reads 1 to {CurrentSchemaVersion}).");
        }

        if (!IsValidName(plan.Name))
        {
            problems.Add($"name '{plan.Name}' is not valid: use letters, digits, '-' and '_' (at most 64).");
        }

        if (plan.Settings.Count + plan.Experimental.Count == 0)
        {
            problems.Add("the plan has no settings.");
        }

        var seen = new HashSet<PowerSettingId>();
        Check(plan.Settings, "settings", experimental: false, seen, problems);
        Check(plan.Experimental, "experimental", experimental: true, seen, problems);
        if (problems.Count > 0)
        {
            throw new PolicyException($"Power plan '{plan.Name}' is invalid:{Environment.NewLine}- {string.Join(Environment.NewLine + "- ", problems)}");
        }
    }

    private static void Check(
        IReadOnlyDictionary<string, uint> settings, string block, bool experimental, HashSet<PowerSettingId> seen, List<string> problems)
    {
        foreach (var (key, value) in settings)
        {
            if (!PowerSettings.TryResolve(key, out var id, out var known))
            {
                problems.Add($"{block} key '{key}' is not a known alias ({string.Join(", ", PowerSettings.Known.Select(k => k.Alias))}) nor subgroup-guid/setting-guid.");
                continue;
            }

            if (!seen.Add(id))
            {
                problems.Add($"{PowerSettings.Name(id)} is named twice.");
            }

            var isExperimental = PowerSettings.Experimental.Contains(id);
            if (isExperimental && !experimental)
            {
                problems.Add($"{PowerSettings.Name(id)} is experimental: put it in the experimental block.");
            }
            else if (!isExperimental && experimental)
            {
                problems.Add($"{PowerSettings.Name(id)} is not experimental: put it in settings.");
            }

            if (known is not null && (value < known.Min || value > known.Max))
            {
                problems.Add($"{known.Alias} = {value} is out of range {known.Min}..{known.Max}.");
            }
        }
    }
}

/// <summary>Reads and writes <see cref="PowerPlan"/> as JSON. Unknown properties are errors.</summary>
public static class PowerPlanJson
{
    /// <summary>Serializes a plan to indented JSON.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>JSON text.</returns>
    public static string Serialize(PowerPlan plan) => JsonSerializer.Serialize(plan, PowerPlanJsonContext.Default.PowerPlan);

    /// <summary>Parses and validates a plan.</summary>
    /// <param name="json">JSON text.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="PolicyException">The text is not a valid plan.</exception>
    public static PowerPlan Deserialize(string json)
    {
        PowerPlan plan;
        try
        {
            plan = JsonSerializer.Deserialize(json, PowerPlanJsonContext.Default.PowerPlan)
                ?? throw new PolicyException("The power plan JSON document is empty.");
        }
        catch (JsonException ex)
        {
            throw new PolicyException($"Invalid power plan JSON: {ex.Message}", ex);
        }

        PowerPlan.Validate(plan);
        return plan;
    }
}

/// <summary>
/// The zSets power plans one host may use: the shipped ones (the repository's <c>power-plans/</c> folder) and, when a
/// folder is given, saved ones in it (the service's <c>%ProgramData%\zSets\power-plans</c>). Only names are accepted,
/// never paths. A saved plan cannot take a shipped plan's name.
/// </summary>
/// <param name="folder">Folder of saved plans, or null for shipped plans only.</param>
public sealed class PowerPlanCatalog(string? folder = null)
{
    private const string Prefix = "ZSets.PowerPlans.";
    private const string Suffix = ".json";

    /// <summary>Names of the shipped plans, sorted.</summary>
    public static IReadOnlyList<string> ShippedNames { get; } =
        [.. typeof(PowerPlanCatalog).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(Prefix, StringComparison.Ordinal) && n.EndsWith(Suffix, StringComparison.Ordinal))
            .Select(n => n[Prefix.Length..^Suffix.Length])
            .Order(StringComparer.Ordinal)];

    /// <summary>True when a shipped plan has this name.</summary>
    /// <param name="name">The name.</param>
    /// <returns>True when shipped.</returns>
    public static bool IsShipped(string name) => ShippedNames.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Every plan: shipped first, then saved ones, each sorted by name. Saved files that do not load are skipped.</summary>
    /// <returns>The plans.</returns>
    public IReadOnlyList<PowerPlan> All()
    {
        var plans = ShippedNames.Select(n => Find(n)!).ToList();
        if (folder is not null && Directory.Exists(folder))
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (!IsShipped(name) && TryLoadSaved(name) is { } plan)
                {
                    plans.Add(plan);
                }
            }
        }

        return plans;
    }

    /// <summary>Finds a plan by name (case ignored).</summary>
    /// <param name="name">The name.</param>
    /// <returns>The plan, or null when there is none.</returns>
    /// <exception cref="PolicyException">A saved file with that name is invalid.</exception>
    public PowerPlan? Find(string name)
    {
        if (!PowerPlan.IsValidName(name))
        {
            return null;
        }

        var shipped = ShippedNames.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        if (shipped is not null)
        {
            using var stream = typeof(PowerPlanCatalog).Assembly.GetManifestResourceStream(Prefix + shipped + Suffix)!;
            using var reader = new StreamReader(stream);
            return PowerPlanJson.Deserialize(reader.ReadToEnd());
        }

        var file = SavedFile(name);
        return file is not null && File.Exists(file) ? PowerPlanJson.Deserialize(File.ReadAllText(file)) : null;
    }

    /// <summary>Finds a plan or throws.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="PolicyException">There is no such plan.</exception>
    public PowerPlan Get(string name) =>
        Find(name) ?? throw new PolicyException($"No zSets power plan named '{name}'. See: zsets power plans");

    /// <summary>Validates and saves a plan in the folder, replacing a saved plan of the same name.</summary>
    /// <param name="plan">The plan.</param>
    /// <exception cref="PolicyException">The plan is invalid, has a shipped name, or there is no folder.</exception>
    public void Save(PowerPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        PowerPlan.Validate(plan);
        if (IsShipped(plan.Name))
        {
            throw new PolicyException($"'{plan.Name}' is a shipped plan and cannot be replaced; save a copy under another name.");
        }

        var file = SavedFile(plan.Name) ?? throw new PolicyException("Saving power plans needs the service.");
        Directory.CreateDirectory(folder!);
        File.WriteAllText(file, PowerPlanJson.Serialize(plan with { SchemaVersion = PowerPlan.CurrentSchemaVersion }) + Environment.NewLine);
    }

    /// <summary>Deletes a saved plan.</summary>
    /// <param name="name">The name.</param>
    /// <returns>False when there was no saved plan with that name.</returns>
    /// <exception cref="PolicyException">The name is a shipped plan.</exception>
    public bool Delete(string name)
    {
        if (IsShipped(name))
        {
            throw new PolicyException($"'{name}' is a shipped plan and cannot be deleted.");
        }

        var file = SavedFile(name);
        if (file is null || !File.Exists(file))
        {
            return false;
        }

        File.Delete(file);
        return true;
    }

    private PowerPlan? TryLoadSaved(string name)
    {
        try
        {
            return Find(name);
        }
        catch (PolicyException)
        {
            return null;
        }
    }

    private string? SavedFile(string name) =>
        folder is null || !PowerPlan.IsValidName(name) ? null : Path.Combine(folder, name + ".json");
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    RespectNullableAnnotations = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(PowerPlan))]
internal sealed partial class PowerPlanJsonContext : JsonSerializerContext;
