using System.Text;
using ZSets.Core.Policies;

namespace ZSets.App.ViewModels;

/// <summary>Names and templates of profiles the app makes (docs/plans/0017-app.md, part 3).</summary>
public static class GameProfiles
{
    /// <summary>The shipped profile new games start from: game chain on the performance cores plus Boost while playing.</summary>
    public const string Template = "cs2-game-power";

    /// <summary>Ends every name the app makes, so they never clash with shipped profiles.</summary>
    public const string Suffix = "-zsets";

    /// <summary>Longest part taken from the exe: leaves room for the suffix and a number within the 64-character limit.</summary>
    private const int MaxStem = 54;

    /// <summary>A free profile name for a game's exe: <c>&lt;exe&gt;-zsets</c> in letters, digits, '-' and '_'.</summary>
    /// <param name="executable">The exe's name or path.</param>
    /// <param name="taken">Names in use (case ignored).</param>
    /// <returns>The name.</returns>
    public static string NameFor(string executable, IEnumerable<string> taken)
    {
        ArgumentNullException.ThrowIfNull(executable);
        var file = Path.GetFileName(executable.Replace('\\', '/').TrimEnd('/'));
        var stem = Clean(file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file);
        return Free(stem.Length == 0 ? "game" : stem, Suffix, taken);
    }

    /// <summary>A new profile for a game: the template with the game's exe, name and description.</summary>
    /// <param name="template">The template (<see cref="Template"/>).</param>
    /// <param name="executable">The game's exe path or name.</param>
    /// <param name="title">The game's name, or null to use the exe's.</param>
    /// <param name="taken">Profile names in use.</param>
    /// <returns>The profile; the template is not changed.</returns>
    public static Profile NewFor(Profile template, string executable, string? title, IEnumerable<string> taken)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(executable);
        var exe = Path.GetFileName(executable.Replace('\\', '/'));
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            exe += ".exe";
        }

        return template with
        {
            Name = NameFor(exe, taken),
            Description = $"{(string.IsNullOrWhiteSpace(title) ? exe[..^4] : title.Trim())} (made in the zSets app)",
            Executables = [exe],
        };
    }

    /// <summary>An editable copy of a profile under a free <c>&lt;name&gt;-copy</c> name.</summary>
    /// <param name="profile">The profile (usually shipped, so read-only).</param>
    /// <param name="taken">Profile names in use.</param>
    /// <returns>The copy.</returns>
    public static Profile CopyOf(Profile profile, IEnumerable<string> taken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var stem = profile.Name.Length > MaxStem ? profile.Name[..MaxStem] : profile.Name;
        return profile with { Name = Free(stem, "-copy", taken) };
    }

    private static string Free(string stem, string suffix, IEnumerable<string> taken)
    {
        var used = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = stem + suffix;
        for (var n = 2; used.Contains(name); n++)
        {
            name = $"{stem}{suffix}-{n}";
        }

        return name;
    }

    private static string Clean(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text.Trim().ToLowerInvariant())
        {
            var keep = char.IsAsciiLetterOrDigit(c) || c == '_';
            if (keep)
            {
                sb.Append(c);
            }
            else if (sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append('-');
            }
        }

        var clean = sb.ToString().Trim('-', '_');
        return clean.Length > MaxStem ? clean[..MaxStem].TrimEnd('-', '_') : clean;
    }
}
