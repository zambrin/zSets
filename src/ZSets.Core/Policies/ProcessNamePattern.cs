namespace ZSets.Core.Policies;

/// <summary>
/// Matches process names the way profiles write them: case-insensitive, <c>.exe</c> optional on both sides, and
/// <c>*</c> matching any run of characters.
/// </summary>
public static class ProcessNamePattern
{
    /// <summary>Normalizes a process or executable name: trims, drops a trailing <c>.exe</c>, lower-cases.</summary>
    /// <param name="name">A name such as <c>CS2.exe</c> or <c>cs2</c>.</param>
    /// <returns>The normalized name, for example <c>cs2</c>.</returns>
    public static string Normalize(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var n = name.Trim();
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            n = n[..^4];
        }

        return n.ToUpperInvariant();
    }

    /// <summary>Tells whether <paramref name="processName"/> matches <paramref name="pattern"/>.</summary>
    /// <param name="pattern">A name or a pattern with <c>*</c> wildcards.</param>
    /// <param name="processName">The process name.</param>
    /// <returns>True on a match.</returns>
    public static bool Matches(string pattern, string processName) =>
        Glob(Normalize(pattern), Normalize(processName));

    /// <summary>Tells whether any pattern matches.</summary>
    /// <param name="patterns">Patterns.</param>
    /// <param name="processName">The process name.</param>
    /// <returns>The first matching pattern, or null.</returns>
    public static string? FirstMatch(IEnumerable<string> patterns, string processName)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        return patterns.FirstOrDefault(p => Matches(p, processName));
    }

    private static bool Glob(string pattern, string text)
    {
        // Iterative wildcard match with backtracking on the last '*'.
        int p = 0, t = 0, star = -1, mark = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && pattern[p] == text[t])
            {
                p++;
                t++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                mark = t;
            }
            else if (star >= 0)
            {
                p = star + 1;
                t = ++mark;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }
}
