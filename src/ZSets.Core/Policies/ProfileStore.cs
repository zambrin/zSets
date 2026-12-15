using ZSets.Core.Power;

namespace ZSets.Core.Policies;

/// <summary>
/// Profiles the user saved through the app (<c>saveProfile</c>, ADR-0017), one JSON file per profile in a folder only
/// the service writes. Names only, never paths; shipped profiles cannot be overwritten; every saved profile passes
/// <see cref="ProfileValidator"/>, names only known power settings and no experimental ones (those live in power plans,
/// ADR-0020), and names only plans that exist.
/// </summary>
/// <param name="folder">The folder, such as <c>%ProgramData%\zSets\profiles</c>.</param>
public sealed class ProfileStore(string folder)
{
    /// <summary>Largest profile file accepted, in characters.</summary>
    public const int MaxChars = 64 * 1024;

    /// <summary>Throws when <paramref name="name"/> is not a plain profile name.</summary>
    /// <param name="name">The name.</param>
    /// <exception cref="PolicyException">Empty, too long, or has characters other than letters, digits, '-' and '_'.</exception>
    public static void CheckName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 64 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            throw new PolicyException($"'{name}' is not a profile name: use letters, digits, '-' and '_' (such as cs2-game).");
        }
    }

    /// <summary>Names of the saved profiles, sorted.</summary>
    /// <returns>The names.</returns>
    public IReadOnlyList<string> Names() =>
        Directory.Exists(folder)
            ? [.. Directory.EnumerateFiles(folder, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!).Order(StringComparer.OrdinalIgnoreCase)]
            : [];

    /// <summary>Loads a saved profile.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The profile, or null when none is saved under that name.</returns>
    /// <exception cref="PolicyException">The name is invalid or the file does not parse.</exception>
    public Profile? Find(string name)
    {
        CheckName(name);
        var file = FileOf(name);
        return File.Exists(file) ? ProfileJson.Deserialize(File.ReadAllText(file)) : null;
    }

    /// <summary>Validates and writes a profile (atomically).</summary>
    /// <param name="profile">The profile.</param>
    /// <param name="plans">Power plans the profile may name.</param>
    /// <exception cref="PolicyException">The profile is refused; the message says why.</exception>
    public void Save(Profile profile, PowerPlanCatalog plans)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(plans);
        CheckName(profile.Name);
        if (BuiltInProfiles.Find(profile.Name) is not null)
        {
            throw new PolicyException($"{profile.Name} is a shipped profile and cannot be changed; save it under another name.");
        }

        ProfileValidator.Validate(profile);
        foreach (var key in profile.Power.Settings.Keys)
        {
            if (!PowerSettings.TryResolve(key, out var id, out _) || !PowerSettings.Recognized.Contains(id))
            {
                throw new PolicyException($"power setting {key} is not one zSets knows; the app can only save known settings ({string.Join(", ", PowerSettings.Known.Select(k => k.Alias))}).");
            }

            if (PowerSettings.Experimental.Contains(id))
            {
                throw new PolicyException($"{PowerSettings.Name(id)} is experimental and only allowed inside a power plan's experimental block.");
            }
        }

        if (profile.Power.Plan is { } plan && plans.Find(plan) is null)
        {
            throw new PolicyException($"No power plan named {plan}.");
        }

        var json = ProfileJson.Serialize(profile);
        if (json.Length > MaxChars)
        {
            throw new PolicyException($"The profile is too big ({json.Length} characters, at most {MaxChars}).");
        }

        Directory.CreateDirectory(folder);
        var file = FileOf(profile.Name);
        var temp = file + ".tmp";
        File.WriteAllText(temp, json + Environment.NewLine);
        File.Move(temp, file, overwrite: true);
    }

    /// <summary>Deletes a saved profile.</summary>
    /// <param name="name">The name.</param>
    /// <exception cref="PolicyException">Shipped, or nothing saved under that name.</exception>
    public void Delete(string name)
    {
        CheckName(name);
        if (BuiltInProfiles.Find(name) is not null)
        {
            throw new PolicyException($"{name} is a shipped profile and cannot be deleted.");
        }

        var file = FileOf(name);
        if (!File.Exists(file))
        {
            throw new PolicyException($"No saved profile named {name}.");
        }

        File.Delete(file);
    }

    private string FileOf(string name) => Path.Combine(folder, name + ".json");
}
