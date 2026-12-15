using System.Text;
using ZSets.Core.Policies;

namespace ZSets.App.ViewModels;

/// <summary>A node of Valve's KeyValues text format (<c>.vdf</c>, <c>.acf</c>): string values and child nodes.</summary>
public sealed class VdfNode
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, VdfNode> _children = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>String values by key.</summary>
    public IReadOnlyDictionary<string, string> Values => _values;

    /// <summary>Child nodes in file order.</summary>
    public IReadOnlyCollection<VdfNode> Children => _children.Values;

    /// <summary>A string value by key (case ignored), or null.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The value.</returns>
    public string? Value(string key) => _values.GetValueOrDefault(key);

    /// <summary>A child node by key (case ignored), or null.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The node.</returns>
    public VdfNode? Child(string key) => _children.GetValueOrDefault(key);

    internal void Set(string key, string value) => _values[key] = value;

    internal void Set(string key, VdfNode child) => _children[key] = child;
}

/// <summary>A tolerant reader of Valve's KeyValues text: a broken file gives what was read before the break.</summary>
public static class Vdf
{
    /// <summary>Parses the text.</summary>
    /// <param name="text">The file's text.</param>
    /// <returns>The root node; its children are the file's top-level keys.</returns>
    public static VdfNode Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var root = new VdfNode();
        var stack = new Stack<VdfNode>();
        stack.Push(root);
        var i = 0;
        string? key = null;
        while (Next(text, ref i) is { } token)
        {
            if (token.Brace == '{')
            {
                if (key is null)
                {
                    break;
                }

                var child = new VdfNode();
                stack.Peek().Set(key, child);
                stack.Push(child);
                key = null;
            }
            else if (token.Brace == '}')
            {
                if (stack.Count == 1)
                {
                    break;
                }

                stack.Pop();
                key = null;
            }
            else if (key is null)
            {
                key = token.Text;
            }
            else
            {
                stack.Peek().Set(key, token.Text!);
                key = null;
            }
        }

        return root;
    }

    private static (string? Text, char Brace)? Next(string s, ref int i)
    {
        while (i < s.Length)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
            {
                while (i < s.Length && s[i] != '\n')
                {
                    i++;
                }
            }
            else if (c is '{' or '}')
            {
                i++;
                return (null, c);
            }
            else if (c == '"')
            {
                var sb = new StringBuilder();
                i++;
                while (i < s.Length && s[i] != '"')
                {
                    if (s[i] == '\\' && i + 1 < s.Length)
                    {
                        i++;
                        sb.Append(s[i] switch { 'n' => '\n', 't' => '\t', _ => s[i] });
                    }
                    else
                    {
                        sb.Append(s[i]);
                    }

                    i++;
                }

                if (i >= s.Length)
                {
                    // Unterminated string: the file is cut here.
                    return null;
                }

                i++;
                return (sb.ToString(), '\0');
            }
            else
            {
                var start = i;
                while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] is not ('{' or '}' or '"'))
                {
                    i++;
                }

                return (s[start..i], '\0');
            }
        }

        return null;
    }
}

/// <summary>An installed Steam game.</summary>
/// <param name="AppId">Steam app id.</param>
/// <param name="Name">The game's name.</param>
/// <param name="InstallFolder">Where it is installed.</param>
public sealed record SteamGame(string AppId, string Name, string InstallFolder);

/// <summary>Art files of a game; any may be missing.</summary>
/// <param name="Cover">Vertical cover (600x900).</param>
/// <param name="Hero">Wide background.</param>
/// <param name="HeroBlur">Blurred background.</param>
/// <param name="Logo">Transparent logo.</param>
/// <param name="Header">Small wide header.</param>
public sealed record GameArt(string? Cover, string? Hero, string? HeroBlur, string? Logo, string? Header)
{
    /// <summary>No art.</summary>
    public static GameArt None { get; } = new(null, null, null, null, null);
}

/// <summary>What the library knows about a game: its name and art.</summary>
/// <param name="AppId">Store id.</param>
/// <param name="Name">The game's name.</param>
/// <param name="Art">Its art.</param>
public sealed record GameInfo(string AppId, string Name, GameArt Art);

/// <summary>Where games and their art come from (Steam today; other stores later).</summary>
public interface IGameLibrary
{
    /// <summary>Installed games, sorted by name.</summary>
    /// <returns>The games; empty when the store is not installed.</returns>
    IReadOnlyList<SteamGame> InstalledGames();

    /// <summary>The installed game that has one of these executables, with its art.</summary>
    /// <param name="executables">Executable names (case ignored, <c>.exe</c> optional).</param>
    /// <returns>The game, or null.</returns>
    GameInfo? Find(IReadOnlyList<string> executables);

    /// <summary>Executables of a game that could be the game itself, most likely first.</summary>
    /// <param name="game">The game.</param>
    /// <returns>Full paths.</returns>
    IReadOnlyList<string> Executables(SteamGame game);

    /// <summary>Forgets what was read, so games installed since show up.</summary>
    void Refresh();
}

/// <summary>
/// Reads installed Steam games and their art from the files Steam keeps on the PC (ui-design.md "Game art"). Only
/// reads; a missing or broken file gives fewer games or no art, never an error.
/// </summary>
/// <param name="steamFolder">Steam's folder (<c>HKCU\Software\Valve\Steam\SteamPath</c>), or null when not installed.</param>
public sealed class SteamLibrary(string? steamFolder) : IGameLibrary
{
    /// <summary>How deep under a game's folder executables are looked for (<c>game\bin\win64\cs2.exe</c> is 3).</summary>
    public const int MaxDepth = 5;

