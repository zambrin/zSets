using System.Text;

namespace ZSets.App.ViewModels;

/// <summary>What a command asks the app to do.</summary>
public enum AppCommandKind
{
    /// <summary>Show the window.</summary>
    Show,

    /// <summary>Pause optimization.</summary>
    Pause,

    /// <summary>Resume optimization.</summary>
    Resume,

    /// <summary>Undo the running game's changes now.</summary>
    RestoreNow,

    /// <summary>Show the window on a page (argument: the page key).</summary>
    OpenPage,

    /// <summary>Show a game's settings (argument: the profile name).</summary>
    OpenGame,

    /// <summary>End the app.</summary>
    Exit,
}

/// <summary>The result of reading a command line.</summary>
/// <param name="Tray">Start in the tray, without showing the window (<c>--tray</c>, used at sign-in).</param>
/// <param name="Command">What to do.</param>
public sealed record LaunchRequest(bool Tray, AppCommand Command);

/// <summary>
/// One thing the tray menu, a jump list task, a notification action or a second launch asks the app to do. The same
/// command travels as command-line arguments (jump list, second instance) and as notification arguments.
/// </summary>
/// <param name="Kind">What to do.</param>
/// <param name="Argument">The page key or profile name, else null.</param>
public sealed record AppCommand(AppCommandKind Kind, string? Argument = null)
{
    /// <summary>Show the window.</summary>
    public static readonly AppCommand Show = new(AppCommandKind.Show);

    /// <summary>Pause optimization.</summary>
    public static readonly AppCommand Pause = new(AppCommandKind.Pause);

    /// <summary>Resume optimization.</summary>
    public static readonly AppCommand Resume = new(AppCommandKind.Resume);

    /// <summary>Undo the running game's changes now.</summary>
    public static readonly AppCommand RestoreNow = new(AppCommandKind.RestoreNow);

    /// <summary>End the app.</summary>
    public static readonly AppCommand Exit = new(AppCommandKind.Exit);

    private static readonly Dictionary<string, AppCommandKind> Flags = new(StringComparer.OrdinalIgnoreCase)
    {
        ["--pause"] = AppCommandKind.Pause,
        ["--resume"] = AppCommandKind.Resume,
        ["--restore-now"] = AppCommandKind.RestoreNow,
        ["--page"] = AppCommandKind.OpenPage,
        ["--game"] = AppCommandKind.OpenGame,
        ["--exit"] = AppCommandKind.Exit,
    };

    /// <summary>Show the window on a page.</summary>
    /// <param name="key">The page key (<c>activity</c>, <c>games</c>...).</param>
    /// <returns>The command.</returns>
    public static AppCommand OpenPage(string key) => new(AppCommandKind.OpenPage, key);

    /// <summary>Show a game's settings.</summary>
    /// <param name="profile">The profile name.</param>
    /// <returns>The command.</returns>
    public static AppCommand OpenGame(string profile) => new(AppCommandKind.OpenGame, profile);

    /// <summary>Reads command-line arguments. The exe path and unknown arguments are ignored; the last command wins.</summary>
    /// <param name="args">The arguments.</param>
    /// <returns>The request.</returns>
    public static LaunchRequest Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var tray = false;
        var command = Show;
        for (var i = 0; i < args.Count; i++)
        {
            if (string.Equals(args[i], "--tray", StringComparison.OrdinalIgnoreCase))
            {
                tray = true;
            }
            else if (Flags.TryGetValue(args[i], out var kind))
            {
                if (kind is AppCommandKind.OpenPage or AppCommandKind.OpenGame)
                {
                    if (i + 1 < args.Count && args[i + 1].Length > 0)
                    {
                        command = new AppCommand(kind, args[++i]);
                    }
                }
                else
                {
                    command = new AppCommand(kind);
                }
            }
        }

        return new LaunchRequest(tray, command);
    }

    /// <summary>Splits a command line the way Windows does for <c>argv</c> (quotes, backslash-escaped quotes).</summary>
    /// <param name="line">The command line.</param>
    /// <returns>The arguments.</returns>
    public static IReadOnlyList<string> SplitCommandLine(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var args = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        var any = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '\\')
            {
                var slashes = 0;
                while (i < line.Length && line[i] == '\\')
                {
                    slashes++;
                    i++;
                }

                if (i < line.Length && line[i] == '"')
                {
                    current.Append('\\', slashes / 2);
                    if (slashes % 2 == 1)
                    {
                        current.Append('"');
                    }
                    else
                    {
                        quoted = !quoted;
                    }
                }
                else
                {
                    current.Append('\\', slashes);
                    i--;
                }

                any = true;
            }
            else if (c == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (any)
                {
                    args.Add(current.ToString());
                    current.Clear();
                    any = false;
                }
            }
            else
            {
                current.Append(c);
                any = true;
            }
        }

        if (any)
        {
            args.Add(current.ToString());
        }

        return args;
    }

    /// <summary>The command as command-line arguments.</summary>
    /// <returns>The arguments (none for <see cref="Show"/>).</returns>
    public IReadOnlyList<string> ToArguments() => Kind switch
    {
        AppCommandKind.Show => [],
        AppCommandKind.OpenPage => ["--page", Argument ?? ""],
        AppCommandKind.OpenGame => ["--game", Argument ?? ""],
        _ => [Flags.First(f => f.Value == Kind).Key],
    };

    /// <summary>The command as one command-line string, quoted where needed (for a shell link).</summary>
    /// <returns>The string.</returns>
    public string ToCommandLine() => string.Join(' ', ToArguments().Select(Quote));

    /// <summary>The command as notification arguments (<c>cmd</c> and, when there is one, <c>arg</c>).</summary>
    /// <returns>The arguments.</returns>
    public IReadOnlyDictionary<string, string> ToNotificationArguments()
    {
        var result = new Dictionary<string, string> { ["cmd"] = Kind.ToString() };
        if (Argument is not null)
        {
            result["arg"] = Argument;
        }

        return result;
    }

    /// <summary>Reads notification arguments back; anything unknown gives null.</summary>
    /// <param name="arguments">The arguments.</param>
    /// <returns>The command, or null.</returns>
    public static AppCommand? FromNotificationArguments(IReadOnlyDictionary<string, string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (!arguments.TryGetValue("cmd", out var name) || !Enum.TryParse<AppCommandKind>(name, ignoreCase: false, out var kind) || !Enum.IsDefined(kind))
        {
            return null;
        }

        arguments.TryGetValue("arg", out var argument);
        var needsArgument = kind is AppCommandKind.OpenPage or AppCommandKind.OpenGame;
        return needsArgument == !string.IsNullOrEmpty(argument) ? new AppCommand(kind, needsArgument ? argument : null) : null;
    }

    private static string Quote(string arg)
    {
        if (arg.Length > 0 && !arg.Any(c => char.IsWhiteSpace(c) || c == '"'))
        {
            return arg;
        }

        var sb = new StringBuilder("\"");
        var slashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\')
            {
                slashes++;
                continue;
            }

            sb.Append('\\', c == '"' ? (slashes * 2) + 1 : slashes);
            slashes = 0;
            sb.Append(c);
        }

        sb.Append('\\', slashes * 2).Append('"');
        return sb.ToString();
    }
}
