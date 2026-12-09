namespace ZSets.Core.Policies;

/// <summary>Profiles shipped inside zSets (the <c>profiles/</c> folder of the repository).</summary>
public static class BuiltInProfiles
{
    private const string Prefix = "ZSets.Profiles.";
    private const string Suffix = ".json";

    /// <summary>Names of the shipped profiles, sorted.</summary>
    public static IReadOnlyList<string> Names { get; } =
        [.. typeof(BuiltInProfiles).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(Prefix, StringComparison.Ordinal) && n.EndsWith(Suffix, StringComparison.Ordinal))
            .Select(n => n[Prefix.Length..^Suffix.Length])
            .Order(StringComparer.Ordinal)];

    /// <summary>Loads a shipped profile by name.</summary>
    /// <param name="name">Profile name, for example <c>cs2-inverse</c>.</param>
    /// <returns>The profile, or null when there is no shipped profile with that name.</returns>
    public static Profile? Find(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        using var stream = typeof(BuiltInProfiles).Assembly.GetManifestResourceStream(Prefix + name + Suffix);
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return ProfileJson.Deserialize(reader.ReadToEnd());
    }
}