    private static readonly string[] Noise =
    [
        "unins", "crash", "redist", "dxsetup", "vcredist", "vc_redist", "setup", "install", "easyanticheat", "battleye",
        "beservice", "uninstall", "report", "dotnet", "prereq", "launcherhelper", "update", "cefprocess", "helper",
    ];

    private readonly object _gate = new();
    private IReadOnlyList<SteamGame>? _games;
    private List<(string Exe, SteamGame Game)>? _exes;

    /// <inheritdoc />
    public IReadOnlyList<SteamGame> InstalledGames()
    {
        lock (_gate)
        {
            return InstalledGamesLocked();
        }
    }

    private IReadOnlyList<SteamGame> InstalledGamesLocked() => _games ??= ReadGames();

    /// <inheritdoc />
    public GameInfo? Find(IReadOnlyList<string> executables)
    {
        ArgumentNullException.ThrowIfNull(executables);
        List<(string Exe, SteamGame Game)> index;
        lock (_gate)
        {
            // One scan of every game's folder, shared by all lookups, instead of one scan per profile.
            index = _exes ??= [.. InstalledGamesLocked().SelectMany(g => Exes(g.InstallFolder).Select(p => (Path.GetFileName(p), g)))];
        }

        var match = index.FirstOrDefault(e => executables.Any(pattern => ProcessNamePattern.Matches(pattern, e.Exe)));
        return match.Game is { } game ? new GameInfo(game.AppId, game.Name, Art(game.AppId)) : null;
    }

    /// <inheritdoc />
    public void Refresh()
    {
        lock (_gate)
        {
            _games = null;
            _exes = null;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Executables(SteamGame game)
    {
        ArgumentNullException.ThrowIfNull(game);
        var folderName = Letters(Path.GetFileName(game.InstallFolder));
        var gameName = Letters(game.Name);
        return
        [
            .. Exes(game.InstallFolder)
                .Where(p => !Noise.Any(n => Path.GetFileNameWithoutExtension(p).Contains(n, StringComparison.OrdinalIgnoreCase)))
                .Where(p => !Path.GetRelativePath(game.InstallFolder, p).Split(Path.DirectorySeparatorChar).Any(d => d.StartsWith('_') || Noise.Any(n => d.Contains(n, StringComparison.OrdinalIgnoreCase))))
                .OrderByDescending(p => Letters(Path.GetFileNameWithoutExtension(p)) is var stem && (stem == folderName || stem == gameName))
                .ThenBy(p => Path.GetRelativePath(game.InstallFolder, p).Count(c => c == Path.DirectorySeparatorChar))
                .ThenBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>The art Steam keeps for an app id: in <c>librarycache\&lt;id&gt;\</c>, one level below it, or the old flat names.</summary>
    /// <param name="appId">Steam app id.</param>
    /// <returns>The art found.</returns>
    public GameArt Art(string appId)
    {
        if (steamFolder is null)
        {
            return GameArt.None;
        }

        var cache = Path.Combine(steamFolder, "appcache", "librarycache");
        var folder = Path.Combine(cache, appId);
        string? File(string name)
        {
            try
            {
                var direct = Path.Combine(folder, name);
                if (System.IO.File.Exists(direct))
                {
                    return direct;
                }

                if (Directory.Exists(folder))
                {
                    foreach (var sub in Directory.EnumerateDirectories(folder))
                    {
                        var path = Path.Combine(sub, name);
                        if (System.IO.File.Exists(path))
                        {
                            return path;
                        }
                    }
                }

                var flat = Path.Combine(cache, $"{appId}_{name}");
                return System.IO.File.Exists(flat) ? flat : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        return new GameArt(File("library_600x900.jpg"), File("library_hero.jpg"), File("library_hero_blur.jpg"), File("logo.png"), File("header.jpg"));
    }

    private static string Letters(string text) => new([.. text.Where(char.IsAsciiLetterOrDigit).Select(char.ToLowerInvariant)]);

    private static List<string> Exes(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        try
        {
            return Directory.EnumerateFiles(folder, "*.exe", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                MaxRecursionDepth = MaxDepth,
                IgnoreInaccessible = true,
                MatchCasing = MatchCasing.CaseInsensitive,
            }).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private List<SteamGame> ReadGames()
    {
        if (steamFolder is null || !Directory.Exists(steamFolder))
        {
            return [];
        }

        var libraries = new List<string> { steamFolder };
        var listed = ReadVdf(Path.Combine(steamFolder, "steamapps", "libraryfolders.vdf"))?.Child("libraryfolders");
        if (listed is not null)
        {
            libraries.AddRange(listed.Children.Select(c => c.Value("path")).OfType<string>());

            // Older Steam writes each extra library as a plain value under a number: "1" "D:\\SteamLibrary".
            libraries.AddRange(listed.Values.Where(v => v.Key.All(char.IsAsciiDigit)).Select(v => v.Value));
        }

        var games = new Dictionary<string, SteamGame>(StringComparer.Ordinal);
        foreach (var library in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var apps = Path.Combine(library, "steamapps");
            IEnumerable<string> manifests;
            try
            {
                manifests = Directory.Exists(apps) ? Directory.EnumerateFiles(apps, "appmanifest_*.acf").ToList() : [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var manifest in manifests)
            {
                if (ReadVdf(manifest)?.Child("AppState") is { } app
                    && app.Value("appid") is { Length: > 0 } id
                    && app.Value("installdir") is { Length: > 0 } dir
                    && dir.IndexOfAny(['/', '\\']) < 0 && dir is not ("." or ".."))
                {
                    games.TryAdd(id, new SteamGame(id, app.Value("name") ?? dir, Path.Combine(apps, "common", dir)));
                }
            }
        }

        return [.. games.Values.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static VdfNode? ReadVdf(string path)
    {
        try
        {
            return File.Exists(path) ? Vdf.Parse(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
