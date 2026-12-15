namespace ZSets.App.ViewModels;

/// <summary>The per-user start-up value (<c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>, value <c>zSets</c>).</summary>
public interface IStartupEntry
{
    /// <summary>Reads the value.</summary>
    /// <returns>The command, or null when there is none.</returns>
    string? Read();

    /// <summary>Writes the value.</summary>
    /// <param name="value">The command.</param>
    void Write(string value);

    /// <summary>Removes the value.</summary>
    void Delete();
}

/// <summary>Start zSets in the tray at sign-in (docs/plans/0017-app.md, part 5). Off unless the user turns it on.</summary>
/// <param name="entry">The start-up value.</param>
/// <param name="appPath">This app's exe.</param>
public sealed class StartWithWindows(IStartupEntry entry, string appPath)
{
    /// <summary>Whether a start-up value exists (for this app or an older copy, which <see cref="Repair"/> moves).</summary>
    public bool IsOn => TryRead() is not null;

    /// <summary>The command written to the Run key.</summary>
    /// <param name="appPath">The app's exe.</param>
    /// <returns>The command.</returns>
    public static string CommandFor(string appPath) => $"\"{appPath}\" --tray";

    /// <summary>Turns it on or off.</summary>
    /// <param name="on">On or off.</param>
    /// <returns>False when Windows refused the change.</returns>
    public bool Set(bool on) => Try(() =>
    {
        if (on)
        {
            entry.Write(CommandFor(appPath));
        }
        else
        {
            entry.Delete();
        }
    });

    /// <summary>When on, points the value at this app (the app may have moved or been reinstalled elsewhere).</summary>
    public void Repair()
    {
        if (TryRead() is { } value && !string.Equals(value, CommandFor(appPath), StringComparison.OrdinalIgnoreCase))
        {
            _ = Set(true);
        }
    }

    private string? TryRead()
    {
        string? value = null;
        return Try(() => value = entry.Read()) ? value : null;
    }

    private static bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return false;
        }
    }
}
