using ZSets.Core.Policies;

namespace ZSets.Service;

/// <summary>
/// Finds the profiles the service may use: shipped profiles by name, or <c>%ProgramData%\zSets\profiles\&lt;name&gt;.json</c>.
/// Only names are accepted, never paths, so a caller of the pipe cannot point the service at a file of its choosing.
/// </summary>
public static class ProfileCatalog
{
    /// <summary>Loads profiles by name, in order.</summary>
    /// <param name="names">Profile names.</param>
    /// <returns>The profiles.</returns>
    /// <exception cref="PolicyException">A name is not valid or not found.</exception>
    public static IReadOnlyList<Profile> Load(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return [.. names.Select(Load)];
    }

    /// <summary>Loads one profile by name.</summary>
    /// <param name="name">Profile name.</param>
    /// <returns>The profile.</returns>
    /// <exception cref="PolicyException">The name is not valid or not found.</exception>
    public static Profile Load(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny([.. Path.GetInvalidFileNameChars(), '.']) >= 0)
        {
            throw new PolicyException($"'{name}' is not a profile name (use a name such as cs2-game, not a path).");
        }

        var file = Path.Combine(ServicePaths.Profiles, name + ".json");
        if (File.Exists(file))
        {
            return ProfileJson.Deserialize(File.ReadAllText(file));
        }

        return BuiltInProfiles.Find(name)
            ?? throw new PolicyException($"No shipped profile named '{name}' and no {file}. See: zsets profiles");
    }
}
